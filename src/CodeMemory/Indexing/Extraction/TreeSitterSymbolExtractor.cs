using CodeMemory.Indexing.Parsing;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using TreeSitter;

namespace CodeMemory.Indexing.Extraction;

public sealed class TreeSitterSymbolExtractor : ISymbolExtractor
{
    readonly record struct LanguageConfig(
        TreeSitter.Language Language,
        string Query,
        Dictionary<string, CodeSymbolKind> KindMap);

    static string? buildFullName(Node node, CodeSymbolKind kind, LanguageConfig config, string name)
    {
        var parts = new List<string>();
        var current = node.Parent;

        while (current != default && current.Type is not ("program" or "source_file"))
        {
            if (classLikeTypes.Contains(current.Type)
                || namespaceLikeTypes.Contains(current.Type)
                || config.KindMap.ContainsKey(current.Type))
            {
                var parentName = getNodeName(current);

                if (parentName != null)
                    parts.Insert(0, parentName);
            }
            current = current.Parent;
        }

        // Java/Kotlin: package declaration is a program/source-file level sibling
        // of the class (never an ancestor), so it can't be picked up by the walk above.
        // TypeScript namespaces (internal_module etc.) are covered by namespaceLikeTypes.
        if (current != default && current.Type is "program" or "source_file")
        {
            var packageName = getProgramScopeName(current);
            if (packageName != null)
                parts.Insert(0, packageName);
        }

        if (name is not null && (methodLikeTypes.Contains(node.Type) || node.Type == "constructor_declaration"))
            name = buildMethodName(node, name);

        if (parts.Count > 0)
            return $"{string.Join(".", parts)}.{name}";

        return name;
    }

    /// <summary>
    /// Returns the dotted package declared at program level (Java package_declaration),
    /// or null when the file has no package declaration (default package).
    /// </summary>
    static string? getProgramScopeName(Node program)
    {
        foreach (var child in program.NamedChildren)
        {
            if (child.Type is not ("package_declaration" or "package_header"))
                continue;

            // Java: prefer the package's last named child (scoped_identifier "a.b.c").
            // Kotlin: package_header contains an identifier node with dotted text.
            var pkg = child.NamedChildren.LastOrDefault();
            if (pkg != default && !string.IsNullOrWhiteSpace(pkg.Text))
                return pkg.Text.Trim();

            var raw = child.Text?.Trim();
            if (raw is null)
                continue;
            const string keyword = "package ";
            if (raw.StartsWith(keyword, StringComparison.Ordinal))
                raw = raw[keyword.Length..];
            raw = raw.Trim().TrimEnd(';').Trim();
            return string.IsNullOrWhiteSpace(raw) ? null : raw;
        }

        return null;
    }

    static string buildMethodName(Node node, string baseName)
    {
        var paramNames = new List<string>();
        var paramsField = node.Fields.FirstOrDefault(f => f.Key == "parameters");
        var paramsNode = paramsField.Key != null
            ? paramsField.Value
            : node.NamedChildren.FirstOrDefault(c => c.Type is "function_value_parameters" or "formal_parameters" or "value_parameters" or "parameters");

        if (paramsNode != default)
            foreach (var param in paramsNode.NamedChildren)
            {
                var typeField = param.Fields.FirstOrDefault(f => f.Key == "type");
                var typeName = param.Type == "identifier" ? "" : "var";

                if (typeField.Key != null)
                {
                    var typeNode = typeField.Value;
                    typeName = typeNode.Text;
                }
                else
                {
                    var typeChild = param.NamedChildren.FirstOrDefault(c =>
                        c.Type is "user_type" or "type_identifier" or "predefined_type" or "type_annotation" or "nullable_type");
                    if (typeChild != default)
                        typeName = typeChild.Text;
                }

                var nameField = param.Fields.FirstOrDefault(f => f.Key == "name");
                var paramName = nameField.Key != null ? nameField.Value.Text
                    : param.Type == "identifier" ? param.Text
                    : param.NamedChildren.FirstOrDefault(c => c.Type is "simple_identifier" or "identifier" or "pattern")?.Text ?? "";

                if (string.IsNullOrEmpty(typeName))
                    paramNames.Add(paramName);
                else
                    paramNames.Add($"{typeName} {paramName}");
            }

        return $"{baseName}({string.Join(", ", paramNames)})";
    }

