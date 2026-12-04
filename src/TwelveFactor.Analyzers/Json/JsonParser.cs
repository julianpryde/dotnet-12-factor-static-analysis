using System.Globalization;
using System.Text;

namespace TwelveFactor.Analyzers.Json;

public enum JsonValueKind
{
    Object,
    Array,
    String,
    Number,
    True,
    False,
    Null,
}

/// <summary>A property of a JSON object, with the character span of its name.</summary>
public sealed class JsonProperty
{
    internal JsonProperty(string name, int nameStart, int nameEnd, JsonValue value)
    {
        Name = name;
        NameStart = nameStart;
        NameEnd = nameEnd;
        Value = value;
    }

    public string Name { get; }

    /// <summary>Offset of the opening quote of the name.</summary>
    public int NameStart { get; }

    /// <summary>Offset just past the closing quote of the name.</summary>
    public int NameEnd { get; }

    public JsonValue Value { get; }
}

/// <summary>
/// A parsed JSON value that remembers where it came from, so findings can point at a line and column.
/// </summary>
public sealed class JsonValue
{
    private static readonly IReadOnlyList<JsonProperty> NoProperties = Array.Empty<JsonProperty>();
    private static readonly IReadOnlyList<JsonValue> NoItems = Array.Empty<JsonValue>();

    internal JsonValue(JsonValueKind kind, int start, int end, string? text, IReadOnlyList<JsonProperty>? properties, IReadOnlyList<JsonValue>? items)
    {
        Kind = kind;
        Start = start;
        End = end;
        Text = text;
        Properties = properties ?? NoProperties;
        Items = items ?? NoItems;
    }

    public JsonValueKind Kind { get; }

    /// <summary>Offset of the first character of the value.</summary>
    public int Start { get; }

    /// <summary>Offset just past the last character of the value.</summary>
    public int End { get; }

    public int Length => End - Start;

    /// <summary>The unescaped content of a string, or the raw token of a number or literal.</summary>
    public string? Text { get; }

    public IReadOnlyList<JsonProperty> Properties { get; }

    public IReadOnlyList<JsonValue> Items { get; }

    public bool IsString => Kind == JsonValueKind.String;

    public JsonProperty? GetProperty(string name, StringComparison comparison = StringComparison.Ordinal)
    {
        foreach (var property in Properties)
        {
            if (string.Equals(property.Name, name, comparison))
            {
                return property;
            }
        }

        return null;
    }
}

public sealed class JsonParseException : Exception
{
    public JsonParseException(string message, int offset)
        : base(message)
    {
        Offset = offset;
    }

    public int Offset { get; }
}

/// <summary>
/// A small JSON reader that also accepts the JSONC extensions .NET configuration files use:
/// <c>//</c> and <c>/* */</c> comments and trailing commas. It has no dependencies, so it is safe
/// to load inside any compiler host.
/// </summary>
public static class JsonParser
{
    public static JsonValue Parse(string text)
    {
        var reader = new Reader(text);
        reader.SkipTrivia();
        var value = reader.ReadValue(0);
        reader.SkipTrivia();
        if (!reader.AtEnd)
        {
            throw reader.Error("Unexpected content after the JSON value");
        }

        return value;
    }

    private sealed class Reader
    {
        private const int MaxDepth = 128;
        private readonly string _text;
        private int _pos;

        public Reader(string text)
        {
            _text = text;
        }

        public bool AtEnd => _pos >= _text.Length;

        public JsonParseException Error(string message) => new(message, Math.Min(_pos, _text.Length));

        public void SkipTrivia()
        {
            while (_pos < _text.Length)
            {
                char c = _text[_pos];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '﻿')
                {
                    _pos++;
                    continue;
                }

                if (c == '/' && _pos + 1 < _text.Length)
                {
                    char next = _text[_pos + 1];
                    if (next == '/')
                    {
                        _pos += 2;
                        while (_pos < _text.Length && _text[_pos] != '\n')
                        {
                            _pos++;
                        }

                        continue;
                    }

                    if (next == '*')
                    {
                        int end = _text.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                        if (end < 0)
                        {
                            throw Error("Unterminated comment");
                        }

                        _pos = end + 2;
                        continue;
                    }
                }

                break;
            }
        }

