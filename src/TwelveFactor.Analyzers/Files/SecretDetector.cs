using System.Text.RegularExpressions;

namespace TwelveFactor.Analyzers.Files;

/// <summary>
/// Decides whether a string value is a credential. Used for code literals (TF0301) and settings
/// files (TF0302). The built-in patterns are deliberately few; the CLI can call gitleaks for a
/// full pattern set.
/// </summary>
public static class SecretDetector
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    private static readonly KnownPattern[] KnownPatterns =
    {
        new(@"-----BEGIN (?:RSA |EC |DSA |OPENSSH |ENCRYPTED |PGP )?PRIVATE KEY(?: BLOCK)?-----", "contains a private key"),
        new(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", "looks like an AWS access key ID"),
        new(@"\bgh[pousr]_[A-Za-z0-9]{36,}\b", "looks like a GitHub token"),
        new(@"\bgithub_pat_[A-Za-z0-9_]{60,}\b", "looks like a GitHub fine-grained token"),
        new(@"\bxox[abposr]-[A-Za-z0-9-]{10,}", "looks like a Slack token"),
        new(@"\b[rs]k_live_[A-Za-z0-9]{20,}\b", "looks like a Stripe live key"),
        new(@"\bAIza[0-9A-Za-z_\-]{35}\b", "looks like a Google API key"),
        new(@"\bSG\.[A-Za-z0-9_\-]{22}\.[A-Za-z0-9_\-]{43}\b", "looks like a SendGrid API key"),
    };

    // key=value pairs in ADO.NET, Azure, Redis and AMQP-style connection strings.
    private static readonly Regex ConnectionStringSecret = new(
        @"(?:^|[;,])\s*(?<key>password|pwd|accountkey|sharedaccesskey|sharedaccesssignature|clientsecret|client_secret|apikey|api_key)\s*=\s*(?<value>[^;,]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        Timeout);

    // scheme://user:password@host
    private static readonly Regex UrlCredentials = new(
        @"\b[a-z][a-z0-9+.\-]*://[^/\s:@]*:(?<value>[^/\s@]+)@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        Timeout);

    private static readonly Regex ConfigKeyPath = new(@"^[A-Za-z0-9_.\-]+(?::[A-Za-z0-9_.\-]+)+$", RegexOptions.CultureInvariant, Timeout);

    private static readonly Regex EnvironmentVariableName = new(@"^[A-Z][A-Z0-9_]*$", RegexOptions.CultureInvariant, Timeout);

    private static readonly string[] PasswordSuffixes = { "password", "passwd", "pwd", "passphrase" };

    private static readonly string[] SecretSuffixes =
    {
        "secret", "apikey", "accesskey", "secretkey", "privatekey", "signingkey", "sharedkey", "accountkey",
        "masterkey", "encryptionkey", "token", "credential", "credentials",
    };

    private static readonly string[] PlaceholderWords =
    {
        "placeholder", "your", "example", "changeme", "change-me", "change_me", "replace", "redacted", "dummy", "sample", "notset", "not-set",
    };

    private static readonly HashSet<string> PlaceholderValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "pwd", "passwd", "secret", "token", "apikey", "none", "null", "empty", "string", "n/a", "tbd", "todo",
    };

    /// <summary>
    /// Returns a short reason (for example "contains a 'Password' value") when the value on its own
    /// looks like a credential, otherwise null.
    /// </summary>
    public static string? DescribeSecret(string value)
    {
        if (value.Length < 6)
        {
            return null;
        }

        foreach (var pattern in KnownPatterns)
        {
            var match = SafeMatch(pattern.Regex, value);
            if (match.Success && match.Value.IndexOf("EXAMPLE", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return pattern.Description;
            }
        }

        for (var match = SafeMatch(ConnectionStringSecret, value); match.Success; match = SafeNext(match))
        {
            if (!IsPlaceholder(match.Groups["value"].Value))
            {
                return $"contains a '{match.Groups["key"].Value.Trim()}' value";
            }
        }

        for (var match = SafeMatch(UrlCredentials, value); match.Success; match = SafeNext(match))
        {
            if (!IsPlaceholder(match.Groups["value"].Value))
            {
                return "embeds a password in a URL";
            }
        }

        return null;
    }

    /// <summary>
    /// True when a parameter, property, variable or settings key name says it holds a credential,
    /// such as <c>Password</c>, <c>ApiKey</c>, <c>Stripe:SecretKey</c> or <c>GITHUB_TOKEN</c>.
    /// </summary>
    public static bool IsCredentialName(string name, out bool passwordLike)
    {
        passwordLike = false;
        string normalized = Normalize(LastKeySegment(name));
        if (normalized.Length == 0)
        {
            return false;
        }

        foreach (var suffix in PasswordSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.Ordinal))
            {
                passwordLike = true;
                return true;
            }
        }

        foreach (var suffix in SecretSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when a value stored under a credential name looks like a real credential rather than a
    /// placeholder, a config key path or an environment variable name.
    /// </summary>
    public static bool LooksLikeCredentialValue(string value, bool passwordLike)
    {
        string v = value.Trim();
        if (IsPlaceholder(v) || HasWhitespace(v) || SafeIsMatch(ConfigKeyPath, v) || SafeIsMatch(EnvironmentVariableName, v))
        {
            return false;
        }

        if (passwordLike)
        {
            return v.Length >= 4;
        }

        return v.Length >= 16 && ShannonEntropy(v) >= 3.0;
    }

    public static bool IsPlaceholder(string value)
    {
        string v = value.Trim();
        if (v.Length == 0 || PlaceholderValues.Contains(v))
        {
            return true;
        }

        bool allMask = true;
        foreach (char c in v)
        {
            if (c != '*' && c != 'x' && c != 'X' && c != '#' && c != '.' && c != '-' && c != '_' && c != '?')
            {
                allMask = false;
                break;
            }
        }

        if (allMask)
        {
            return true;
        }

        if (Wrapped(v, "{", "}") || Wrapped(v, "<", ">") || Wrapped(v, "[", "]") || Wrapped(v, "%", "%")
            || Wrapped(v, "#{", "}#") || Wrapped(v, "__", "__") || Wrapped(v, "$(", ")")
            || v.StartsWith("${", StringComparison.Ordinal) || v.StartsWith("@Microsoft.KeyVault(", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string lower = v.ToLowerInvariant();
        foreach (var word in PlaceholderWords)
        {
            if (lower.IndexOf(word, StringComparison.Ordinal) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    public static double ShannonEntropy(string value)
    {
        if (value.Length == 0)
        {
            return 0;
        }

        var counts = new Dictionary<char, int>();
        foreach (char c in value)
        {
            counts.TryGetValue(c, out int n);
            counts[c] = n + 1;
        }

        double entropy = 0;
        foreach (int count in counts.Values)
        {
            double p = (double)count / value.Length;
            entropy -= p * Math.Log(p, 2);
        }

        return entropy;
    }

    private static string LastKeySegment(string name)
    {
        int colon = name.LastIndexOf(':');
        int dunder = name.LastIndexOf("__", StringComparison.Ordinal);
        int cut = Math.Max(colon + 1, dunder >= 0 ? dunder + 2 : 0);
        return cut > 0 && cut < name.Length ? name.Substring(cut) : name;
    }

    private static string Normalize(string name)
    {
        var chars = new List<char>(name.Length);
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                chars.Add(char.ToLowerInvariant(c));
            }
        }

        return new string(chars.ToArray());
    }

    private static bool Wrapped(string v, string open, string close) =>
        v.Length >= open.Length + close.Length
        && v.StartsWith(open, StringComparison.Ordinal)
        && v.EndsWith(close, StringComparison.Ordinal);

    private static bool HasWhitespace(string v)
    {
        foreach (char c in v)
        {
            if (char.IsWhiteSpace(c))
            {
                return true;
            }
        }

        return false;
    }

    private static Match SafeMatch(Regex regex, string value)
    {
        try
        {
            return regex.Match(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return Match.Empty;
        }
    }

    private static Match SafeNext(Match match)
    {
        try
        {
            return match.NextMatch();
        }
        catch (RegexMatchTimeoutException)
        {
            return Match.Empty;
        }
    }

    private static bool SafeIsMatch(Regex regex, string value) => SafeMatch(regex, value).Success;

    private sealed class KnownPattern
    {
        public KnownPattern(string pattern, string description)
        {
            Regex = new Regex(pattern, RegexOptions.CultureInvariant, Timeout);
            Description = description;
        }

        public Regex Regex { get; }

        public string Description { get; }
    }
}