    static string? getNodeName(Node node)
    {
        var nameField = node.Fields.FirstOrDefault(f => f.Key == "name");

        if (nameField.Key != null)
            return nameField.Value.Text;

        foreach (var child in node.NamedChildren)
        {
            if (child.Type is "type_identifier" or "simple_identifier" or "identifier" or "name")
                return child.Text;
        }

        return null;
    }

    static bool isTopLevelVariable(Node node)
    {
        if (node.Type != "variable_declarator")
            return false;

        var parent = node.Parent;
        if (parent == default)
            return false;

        if (!variableDeclTypes.Contains(parent.Type))
            return false;

        var grandparent = parent.Parent;
        if (grandparent == default)
            return false;

        if (grandparent.Type == "program")
            return true;

        if (grandparent.Type == "export_statement")
            return grandparent.Parent?.Type == "program";

        return false;
    }

    static CodeSymbolKind? getKind(string nodeType, Dictionary<string, CodeSymbolKind> kindMap)
    {
        if (kindMap.TryGetValue(nodeType, out var kind))
            return kind;

        if (nodeType == "variable_declarator")
            return CodeSymbolKind.Variable;

        return null;
    }

    static IReadOnlyList<string> extractModifiers(Node node, string fileText)
    {
        var modifiers = new List<string>();

        // Check for export (parent is export_statement)
        if (node?.Parent?.Type == "export_statement" ||
            (node?.Parent?.Parent != default && node.Parent.Parent.Type == "export_statement"))

            modifiers.Add("export");

        // Check children for modifier keywords
        foreach (var child in node?.Children ?? [])
            if (!child.IsNamed)
            {
                var modifierText = child.Type;

                if (modifierText is "abstract" or "static" or "async" or "readonly"
                    or "public" or "private" or "protected" or "sealed" or "override"
                    or "virtual" or "const" or "constexpr" or "default" or "extern")

                    if (!modifiers.Contains(modifierText))
                        modifiers.Add(modifierText);
            }

        // Java/C/C++: check modifier container child nodes
        foreach (var child in node?.NamedChildren ?? [])
        {
            if (child.Type is "modifiers" or "storage_class_specifier" or "type_qualifier")
                foreach (var mod in child.Children)
                    if (!mod.IsNamed)
                    {
                        var modText = mod.Type;

                        if (!modifiers.Contains(modText))
                            modifiers.Add(modText);
                    }
        }

        // C++: extract template parameters as modifier on the inner declaration
        if (node?.Parent?.Type == "template_declaration")
        {
            var paramField = node.Parent.Fields.FirstOrDefault(f => f.Key == "parameters");
            if (paramField.Key != null)
            {
                var paramText = paramField.Value.Text.Trim();
                if (!string.IsNullOrEmpty(paramText))
                {
                    if (paramText.StartsWith('<'))
                        modifiers.Add($"template{paramText}");
                    else
                        modifiers.Add($"template<{paramText}>");
                }
            }
        }

        return modifiers;
    }

    static string? extractDocumentation(Node node, string fileText)
    {
        var prev = node.PreviousNamedSibling;

        if (prev != default && prev.Type == "comment")
        {
            var text = prev.Text;

            if (text.StartsWith("/**") || text.StartsWith("///") || text.StartsWith("/*"))
            {
                var doc = text.TrimStart('/', '*', ' ', '\t').TrimEnd('*', '/', ' ', '\t');
                return string.IsNullOrEmpty(doc) ? null : doc;
            }
        }

        return null;
    }

    static LanguageConfig? getLanguageConfig(Parsing.Language language)
        => language switch
        {
            Parsing.Language.TypeScript => new LanguageConfig(tsLanguage, tsQuery, tsKindMap),
            Parsing.Language.JavaScript => new LanguageConfig(jsLanguage, jsQuery, jsKindMap),
            Parsing.Language.Java => new LanguageConfig(javaLanguage, javaQuery, javaKindMap),
            Parsing.Language.Python => new LanguageConfig(pythonLanguage, pythonQuery, pythonKindMap),
            Parsing.Language.Go => new LanguageConfig(goLanguage, goQuery, goKindMap),
            Parsing.Language.Rust => new LanguageConfig(rustLanguage, rustQuery, rustKindMap),
            Parsing.Language.C => new LanguageConfig(cLanguage, cQuery, cKindMap),
            Parsing.Language.Cpp => new LanguageConfig(cppLanguage, cppQuery, cppKindMap),
            Parsing.Language.Kotlin => kotlinLanguage.Value is { } kl ? new LanguageConfig(kl, kotlinQuery, kotlinKindMap) : null,
            Parsing.Language.HTML => null,
            _ => null,
        };

