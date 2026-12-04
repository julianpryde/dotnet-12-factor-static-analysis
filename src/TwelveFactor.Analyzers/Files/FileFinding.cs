using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Files;

/// <summary>
/// A finding in a non-code file. <see cref="MessageArguments"/> fill the rule's message format,
/// so the analyzer and the CLI word findings identically.
/// </summary>
public sealed class FileFinding
{
    public FileFinding(string ruleId, RuleLevel level, int start, int length, params string[] messageArguments)
    {
        RuleId = ruleId;
        Level = level;
        Start = start;
        Length = length;
        MessageArguments = messageArguments;
    }

    public string RuleId { get; }

    public RuleLevel Level { get; }

    public int Start { get; }

    public int Length { get; }

    public IReadOnlyList<string> MessageArguments { get; }
}

/// <summary>Recognises the files the file scanners understand, by name.</summary>
public static class FileClassifier
{
    /// <summary>Settings files that should never hold secrets (TF0302).</summary>
    public static bool IsSettingsFile(string path)
    {
        string name = FileName(path);
        return IsAppSettings(name)
            || Eq(name, "launchSettings.json")
            || Eq(name, "local.settings.json")
            || Eq(name, "secrets.json");
    }

    /// <summary>Files that can configure logging (TF1101).</summary>
    public static bool IsLoggingConfig(string path)
    {
        string name = FileName(path);
        return IsAppSettings(name)
            || (name.StartsWith("nlog", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".config", StringComparison.OrdinalIgnoreCase))
            || name.EndsWith(".nlog", StringComparison.OrdinalIgnoreCase)
            || (name.StartsWith("log4net", StringComparison.OrdinalIgnoreCase) && (name.EndsWith(".config", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            || Eq(name, "web.config")
            || Eq(name, "app.config");
    }

    public static bool IsJson(string path) => FileName(path).EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    public static string FileName(string path)
    {
        string normalized = path.Replace('\\', '/');
        return normalized.Substring(normalized.LastIndexOf('/') + 1);
    }

    private static bool IsAppSettings(string name) =>
        name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
