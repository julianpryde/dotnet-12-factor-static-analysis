using System.Globalization;
using System.Text.RegularExpressions;
using TwelveFactor.Analyzers.Json;

namespace TwelveFactor.Analyzers.Configuration;

/// <summary>
/// Parses twelvefactor.json. Never throws: problems are collected in <see cref="TwelveFactorConfig.Diagnostics"/>
/// and the rest of the file is still used.
/// </summary>
public static class ConfigLoader
{
    private static readonly Regex RuleIdPattern = new(@"^(TF\d{4}|\*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Role[] RolePrecedence = { Role.Ignore, Role.Test, Role.Host, Role.Admin, Role.Adapter, Role.Core };

    private static readonly string[] TopLevelKeys =
    {
        "$schema", "profile", "apps", "roles", "backingServices", "environmentChecks", "logging", "ipc", "suppressions",
    };

    private static readonly string[] AppKeys = { "name", "project", "processTypes" };

    private static readonly string[] BackingServiceKeys = { "name", "kind", "version", "configKey", "coreMayUse", "adapters" };

    private static readonly string[] EnvironmentCheckKeys = { "allowedIn", "reason" };

    private static readonly string[] LoggingKeys = { "allowStderr", "allowedExporters" };

    private static readonly string[] IpcKeys = { "allowed" };

    private static readonly string[] SuppressionKeys = { "rule", "path", "reason", "expires" };

    public static TwelveFactorConfig Load(string text, string filePath)
    {
        var builder = new Builder(filePath);
        JsonValue root;
        try
        {
            root = JsonParser.Parse(text);
        }
        catch (JsonParseException ex)
        {
            builder.Error($"twelvefactor.json is not valid JSON: {ex.Message}", ex.Offset, 1);
            return builder.Build();
        }

        if (root.Kind != JsonValueKind.Object)
        {
            builder.Error("twelvefactor.json must contain a JSON object", root);
            return builder.Build();
        }

        foreach (var property in root.Properties)
        {
            switch (property.Name)
            {
                case "$schema":
                    break;
                case "profile":
                    ReadProfile(builder, property.Value);
                    break;
                case "apps":
                    ReadApps(builder, property.Value);
                    break;
                case "roles":
                    ReadRoles(builder, property.Value);
                    break;
                case "backingServices":
                    ReadBackingServices(builder, property.Value);
                    break;
                case "environmentChecks":
                    ReadEnvironmentChecks(builder, property.Value);
                    break;
                case "logging":
                    ReadLogging(builder, property.Value);
                    break;
                case "ipc":
                    ReadIpc(builder, property.Value);
                    break;
                case "suppressions":
                    ReadSuppressions(builder, property.Value);
                    break;
                default:
                    if (!property.Name.StartsWith("//", StringComparison.Ordinal))
                    {
                        builder.UnknownProperty(property, TopLevelKeys, where: null);
                    }

                    break;
            }
        }

        return builder.Build();
    }

    private static void ReadProfile(Builder b, JsonValue value)
    {
        if (!value.IsString)
        {
            b.Error("'profile' must be \"pragmatic\" or \"strict\"", value);
            return;
        }

        switch (value.Text!.ToLowerInvariant())
        {
            case "pragmatic":
                b.Profile = Profile.Pragmatic;
                break;
            case "strict":
                b.Profile = Profile.Strict;
                break;
            default:
                b.Error($"Unknown profile '{value.Text}'; use \"pragmatic\" or \"strict\"", value);
                break;
        }
    }

    private static void ReadApps(Builder b, JsonValue value)
    {
        if (!b.ExpectKind(value, JsonValueKind.Array, "'apps' must be an array"))
        {
            return;
        }

        foreach (var app in value.Items)
        {
            if (!b.ExpectKind(app, JsonValueKind.Object, "Each app must be an object"))
            {
                continue;
            }

            b.CheckKeys(app, AppKeys, "an app");

            string? name = b.ReadString(app, "name", required: true);
            string? project = b.ReadString(app, "project", required: false);
            var processTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var types = app.GetProperty("processTypes")?.Value;
            if (types != null && b.ExpectKind(types, JsonValueKind.Object, "'processTypes' must be an object of process type to project"))
            {
                foreach (var type in types.Properties)
                {
                    if (type.Value.IsString)
                    {
                        processTypes[type.Name] = type.Value.Text!;
                    }
                    else
                    {
                        b.Error($"Process type '{type.Name}' must name a project", type.Value);
                    }
                }
            }

            if (name != null)
            {
                b.Apps.Add(new AppDefinition(name, project, processTypes));
            }
        }
    }

    private static void ReadRoles(Builder b, JsonValue value)
    {
        if (!b.ExpectKind(value, JsonValueKind.Object, "'roles' must be an object of role name to path globs"))
        {
            return;
        }

        var byRole = new Dictionary<Role, List<Glob>>();
        foreach (var property in value.Properties)
        {
            if (property.Name.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (!RoleNames.TryParse(property.Name, out var role))
            {
                b.Error($"Unknown role '{property.Name}'; use core, adapter, host, admin, test or ignore", property.NameStart, property.NameEnd - property.NameStart);
                continue;
            }

            if (!byRole.TryGetValue(role, out var globs))
            {
                byRole[role] = globs = new List<Glob>();
            }

            globs.AddRange(b.ReadGlobs(property.Value, $"Role '{property.Name}'"));
        }

        foreach (var role in RolePrecedence)
        {
            if (byRole.TryGetValue(role, out var globs))
            {
                foreach (var glob in globs)
                {
                    b.Roles.Add(new RoleGlob(role, glob));
                }
            }
        }
    }

    private static void ReadBackingServices(Builder b, JsonValue value)
    {
        if (!b.ExpectKind(value, JsonValueKind.Array, "'backingServices' must be an array"))
        {
            return;
        }

        foreach (var service in value.Items)
        {
            if (!b.ExpectKind(service, JsonValueKind.Object, "Each backing service must be an object"))
            {
                continue;
            }

            b.CheckKeys(service, BackingServiceKeys, "a backing service");

            string? name = b.ReadString(service, "name", required: true);
            string? kind = b.ReadString(service, "kind", required: false);
            string? version = b.ReadString(service, "version", required: false);
            string? configKey = b.ReadString(service, "configKey", required: false);
            var coreMayUse = b.ReadStrings(service.GetProperty("coreMayUse")?.Value, "'coreMayUse'");
            var adapters = b.ReadGlobs(service.GetProperty("adapters")?.Value, "'adapters'");
            if (name != null)
            {
                b.BackingServices.Add(new BackingServiceDefinition(name, kind, version, configKey, coreMayUse, adapters));
            }
        }
    }

    private static void ReadEnvironmentChecks(Builder b, JsonValue value)
    {
        if (!b.ExpectKind(value, JsonValueKind.Object, "'environmentChecks' must be an object"))
        {
            return;
        }

        b.CheckKeys(value, EnvironmentCheckKeys, "'environmentChecks'");

        var allowed = value.GetProperty("allowedIn")?.Value;
        if (allowed != null)
        {
            var roles = new List<Role>();
            foreach (var name in b.ReadStringValues(allowed, "'allowedIn'"))
            {
                if (RoleNames.TryParse(name.Text, out var role))
                {
                    roles.Add(role);
                }
                else
                {
                    b.Error($"Unknown role '{name.Text}' in 'allowedIn'", name);
                }
            }

            b.EnvironmentChecksAllowedIn = roles;
        }

        b.EnvironmentChecksReason = b.ReadString(value, "reason", required: false);
    }

    private static void ReadLogging(Builder b, JsonValue value)
    {
        if (!b.ExpectKind(value, JsonValueKind.Object, "'logging' must be an object"))
        {
            return;
        }

        b.CheckKeys(value, LoggingKeys, "'logging'");

        var stderr = value.GetProperty("allowStderr")?.Value;
        if (stderr != null)
        {
            if (stderr.Kind == JsonValueKind.True || stderr.Kind == JsonValueKind.False)
            {
                b.AllowStderr = stderr.Kind == JsonValueKind.True;
            }
            else
            {
                b.Error("'allowStderr' must be true or false", stderr);
            }
        }

        b.AllowedExporters.AddRange(b.ReadStrings(value.GetProperty("allowedExporters")?.Value, "'allowedExporters'"));
    }

    private static void ReadIpc(Builder b, JsonValue value)
    {
        if (b.ExpectKind(value, JsonValueKind.Object, "'ipc' must be an object"))
        {
            b.CheckKeys(value, IpcKeys, "'ipc'");
            b.AllowedIpc.AddRange(b.ReadStrings(value.GetProperty("allowed")?.Value, "'allowed'"));
        }
    }

    private static void ReadSuppressions(Builder b, JsonValue value)
    {
        if (!b.ExpectKind(value, JsonValueKind.Array, "'suppressions' must be an array"))
        {
            return;
        }

        foreach (var item in value.Items)
        {
            if (!b.ExpectKind(item, JsonValueKind.Object, "Each suppression must be an object"))
            {
                continue;
            }

            b.CheckKeys(item, SuppressionKeys, "a suppression");

            string? rule = b.ReadString(item, "rule", required: true);
            string? path = b.ReadString(item, "path", required: true);
            string? reason = b.ReadString(item, "reason", required: true);
            string? expires = b.ReadString(item, "expires", required: true);
            bool valid = rule != null && path != null && reason != null && expires != null;

            if (rule != null && !RuleIdPattern.IsMatch(rule))
            {
                b.Error($"'{rule}' is not a rule ID such as TF0304", item.GetProperty("rule")!.Value);
                valid = false;
            }

            if (reason != null && reason.Trim().Length == 0)
            {
                b.Error("A suppression needs a reason", item.GetProperty("reason")!.Value);
                valid = false;
            }

            DateTime expiry = default;
            if (expires != null && !DateTime.TryParseExact(expires, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out expiry))
            {
                b.Error($"'expires' must be a date in yyyy-MM-dd form, not '{expires}'", item.GetProperty("expires")!.Value);
                valid = false;
            }

            if (valid)
            {
                b.Suppressions.Add(new SuppressionDefinition(rule!.ToUpperInvariant(), Glob.Create(path!), reason!, expiry, item.Start, item.Length));
            }
        }
    }

    private sealed class Builder
    {
        private readonly string _filePath;

        public Builder(string filePath)
        {
            _filePath = filePath;
        }

        public Profile Profile { get; set; } = Profile.Pragmatic;

        public List<AppDefinition> Apps { get; } = new();

        public List<RoleGlob> Roles { get; } = new();

        public List<BackingServiceDefinition> BackingServices { get; } = new();

        public IReadOnlyList<Role> EnvironmentChecksAllowedIn { get; set; } = new[] { Role.Host };

        public string? EnvironmentChecksReason { get; set; }

        public bool AllowStderr { get; set; } = true;

        public List<string> AllowedExporters { get; } = new();

        public List<string> AllowedIpc { get; } = new();

        public List<SuppressionDefinition> Suppressions { get; } = new();

        public List<ConfigDiagnostic> Diagnostics { get; } = new();

        public void Error(string message, int start, int length) => Diagnostics.Add(new ConfigDiagnostic(message, start, Math.Max(1, length)));

        public void Error(string message, JsonValue value) => Error(message, value.Start, value.Length);

        /// <summary>Reports properties of <paramref name="obj"/> that are not in <paramref name="allowed"/>; "//" keys are comments.</summary>
        public void CheckKeys(JsonValue obj, string[] allowed, string where)
        {
            foreach (var property in obj.Properties)
            {
                if (!property.Name.StartsWith("//", StringComparison.Ordinal) && Array.IndexOf(allowed, property.Name) < 0)
                {
                    UnknownProperty(property, allowed, where);
                }
            }
        }

        public void UnknownProperty(JsonProperty property, string[] allowed, string? where)
        {
            string message = where == null ? $"Unknown property '{property.Name}'" : $"Unknown property '{property.Name}' in {where}";
            string? match = allowed.FirstOrDefault(a => string.Equals(a, property.Name, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                message += $"; did you mean '{match}'?";
            }

            Error(message, property.NameStart, property.NameEnd - property.NameStart);
        }

        public bool ExpectKind(JsonValue value, JsonValueKind kind, string message)
        {
            if (value.Kind == kind)
            {
                return true;
            }

            Error(message, value);
            return false;
        }

        public string? ReadString(JsonValue obj, string name, bool required)
        {
            var property = obj.GetProperty(name);
            if (property == null)
            {
                if (required)
                {
                    Error($"Missing required property '{name}'", obj.Start, 1);
                }

                return null;
            }

            if (!property.Value.IsString)
            {
                Error($"'{name}' must be a string", property.Value);
                return null;
            }

            return property.Value.Text;
        }

        /// <summary>Accepts a string or an array of strings.</summary>
        public List<JsonValue> ReadStringValues(JsonValue? value, string what)
        {
            var result = new List<JsonValue>();
            if (value == null)
            {
                return result;
            }

            if (value.IsString)
            {
                result.Add(value);
                return result;
            }

            if (value.Kind != JsonValueKind.Array)
            {
                Error($"{what} must be a string or an array of strings", value);
                return result;
            }

            foreach (var item in value.Items)
            {
                if (item.IsString)
                {
                    result.Add(item);
                }
                else
                {
                    Error($"{what} must contain only strings", item);
                }
            }

            return result;
        }

        public List<string> ReadStrings(JsonValue? value, string what) => ReadStringValues(value, what).Select(v => v.Text!).ToList();

        public List<Glob> ReadGlobs(JsonValue? value, string what)
        {
            var globs = new List<Glob>();
            foreach (var item in ReadStringValues(value, what))
            {
                try
                {
                    globs.Add(Glob.Create(item.Text!));
                }
                catch (ArgumentException ex)
                {
                    Error($"Invalid glob '{item.Text}': {ex.Message}", item);
                }
            }

            return globs;
        }

        public TwelveFactorConfig Build()
        {
            string normalized = Glob.NormalizePath(_filePath);
            int slash = normalized.LastIndexOf('/');
            string root = slash >= 0 ? normalized.Substring(0, slash + 1) : string.Empty;
            return new TwelveFactorConfig(
                _filePath,
                root,
                Profile,
                Apps,
                Roles,
                BackingServices,
                EnvironmentChecksAllowedIn,
                EnvironmentChecksReason,
                AllowStderr,
                AllowedExporters,
                AllowedIpc,
                Suppressions,
                Diagnostics);
        }
    }
}