    static readonly TreeSitter.Language tsLanguage = new("TypeScript");
    static readonly TreeSitter.Language jsLanguage = new("JavaScript");
    static readonly TreeSitter.Language javaLanguage = new("Java");
    static readonly TreeSitter.Language pythonLanguage = new("Python");
    static readonly TreeSitter.Language goLanguage = new("Go");
    static readonly TreeSitter.Language rustLanguage = new("Rust");
    static readonly TreeSitter.Language cLanguage = new("C");
    static readonly TreeSitter.Language cppLanguage = new("Cpp");
    static readonly Lazy<TreeSitter.Language?> kotlinLanguage = new(tryLoadKotlinLanguage);

    static TreeSitter.Language? tryLoadKotlinLanguage()
    {
        try { return new TreeSitter.Language("Kotlin"); } catch { }

        foreach (var candidate in getKotlinLibraryCandidates())
        {
            if (!File.Exists(candidate))
                continue;

            try { return new TreeSitter.Language(candidate, "tree_sitter_kotlin"); } catch { }
        }

        return null;
    }

    static IEnumerable<string> getKotlinLibraryCandidates()
    {
        var baseDir = AppContext.BaseDirectory;
        var fileName = OperatingSystem.IsWindows() ? "tree-sitter-kotlin.dll"
            : OperatingSystem.IsMacOS() ? "libtree-sitter-kotlin.dylib"
            : "libtree-sitter-kotlin.so";

        yield return Path.Combine(baseDir, fileName);

        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var rid = OperatingSystem.IsWindows() ? $"win-{arch}"
            : OperatingSystem.IsMacOS() ? $"osx-{arch}"
            : OperatingSystem.IsLinux() ? $"linux-{arch}"
            : string.Empty;

        if (!string.IsNullOrEmpty(rid))
            yield return Path.Combine(baseDir, "runtimes", rid, "native", fileName);
    }

    static readonly string tsQuery = string.Join(" ",
        "(class_declaration name: (_) @name) @node",
        "(abstract_class_declaration name: (_) @name) @node",
        "(interface_declaration name: (_) @name) @node",
        "(enum_declaration name: (_) @name) @node",
        "(function_declaration name: (_) @name) @node",
        "(method_definition name: (_) @name) @node",
        "(method_signature name: (_) @name) @node",
        "(abstract_method_signature name: (_) @name) @node",
        "(public_field_definition name: (_) @name) @node",
        "(property_signature name: (_) @name) @node",
        "(type_alias_declaration name: (_) @name) @node",
        "(module name: (_) @name) @node",
        "(lexical_declaration (variable_declarator name: (_) @name) @node)",
        "(variable_declaration (variable_declarator name: (_) @name) @node)"
    );

    static readonly string jsQuery = string.Join(" ",
        "(class_declaration name: (_) @name) @node",
        "(function_declaration name: (_) @name) @node",
        "(method_definition name: (_) @name) @node",
        "(lexical_declaration (variable_declarator name: (_) @name) @node)",
        "(variable_declaration (variable_declarator name: (_) @name) @node)"
    );

    static readonly string javaQuery = string.Join(" ",
        "(class_declaration name: (_) @name) @node",
        "(interface_declaration name: (_) @name) @node",
        "(enum_declaration name: (_) @name) @node",
        "(record_declaration name: (_) @name) @node",
        "(method_declaration name: (_) @name) @node",
        "(constructor_declaration name: (_) @name) @node",
        "(field_declaration (variable_declarator name: (_) @name)) @node",
        "(annotation_type_declaration name: (_) @name) @node"
    );

