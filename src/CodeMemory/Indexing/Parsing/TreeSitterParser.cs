using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using TreeSitter;

namespace CodeMemory.Indexing.Parsing;

public sealed class TreeSitterParser : ILanguageParser
{
    static readonly Dictionary<Language, TreeSitter.Language> languageMap = new()
    {
        [Language.TypeScript] = new TreeSitter.Language("TypeScript"),
        [Language.JavaScript] = new TreeSitter.Language("JavaScript"),
        [Language.Java] = new TreeSitter.Language("Java"),
        [Language.Python] = new TreeSitter.Language("Python"),
        [Language.Go] = new TreeSitter.Language("Go"),
        [Language.Rust] = new TreeSitter.Language("Rust"),
        [Language.C] = new TreeSitter.Language("C"),
        [Language.Cpp] = new TreeSitter.Language("Cpp"),
        [Language.HTML] = new TreeSitter.Language("HTML"),
    };

    static readonly Lazy<TreeSitter.Language?> kotlinLanguage = new(tryLoadKotlinLanguage);

    static TreeSitter.Language? tryLoadKotlinLanguage()
    {
        try
        {
            return new TreeSitter.Language("Kotlin");
        }
        catch
        {
        }

        foreach (var candidate in getKotlinLibraryCandidates())
        {
            if (!File.Exists(candidate))
                continue;

            try
            {
                return new TreeSitter.Language(candidate, "tree_sitter_kotlin");
            }
            catch
            {
            }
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

        var rid = getRuntimeRid();
        if (!string.IsNullOrEmpty(rid))
            yield return Path.Combine(baseDir, "runtimes", rid, "native", fileName);
    }

    static string getRuntimeRid()
    {
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        if (OperatingSystem.IsWindows()) return $"win-{arch}";
        if (OperatingSystem.IsMacOS()) return $"osx-{arch}";
        if (OperatingSystem.IsLinux()) return $"linux-{arch}";
        return string.Empty;
    }

    readonly ILogger<TreeSitterParser> logger;

    public TreeSitterParser(ILogger<TreeSitterParser> logger)
        => this.logger = logger;

    public async Task<ParseResult?> ParseAsync(string filePath, CancellationToken cancellationToken = default)
    {
        string text;
        try
        {
            text = await File.ReadAllTextAsync(filePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Failed to read file: {FilePath}", filePath);
            return null;
        }

        var lang = LanguageDetector.Detect(filePath, text);
        if (lang == Parsing.Language.Unknown)
            return null;

        TreeSitter.Language? tsLanguage;
        if (lang == Language.Kotlin)
        {
            tsLanguage = kotlinLanguage.Value;
            if (tsLanguage == null)
            {
                logger.LogWarning("Kotlin tree-sitter grammar is not available. Skipping: {FilePath}", filePath);
                return null;
            }
        }
        else if (!languageMap.TryGetValue(lang, out tsLanguage))
            return null;

        try
        {
            using var parser = new Parser(tsLanguage!);
            var tree = parser.Parse(text);
            if (tree == null)
            {
                logger.LogWarning("Tree-sitter returned null tree for: {FilePath}", filePath);
                return null;
            }

            logger.LogDebug("Successfully parsed: {FilePath} ({Language})", filePath, lang);
            return new ParseResult(text, lang, null, tree);
        }
        catch (DllNotFoundException ex)
        {
            logger.LogError(ex, "Tree-sitter native DLLs not available on this platform");
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse file with tree-sitter: {FilePath}", filePath);
            return null;
        }
    }
}