        public JsonValue ReadValue(int depth)
        {
            if (depth > MaxDepth)
            {
                throw Error("JSON is nested too deeply");
            }

            if (AtEnd)
            {
                throw Error("Unexpected end of JSON");
            }

            char c = _text[_pos];
            switch (c)
            {
                case '{':
                    return ReadObject(depth);
                case '[':
                    return ReadArray(depth);
                case '"':
                    int start = _pos;
                    string s = ReadString();
                    return new JsonValue(JsonValueKind.String, start, _pos, s, null, null);
                case 't':
                    return ReadLiteral("true", JsonValueKind.True);
                case 'f':
                    return ReadLiteral("false", JsonValueKind.False);
                case 'n':
                    return ReadLiteral("null", JsonValueKind.Null);
                default:
                    if (c == '-' || (c >= '0' && c <= '9'))
                    {
                        return ReadNumber();
                    }

                    throw Error($"Unexpected character '{c}'");
            }
        }

        private JsonValue ReadObject(int depth)
        {
            int start = _pos;
            _pos++;
            var properties = new List<JsonProperty>();
            while (true)
            {
                SkipTrivia();
                if (AtEnd)
                {
                    throw Error("Unterminated object");
                }

                if (_text[_pos] == '}')
                {
                    _pos++;
                    break;
                }

                if (_text[_pos] != '"')
                {
                    throw Error("Expected a property name in double quotes");
                }

                int nameStart = _pos;
                string name = ReadString();
                int nameEnd = _pos;
                SkipTrivia();
                if (AtEnd || _text[_pos] != ':')
                {
                    throw Error("Expected ':' after a property name");
                }

                _pos++;
                SkipTrivia();
                var value = ReadValue(depth + 1);
                properties.Add(new JsonProperty(name, nameStart, nameEnd, value));
                SkipTrivia();
                if (AtEnd)
                {
                    throw Error("Unterminated object");
                }

                if (_text[_pos] == ',')
                {
                    _pos++;
                    continue;
                }

                if (_text[_pos] == '}')
                {
                    _pos++;
                    break;
                }

                throw Error("Expected ',' or '}'");
            }

            return new JsonValue(JsonValueKind.Object, start, _pos, null, properties, null);
        }

        private JsonValue ReadArray(int depth)
        {
            int start = _pos;
            _pos++;
            var items = new List<JsonValue>();
            while (true)
            {
                SkipTrivia();
                if (AtEnd)
                {
                    throw Error("Unterminated array");
                }

                if (_text[_pos] == ']')
                {
                    _pos++;
                    break;
                }

                items.Add(ReadValue(depth + 1));
                SkipTrivia();
                if (AtEnd)
                {
                    throw Error("Unterminated array");
                }

                if (_text[_pos] == ',')
                {
                    _pos++;
                    continue;
                }

                if (_text[_pos] == ']')
                {
                    _pos++;
                    break;
                }

                throw Error("Expected ',' or ']'");
            }

            return new JsonValue(JsonValueKind.Array, start, _pos, null, null, items);
        }

        private string ReadString()
        {
            _pos++;
            var sb = new StringBuilder();
            while (true)
            {
                if (AtEnd)
                {
                    throw Error("Unterminated string");
                }

                char c = _text[_pos++];
                if (c == '"')
                {
                    return sb.ToString();
                }

                if (c == '\n')
                {
                    throw Error("Line break inside a string");
                }

                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                if (AtEnd)
                {
                    throw Error("Unterminated string");
                }

                char escape = _text[_pos++];
                switch (escape)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (_pos + 4 > _text.Length
                            || !int.TryParse(_text.Substring(_pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
                        {
                            throw Error("Invalid \\u escape");
                        }

                        sb.Append((char)code);
                        _pos += 4;
                        break;
                    default:
                        throw Error($"Invalid escape '\\{escape}'");
                }
            }
        }

        private JsonValue ReadLiteral(string word, JsonValueKind kind)
        {
            if (_pos + word.Length > _text.Length || string.CompareOrdinal(_text, _pos, word, 0, word.Length) != 0)
            {
                throw Error("Unexpected token");
            }

            int start = _pos;
            _pos += word.Length;
            return new JsonValue(kind, start, _pos, word, null, null);
        }

        private JsonValue ReadNumber()
        {
            int start = _pos;
            _pos++;
            while (!AtEnd && (char.IsDigit(_text[_pos]) || _text[_pos] == '.' || _text[_pos] == 'e' || _text[_pos] == 'E' || _text[_pos] == '+' || _text[_pos] == '-'))
            {
                _pos++;
            }

            string raw = _text.Substring(start, _pos - start);
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                throw new JsonParseException($"Invalid number '{raw}'", start);
            }

            return new JsonValue(JsonValueKind.Number, start, _pos, raw, null, null);
        }
    }
}