    static readonly string pythonQuery = string.Join(" ",
        "(class_definition name: (_) @name) @node",
        "(function_definition name: (_) @name) @node"
    );
    static readonly string goQuery = string.Join(" ",
        "(type_spec name: (_) @name) @node",
        "(function_declaration name: (_) @name) @node",
        "(method_declaration name: (_) @name) @node"
    );

    static readonly string rustQuery = string.Join(" ",
        "(struct_item name: (_) @name) @node",
        "(enum_item name: (_) @name) @node",
        "(trait_item name: (_) @name) @node",
        "(function_item name: (_) @name) @node"
    );

    static readonly string cQuery = string.Join(" ",
        "(struct_specifier name: (_) @name) @node",
        "(function_definition declarator: (function_declarator declarator: (_) @name)) @node",
        "(declaration declarator: (function_declarator declarator: (_) @name)) @node",
        "(enum_specifier name: (_) @name) @node",
        "(union_specifier name: (_) @name) @node",
        "(declaration declarator: (identifier) @name) @node",
        "(declaration declarator: (init_declarator declarator: (identifier) @name)) @node",
        "(declaration declarator: (pointer_declarator declarator: (identifier) @name)) @node",
        "(declaration declarator: (array_declarator declarator: (identifier) @name)) @node"
    );

    static readonly string cppQuery = string.Join(" ",
        "(class_specifier name: (_) @name) @node",
        "(struct_specifier name: (_) @name) @node",
        "(enum_specifier name: (_) @name) @node",
        "(union_specifier name: (_) @name) @node",
        "(function_definition declarator: (function_declarator declarator: (_) @name)) @node",
        "(declaration declarator: (function_declarator declarator: (_) @name)) @node",
        "(namespace_definition name: (_) @name) @node",
        "(type_definition declarator: (_) @name) @node",
        "(alias_declaration name: (_) @name) @node",
        "(declaration declarator: (identifier) @name) @node",
        "(declaration declarator: (init_declarator declarator: (identifier) @name)) @node",
        "(declaration declarator: (pointer_declarator declarator: (identifier) @name)) @node",
        "(declaration declarator: (array_declarator declarator: (identifier) @name)) @node"
    );

    static readonly string kotlinQuery = string.Join(" ",
        "(class_declaration (type_identifier) @name) @node",
        "(object_declaration (type_identifier) @name) @node",
        "(function_declaration (simple_identifier) @name) @node",
        "(property_declaration (variable_declaration (simple_identifier) @name)) @node",
        "(type_alias (type_identifier) @name) @node"
    );

    static readonly HashSet<string> methodLikeTypes = new(StringComparer.Ordinal)
    {
        "method_definition", "method_signature", "abstract_method_signature",
        "function_declaration", "method_declaration", "constructor_declaration",
        "function_definition", "function_item",
    };

    static readonly HashSet<string> classLikeTypes = new(StringComparer.Ordinal)
    {
        "class_declaration", "abstract_class_declaration",
        "interface_declaration", "enum_declaration",
        "record_declaration", "annotation_type_declaration",
        "struct_declaration",
        "class_definition", "struct_item", "trait_item", "enum_item", "impl_item",
        "class_specifier", "struct_specifier", "enum_specifier",
        "namespace_definition",
        "object_declaration", "companion_object",
    };

    static readonly HashSet<string> variableDeclTypes = new(StringComparer.Ordinal)
    {
        "lexical_declaration", "variable_declaration",
    };

    // Namespace/module container nodes that qualify their members but may not be
    // indexed themselves (TS namespace → internal_module; declare module →
    // external_module; C++20 module_declaration). `module` is included for
    // explicitness even though tsKindMap already covers it.
    static readonly HashSet<string> namespaceLikeTypes = new(StringComparer.Ordinal)
    {
        "internal_module", "external_module",
        "module", "module_declaration", "namespace_declaration",
    };

