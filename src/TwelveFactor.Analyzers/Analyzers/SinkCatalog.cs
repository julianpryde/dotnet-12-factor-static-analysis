using TwelveFactor.Analyzers.Json;

namespace TwelveFactor.Analyzers.Analyzers;

/// <summary>One entry of Resources/sinks.json.</summary>
internal sealed class Sink
{
    public Sink(string type, string member, IReadOnlyList<string> parameters, string service)
    {
        Type = type;
        Member = member;
        Parameters = parameters;
        Service = service;
    }

    /// <summary>Metadata name of the declaring type.</summary>
    public string Type { get; }

    /// <summary>Method or property name; ".ctor" for constructors.</summary>
    public string Member { get; }

    /// <summary>Parameters that receive a locator. Empty for a property sink.</summary>
    public IReadOnlyList<string> Parameters { get; }

    public string Service { get; }

    public bool IsProperty => Parameters.Count == 0;
}

/// <summary>Loads the data-driven list of backing-service sinks embedded in the assembly.</summary>
internal static class SinkCatalog
{
    private const string ResourceName = "TwelveFactor.Analyzers.sinks.json";

    private static readonly Lazy<IReadOnlyList<Sink>> Loaded = new(Load);

    public static IReadOnlyList<Sink> All => Loaded.Value;

    private static IReadOnlyList<Sink> Load()
    {
        using var stream = typeof(SinkCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        using var reader = new StreamReader(stream);
        var root = JsonParser.Parse(reader.ReadToEnd());
        var sinks = new List<Sink>();
        var items = root.GetProperty("sinks")?.Value.Items ?? Array.Empty<JsonValue>();
        foreach (var item in items)
        {
            string? type = item.GetProperty("type")?.Value.Text;
            string? member = item.GetProperty("member")?.Value.Text;
            string service = item.GetProperty("service")?.Value.Text ?? "backing service";
            var parameters = item.GetProperty("parameters")?.Value.Items.Select(p => p.Text!).ToArray() ?? Array.Empty<string>();
            if (type != null && member != null)
            {
                sinks.Add(new Sink(type, member, parameters, service));
            }
        }

        return sinks;
    }
}
