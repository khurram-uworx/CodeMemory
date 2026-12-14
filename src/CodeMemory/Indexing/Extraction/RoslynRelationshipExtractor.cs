using CodeMemory.Indexing.Graph;
using CodeMemory.Indexing.Parsing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging;

namespace CodeMemory.Indexing.Extraction;

public sealed class RoslynRelationshipExtractor : IRelationshipExtractor
{
    static string? extractIdentifier(TypeSyntax type)
        => type switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            QualifiedNameSyntax qn => qn.ToString(),
            GenericNameSyntax gn => gn.Identifier.Text,
            NullableTypeSyntax nt => extractIdentifier(nt.ElementType),
            ArrayTypeSyntax at => extractIdentifier(at.ElementType),
            _ => null,
        };

    static string relationshipId(string source, string target, string type)
        => $"{source}->{target}:{type}";

    static Symbol? findContainingSymbol(SyntaxNode node, IReadOnlyList<Symbol> symbols, string filePath)
    {
        var lineSpan = node.GetLocation().GetLineSpan();
        var line = lineSpan.StartLinePosition.Line + 1;

        return symbols
            .Where(s => s.FilePath == filePath && s.LineRange.Start <= line && s.LineRange.End >= line)
            .OrderBy(s => s.LineRange.End - s.LineRange.Start)
            .FirstOrDefault();
    }

    static Symbol? findSymbolByName(string name,
        ILookup<string, Symbol> byName, ILookup<string, Symbol> byFullName, string? filePath = null)
    {
        if (primitiveTypes.Contains(name))
            return null;

        if (byFullName.Contains(name))
            return byFullName[name].First();

        var candidates = collectCandidates(name, byName);
        if (candidates.Count == 0)
            return null;
        if (candidates.Count == 1)
            return candidates[0];

        if (filePath != null)
        {
            var resolved = preferFamily(candidates.Where(c => c.FilePath == filePath).ToList());
            if (resolved != null)
                return resolved;
        }

        return preferFamily(candidates);
    }

    static List<Symbol> collectCandidates(string name, ILookup<string, Symbol> byName)
    {
        if (byName.Contains(name))
            return byName[name].ToList();

        var withParens = $"{name}()";
        if (byName.Contains(withParens))
            return byName[withParens].ToList();

        var result = new List<Symbol>();
        var prefix = name + "(";
        foreach (var entry in byName)
            if (entry.Key.StartsWith(prefix, StringComparison.Ordinal))
                result.AddRange(entry);
        return result;
    }

    static Symbol? preferFamily(IReadOnlyList<Symbol> candidates)
    {
        if (candidates.Count == 0)
            return null;
        if (candidates.Count == 1)
            return candidates[0];

        var parents = candidates
            .Select(c =>
            {
                var dot = c.FullName.LastIndexOf('.');
                return dot > 0 ? c.FullName[..dot] : c.FullName;
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return parents.Count == 1 ? candidates[0] : null;
    }

    static readonly HashSet<string> primitiveTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "long", "short", "byte", "sbyte", "uint", "ulong", "ushort",
        "float", "double", "decimal", "bool", "char", "string", "object",
        "void", "var", "dynamic", "nint", "nuint"
    };

    readonly ILogger<RoslynRelationshipExtractor> logger;

    public RoslynRelationshipExtractor(ILogger<RoslynRelationshipExtractor> logger)
    {
        this.logger = logger;
    }

    void addRelationship(string sourceId, string targetId, string type,
        HashSet<string> seen, List<Relationship> results)
    {
        if (seen.Add(relationshipId(sourceId, targetId, type)))
        {
            results.Add(new Relationship(sourceId, targetId, type));
            logger.LogDebug("Relationship: {Source} --[{Type}]--> {Target}",
                sourceId, type, targetId);
        }
    }

    Symbol? resolveSourceForNode(SyntaxNode node, IReadOnlyList<Symbol> symbols, string filePath)
    {
        var member = node.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
        return member != null ? findContainingSymbol(member, symbols, filePath) : null;
    }

    Symbol? resolveTargetForType(TypeSyntax type, ILookup<string, Symbol> byName, ILookup<string, Symbol> byFullName, string? filePath = null)
    {
        var typeName = extractIdentifier(type);
        if (typeName == null || primitiveTypes.Contains(typeName))
            return null;

        return findSymbolByName(typeName, byName, byFullName, filePath);
    }

    static string? findEnclosingTypeFullName(SyntaxNode node, IReadOnlyList<Symbol> symbols, string filePath)
    {
        var lineSpan = node.GetLocation().GetLineSpan();
        var line = lineSpan.StartLinePosition.Line + 1;
        var typeSymbol = symbols
            .Where(s => s.FilePath == filePath
                && s.Kind is CodeSymbolKind.Class or CodeSymbolKind.Interface or CodeSymbolKind.Struct or CodeSymbolKind.Enum or CodeSymbolKind.Record
                && s.LineRange.Start <= line && s.LineRange.End >= line)
            .OrderBy(s => s.LineRange.End - s.LineRange.Start)
            .FirstOrDefault();
        return typeSymbol?.FullName;
    }

    static string? extractTypeNameFromTypeSyntax(TypeSyntax? type)
    {
        if (type == null) return null;
        if (type is IdentifierNameSyntax { Identifier.Text: "var" }) return null;
        return extractIdentifier(type);
    }

    static string? findDeclaredTypeName(SyntaxNode contextNode, string name)
    {
        var method = contextNode.AncestorsAndSelf().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
        if (method != null)
        {
            foreach (var param in method.ParameterList.Parameters)
            {
                if (param.Identifier.Text == name)
                    return extractTypeNameFromTypeSyntax(param.Type);
            }

            foreach (var localDecl in method.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
            {
                var declaredType = extractTypeNameFromTypeSyntax(localDecl.Declaration.Type);
                foreach (var variable in localDecl.Declaration.Variables)
                {
                    if (variable.Identifier.Text != name) continue;
                    if (declaredType != null) return declaredType;
                    if (variable.Initializer?.Value is ObjectCreationExpressionSyntax creation)
                        return extractIdentifier(creation.Type);
                }
            }
        }

        var typeDecl = contextNode.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault();
        if (typeDecl != null)
        {
            foreach (var member in typeDecl.Members)
            {
                switch (member)
                {
                    case FieldDeclarationSyntax field:
                        if (field.Declaration.Variables.Any(v => v.Identifier.Text == name))
                        {
                            var declaredType = extractTypeNameFromTypeSyntax(field.Declaration.Type);
                            if (declaredType != null) return declaredType;
                            var variable = field.Declaration.Variables.FirstOrDefault(v => v.Identifier.Text == name);
                            if (variable?.Initializer?.Value is ObjectCreationExpressionSyntax creation)
                                return extractIdentifier(creation.Type);
                        }
                        break;
                    case PropertyDeclarationSyntax prop when prop.Identifier.Text == name:
                        var propType = extractTypeNameFromTypeSyntax(prop.Type);
                        if (propType != null) return propType;
                        if (prop.Initializer?.Value is ObjectCreationExpressionSyntax propCreation)
                            return extractIdentifier(propCreation.Type);
                        break;
                }
            }
        }

        return null;
    }

    static string? resolveReceiverTypeName(ExpressionSyntax receiver, SyntaxNode contextNode,
        IReadOnlyList<Symbol> symbols, string filePath, ILookup<string, Symbol> byName, ILookup<string, Symbol> byFullName)
    {
        switch (receiver)
        {
            case ThisExpressionSyntax:
            case BaseExpressionSyntax:
                return findEnclosingTypeFullName(contextNode, symbols, filePath);
            case IdentifierNameSyntax id:
            {
                var name = id.Identifier.Text;
                if (name is "this" or "base")
                    return findEnclosingTypeFullName(contextNode, symbols, filePath);

                var typeName = findDeclaredTypeName(contextNode, name);
                if (typeName != null && !primitiveTypes.Contains(typeName))
                {
                    var typeSymbol = findSymbolByName(typeName, byName, byFullName, filePath);
                    if (typeSymbol != null) return typeSymbol.FullName;
                }

                // Static call on an in-index type (e.g. MyUtil.Helper()).
                var typeSym = findSymbolByName(name, byName, byFullName, filePath);
                if (typeSym != null && typeSym.Kind is CodeSymbolKind.Class or CodeSymbolKind.Interface or CodeSymbolKind.Struct or CodeSymbolKind.Enum or CodeSymbolKind.Record)
                    return typeSym.FullName;

                return null;
            }
            case ObjectCreationExpressionSyntax creation:
            {
                var typeName = extractIdentifier(creation.Type);
                if (typeName == null) return null;
                var typeSymbol = findSymbolByName(typeName, byName, byFullName, filePath);
                return typeSymbol?.FullName;
            }
            case ParenthesizedExpressionSyntax paren:
                return resolveReceiverTypeName(paren.Expression, contextNode, symbols, filePath, byName, byFullName);
            case CastExpressionSyntax cast:
                return resolveReceiverTypeName(cast.Expression, contextNode, symbols, filePath, byName, byFullName);
            default:
                return null;
        }
    }

    // internal because of tests
    internal IReadOnlyList<Relationship> ExtractRelationships(
        SyntaxTree syntaxTree, IReadOnlyList<Symbol> symbols, string filePath)
    {
        var root = syntaxTree.GetRoot();
        var results = new List<Relationship>();
        var seen = new HashSet<string>();

        var byName = symbols.ToLookup(s => s.Name);
        var byFullName = symbols.ToLookup(s => s.FullName);

        foreach (var typeDecl in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            if (typeDecl.BaseList == null)
                continue;

            var sourceSymbol = findContainingSymbol(typeDecl, symbols, filePath);
            if (sourceSymbol == null)
                continue;

            foreach (var baseType in typeDecl.BaseList.Types)
            {
                var target = resolveTargetForType(baseType.Type, byName, byFullName);
                if (target == null)
                    continue;

                var relType = target.Kind == CodeSymbolKind.Interface ? RelationshipTypes.Implements : RelationshipTypes.Inherits;
                addRelationship(sourceSymbol.FullName, target.FullName, relType, seen, results);
            }
        }

        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var source = resolveSourceForNode(invocation, symbols, filePath);
            if (source == null)
                continue;

            string? methodName;
            Symbol? target = null;

            if (invocation.Expression is MemberAccessExpressionSyntax ma)
            {
                methodName = ma.Name.Identifier.Text;
                if (methodName == null || primitiveTypes.Contains(methodName))
                    continue;

                if (ma.Expression is ThisExpressionSyntax or BaseExpressionSyntax)
                {
                    var enclosingType = findEnclosingTypeFullName(invocation, symbols, filePath);
                    target = enclosingType != null
                        ? symbols.FirstOrDefault(s =>
                            s.FullName.StartsWith(enclosingType + ".", StringComparison.Ordinal)
                            && (s.Name == methodName || s.Name == methodName + "()" || s.Name.StartsWith(methodName + "(", StringComparison.Ordinal)))
                          ?? findSymbolByName(methodName, byName, byFullName, filePath)
                        : findSymbolByName(methodName, byName, byFullName, filePath);
                }
                else
                {
                    var receiverType = resolveReceiverTypeName(ma.Expression, invocation, symbols, filePath, byName, byFullName);
                    if (receiverType == null)
                        continue; // unresolved receiver -> omit edge (#146)

                    target = symbols.FirstOrDefault(s =>
                        s.FullName.StartsWith(receiverType + ".", StringComparison.Ordinal)
                        && (s.Name == methodName || s.Name == methodName + "()" || s.Name.StartsWith(methodName + "(", StringComparison.Ordinal)));
                }
            }
            else if (invocation.Expression is IdentifierNameSyntax id)
            {
                methodName = id.Identifier.Text;
                if (methodName == null || primitiveTypes.Contains(methodName))
                    continue;
                target = findSymbolByName(methodName, byName, byFullName, filePath);
            }
            else
            {
                continue;
            }

            if (target == null || target.FullName == source.FullName)
                continue;

            addRelationship(source.FullName, target.FullName, RelationshipTypes.Calls, seen, results);
        }

        foreach (var creation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            var source = resolveSourceForNode(creation, symbols, filePath);
            if (source == null)
                continue;

            var target = resolveTargetForType(creation.Type, byName, byFullName);
            if (target == null)
                continue;

            addRelationship(source.FullName, target.FullName, RelationshipTypes.References, seen, results);
        }

        foreach (var variable in root.DescendantNodes().OfType<VariableDeclarationSyntax>())
        {
            var source = resolveSourceForNode(variable, symbols, filePath);
            if (source == null)
                continue;

            var target = resolveTargetForType(variable.Type, byName, byFullName);
            if (target == null)
                continue;

            addRelationship(source.FullName, target.FullName, RelationshipTypes.References, seen, results);
        }

        foreach (var property in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
        {
            var source = findContainingSymbol(property, symbols, filePath);
            if (source == null)
                continue;

            var target = resolveTargetForType(property.Type, byName, byFullName);
            if (target == null)
                continue;

            addRelationship(source.FullName, target.FullName, RelationshipTypes.References, seen, results);
        }

        foreach (var parameter in root.DescendantNodes().OfType<ParameterSyntax>())
        {
            if (parameter.Type == null)
                continue;

            var source = resolveSourceForNode(parameter, symbols, filePath);
            if (source == null)
                continue;

            var target = resolveTargetForType(parameter.Type, byName, byFullName);
            if (target == null)
                continue;

            addRelationship(source.FullName, target.FullName, RelationshipTypes.References, seen, results);
        }

        logger.LogDebug("Extracted {Count} relationships from {File}", results.Count, filePath);
        return results;
    }

    public IReadOnlyList<Relationship> ExtractRelationships(ParseResult result, IReadOnlyList<Symbol> symbols, string filePath)
        => ExtractRelationships(result.RoslynTree!, symbols, filePath);
}
