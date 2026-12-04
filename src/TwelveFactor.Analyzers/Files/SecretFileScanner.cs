using TwelveFactor.Analyzers.Json;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Files;

/// <summary>
/// TF0302: finds credentials in checked-in settings files such as appsettings*.json and
/// launchSettings.json. Each string value is checked on its own (connection strings with
/// passwords, known token formats) and against its key name (ApiKey, ClientSecret, ...).
/// </summary>
public static class SecretFileScanner
{
    public static IReadOnlyList<FileFinding> Scan(string path, string text)
    {
        var findings = new List<FileFinding>();
        if (!FileClassifier.IsSettingsFile(path))
        {
            return findings;
        }

        JsonValue root;
        try
        {
            root = JsonParser.Parse(text);
        }
        catch (JsonParseException)
        {
            return findings;
        }

        Walk(root, keyPath: string.Empty, keyName: null, findings);
        return findings;
    }

    private static void Walk(JsonValue value, string keyPath, string? keyName, List<FileFinding> findings)
    {
        switch (value.Kind)
        {
            case JsonValueKind.Object:
                foreach (var property in value.Properties)
                {
                    string childPath = keyPath.Length == 0 ? property.Name : keyPath + ":" + property.Name;
                    Walk(property.Value, childPath, property.Name, findings);
                }

                break;
            case JsonValueKind.Array:
                for (int i = 0; i < value.Items.Count; i++)
                {
                    Walk(value.Items[i], keyPath + ":" + i, keyName, findings);
                }

                break;
            case JsonValueKind.String:
                string? reason = SecretDetector.DescribeSecret(value.Text!);
                if (reason == null
                    && keyName != null
                    && SecretDetector.IsCredentialName(keyName, out bool passwordLike)
                    && SecretDetector.LooksLikeCredentialValue(value.Text!, passwordLike))
                {
                    reason = "holds a credential";
                }

                if (reason != null)
                {
                    findings.Add(new FileFinding("TF0302", RuleLevel.Violation, value.Start, value.Length, keyPath, reason));
                }

                break;
        }
    }
}