    static readonly Dictionary<string, CodeSymbolKind> tsKindMap = new(StringComparer.Ordinal)
    {
        ["class_declaration"] = CodeSymbolKind.Class,
        ["abstract_class_declaration"] = CodeSymbolKind.Class,
        ["interface_declaration"] = CodeSymbolKind.Interface,
        ["enum_declaration"] = CodeSymbolKind.Enum,
        ["function_declaration"] = CodeSymbolKind.Function,
        ["method_definition"] = CodeSymbolKind.Method,
        ["method_signature"] = CodeSymbolKind.Method,
        ["abstract_method_signature"] = CodeSymbolKind.Method,
        ["public_field_definition"] = CodeSymbolKind.Property,
        ["property_signature"] = CodeSymbolKind.Property,
        ["type_alias_declaration"] = CodeSymbolKind.TypeAlias,
        ["module"] = CodeSymbolKind.Module,
    };

    static readonly Dictionary<string, CodeSymbolKind> jsKindMap = new(StringComparer.Ordinal)
    {
        ["class_declaration"] = CodeSymbolKind.Class,
        ["function_declaration"] = CodeSymbolKind.Function,
        ["method_definition"] = CodeSymbolKind.Method,
    };

    static readonly Dictionary<string, CodeSymbolKind> javaKindMap = new(StringComparer.Ordinal)
    {
        ["class_declaration"] = CodeSymbolKind.Class,
        ["interface_declaration"] = CodeSymbolKind.Interface,
        ["enum_declaration"] = CodeSymbolKind.Enum,
        ["record_declaration"] = CodeSymbolKind.Record,
        ["method_declaration"] = CodeSymbolKind.Method,
        ["constructor_declaration"] = CodeSymbolKind.Constructor,
        ["field_declaration"] = CodeSymbolKind.Field,
        ["annotation_type_declaration"] = CodeSymbolKind.Annotation,
    };

    static readonly Dictionary<string, CodeSymbolKind> pythonKindMap = new(StringComparer.Ordinal)
    {
        ["class_definition"] = CodeSymbolKind.Class,
        ["function_definition"] = CodeSymbolKind.Function,
    };

    static readonly Dictionary<string, CodeSymbolKind> goKindMap = new(StringComparer.Ordinal)
    {
        ["type_spec"] = CodeSymbolKind.Class,
        ["function_declaration"] = CodeSymbolKind.Function,
        ["method_declaration"] = CodeSymbolKind.Method,
    };

    static readonly Dictionary<string, CodeSymbolKind> rustKindMap = new(StringComparer.Ordinal)
    {
        ["struct_item"] = CodeSymbolKind.Struct,
        ["enum_item"] = CodeSymbolKind.Enum,
        ["trait_item"] = CodeSymbolKind.Interface,
        ["function_item"] = CodeSymbolKind.Function,
    };

    static readonly Dictionary<string, CodeSymbolKind> cKindMap = new(StringComparer.Ordinal)
    {
        ["struct_specifier"] = CodeSymbolKind.Struct,
        ["function_definition"] = CodeSymbolKind.Function,
        ["declaration"] = CodeSymbolKind.Function,
        ["enum_specifier"] = CodeSymbolKind.Enum,
        ["union_specifier"] = CodeSymbolKind.Struct,
    };

    static readonly Dictionary<string, CodeSymbolKind> cppKindMap = new(StringComparer.Ordinal)
    {
        ["class_specifier"] = CodeSymbolKind.Class,
        ["struct_specifier"] = CodeSymbolKind.Struct,
        ["enum_specifier"] = CodeSymbolKind.Enum,
        ["union_specifier"] = CodeSymbolKind.Struct,
        ["function_definition"] = CodeSymbolKind.Function,
        ["declaration"] = CodeSymbolKind.Function,
        ["namespace_definition"] = CodeSymbolKind.Module,
        ["type_definition"] = CodeSymbolKind.TypeAlias,
        ["alias_declaration"] = CodeSymbolKind.TypeAlias,
    };

    static readonly Dictionary<string, CodeSymbolKind> kotlinKindMap = new(StringComparer.Ordinal)
    {
        ["class_declaration"] = CodeSymbolKind.Class,
        ["object_declaration"] = CodeSymbolKind.Class,
        ["function_declaration"] = CodeSymbolKind.Function,
        ["property_declaration"] = CodeSymbolKind.Property,
        ["type_alias"] = CodeSymbolKind.TypeAlias,
    };

