using System.Xml;
using System.Xml.Linq;
using TwelveFactor.Analyzers.Json;
using TwelveFactor.Analyzers.Rules;

namespace TwelveFactor.Analyzers.Files;

/// <summary>
/// TF1101, file half: finds log file sinks declared in configuration rather than code. Covers the
/// Serilog and NLog sections of appsettings*.json, nlog.config, log4net config and the
/// system.diagnostics trace listeners in web.config and app.config.
/// </summary>
public static class LoggingConfigScanner
{
    private static readonly string[] SerilogFileSinks = { "File", "RollingFile" };
    private static readonly string[] NLogFileTargets = { "File", "EventLog" };
    private static readonly string[] Log4NetAppenders = { "FileAppender", "EventLogAppender" };
    private static readonly string[] FileTraceListeners = { "TextWriterTraceListener", "XmlWriterTraceListener", "DelimitedListTraceListener", "EventLogTraceListener" };

    public static IReadOnlyList<FileFinding> Scan(string path, string text)
    {
        var findings = new List<FileFinding>();
        if (!FileClassifier.IsLoggingConfig(path))
        {
            return findings;
        }

        if (FileClassifier.IsJson(path))
        {
            ScanJson(text, findings);
        }
        else
        {
            ScanXml(text, findings);
        }

        return findings;
    }

    private static void ScanJson(string text, List<FileFinding> findings)
    {
        JsonValue root;
        try
        {
            root = JsonParser.Parse(text);
        }
        catch (JsonParseException)
        {
            return;
        }

        var serilog = root.GetProperty("Serilog", StringComparison.OrdinalIgnoreCase)?.Value;
        if (serilog != null)
        {
            FindNamed(serilog, "Name", SerilogFileSinks, name => $"The Serilog '{name}' sink writes log files", findings);
        }

        var nlog = root.GetProperty("NLog", StringComparison.OrdinalIgnoreCase)?.Value;
        if (nlog != null)
        {
            FindNamed(nlog, "type", NLogFileTargets, name => $"The NLog '{name}' target writes logs outside stdout", findings);
        }
    }

    /// <summary>Finds objects anywhere under <paramref name="node"/> whose <paramref name="key"/> property names a file sink.</summary>
    private static void FindNamed(JsonValue node, string key, string[] names, Func<string, string> describe, List<FileFinding> findings)
    {
        if (node.Kind == JsonValueKind.Object)
        {
            var name = node.GetProperty(key, StringComparison.OrdinalIgnoreCase)?.Value;
            if (name is { IsString: true } && names.Any(n => string.Equals(n, name.Text, StringComparison.OrdinalIgnoreCase)))
            {
                findings.Add(new FileFinding("TF1101", RuleLevel.Violation, name.Start, name.Length, describe(name.Text!)));
            }

            foreach (var property in node.Properties)
            {
                FindNamed(property.Value, key, names, describe, findings);
            }
        }
        else if (node.Kind == JsonValueKind.Array)
        {
            foreach (var item in node.Items)
            {
                FindNamed(item, key, names, describe, findings);
            }
        }
    }

    private static void ScanXml(string text, List<FileFinding> findings)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var stringReader = new StringReader(text);
            using var reader = XmlReader.Create(stringReader, settings);
            document = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return;
        }

        var lines = new LineMap(text);
        foreach (var element in document.Descendants())
        {
            string elementName = element.Name.LocalName;
            string? type = TypeAttribute(element);
            if (type == null)
            {
                continue;
            }

            string? description = null;
            if (string.Equals(elementName, "target", StringComparison.OrdinalIgnoreCase)
                && NLogFileTargets.Any(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase)))
            {
                description = $"The NLog '{type}' target writes logs outside stdout";
            }
            else if (string.Equals(elementName, "appender", StringComparison.OrdinalIgnoreCase)
                && Log4NetAppenders.Any(a => ShortTypeName(type).EndsWith(a, StringComparison.OrdinalIgnoreCase)))
            {
                description = $"The log4net '{ShortTypeName(type)}' appender writes logs outside stdout";
            }
            else if (string.Equals(elementName, "add", StringComparison.OrdinalIgnoreCase)
                && element.Parent?.Name.LocalName == "listeners"
                && FileTraceListeners.Any(l => string.Equals(ShortTypeName(type), l, StringComparison.OrdinalIgnoreCase)))
            {
                description = $"The '{ShortTypeName(type)}' trace listener writes logs outside stdout";
            }

            if (description != null)
            {
                var info = (IXmlLineInfo)element;
                // LinePosition points at the element name; step back one to include '<'.
                int start = info.HasLineInfo() ? lines.GetOffset(info.LineNumber - 1, info.LinePosition - 2) : 0;
                findings.Add(new FileFinding("TF1101", RuleLevel.Violation, start, elementName.Length + 1, description));
            }
        }
    }

    private static string? TypeAttribute(XElement element)
    {
        foreach (var attribute in element.Attributes())
        {
            if (string.Equals(attribute.Name.LocalName, "type", StringComparison.OrdinalIgnoreCase))
            {
                return attribute.Value.Trim();
            }
        }

        return null;
    }

    /// <summary>"log4net.Appender.RollingFileAppender, log4net" becomes "RollingFileAppender".</summary>
    private static string ShortTypeName(string type)
    {
        string name = type;
        int comma = name.IndexOf(',');
        if (comma >= 0)
        {
            name = name.Substring(0, comma);
        }

        int dot = name.LastIndexOf('.');
        return (dot >= 0 ? name.Substring(dot + 1) : name).Trim();
    }
}