    static bool isInsideClass(Node node)
    {
        var current = node.Parent;
        while (current != default)
        {
            if (current.Type is "class_definition" or "impl_item"
                or "class_specifier" or "struct_specifier"
                or "class_declaration" or "object_declaration" or "companion_object")
                return true;
            if (current.Type is "program" or "module" or "translation_unit" or "source_file")
                return false;
            current = current.Parent;
        }
        return false;
    }

    readonly ILogger<TreeSitterSymbolExtractor> logger;

    public TreeSitterSymbolExtractor(ILogger<TreeSitterSymbolExtractor> logger)
    {
        this.logger = logger;
        this.logger.LogDebug("TreeSitterSymbolExtractor created");
    }

    void processMatch(
        QueryMatch match,
        LanguageConfig config,
        string fileText,
        string filePath,
        Parsing.Language language,
        List<Symbol> symbols,
        HashSet<string> seenFullNames)
    {
        var nodeCap = match.Captures.FirstOrDefault(c => c.Name == "node");
        var nameCap = match.Captures.FirstOrDefault(c => c.Name == "name");

        if (nodeCap?.Node == default || nameCap?.Node == default)
            return;

        var node = nodeCap.Node;
        var nameNode = nameCap.Node;
        var nodeType = node.Type;

        // Handle variable declarations: only include top-level ones
        if (variableDeclTypes.Contains(nodeType))
            nodeType = "variable_declarator";

        if (nodeType == "variable_declarator" && !isTopLevelVariable(node))
            return;

        // C/C++: distinguish variable declarations from function prototypes
        if (nodeType == "declaration")
        {
            var declField = node.Fields.FirstOrDefault(f => f.Key == "declarator");
            if (declField.Key != null && declField.Value.Type != "function_declarator")
            {
                if (node.Parent?.Type is "translation_unit" or "template_declaration")
                    nodeType = "variable_declarator";
                else
                    return;
            }
        }

        var kind = getKind(nodeType, config.KindMap);
        if (kind == null)
            return;

        // Python: reclassify function_definition inside class_definition as Method
        if (nodeType == "function_definition" && isInsideClass(node))
            kind = CodeSymbolKind.Method;

        // Rust: reclassify function_item inside impl_item as Method
        if (nodeType == "function_item" && isInsideClass(node))
            kind = CodeSymbolKind.Method;

        // Kotlin: reclassify function_declaration inside class/object as Method
        if (nodeType == "function_declaration" && isInsideClass(node))
            kind = CodeSymbolKind.Method;

        if (nodeType == "class_declaration" && language == Parsing.Language.Kotlin)
        {
            if (node.NamedChildren.Any(c => c.Type == "enum_class_body"))
                kind = CodeSymbolKind.Enum;
            else if (node.Text?.TrimStart().StartsWith("interface ", StringComparison.Ordinal) == true)
                kind = CodeSymbolKind.Interface;
        }

        var name = nameNode.Text;
        var simpleName = name;
        var lineRange = new LineRange(
            node.StartPosition.Row + 1,
            node.EndPosition.Row + 1);

        var fullName = buildFullName(node, kind.Value, config, name);
        var modifiers = extractModifiers(node, fileText);
        var documentation = extractDocumentation(node, fileText);

        if (fullName is null || !seenFullNames.Add(fullName))
            return;

        symbols.Add(new Symbol(
            name,
            kind.Value,
            filePath,
            lineRange,
            fullName,
            modifiers,
            simpleName,
            documentation,
            language));
    }

    public IReadOnlyList<Symbol> Extract(ParseResult result, string filePath)
    {
        if (result.TsTree is not Tree tree)
            return Array.Empty<Symbol>();

        var root = tree.RootNode;
        var config = getLanguageConfig(result.Language);

        if (config == null)
            return Array.Empty<Symbol>();

        var symbols = new List<Symbol>();
        var seenFullNames = new HashSet<string>();

        try
        {
            using var query = new Query(config.Value.Language, config.Value.Query);
            using var cursor = query.Execute(root);

            foreach (var match in cursor.Matches)
                processMatch(match, config.Value, result.FileText, filePath, result.Language, symbols, seenFullNames);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Tree-sitter query failed for: {FilePath}", filePath);
        }

        logger.LogDebug("Extracted {Count} symbols from {File}", symbols.Count, filePath);

        return symbols;
    }
}
