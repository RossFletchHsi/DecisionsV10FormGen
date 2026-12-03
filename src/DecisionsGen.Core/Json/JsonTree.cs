using System.Collections;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DecisionsGen.Core.Json;

/// <summary>
/// A JSON object that keeps key order and reference identity. Decisions documents are Newtonsoft
/// graphs where one object can appear in several places ($id/$ref), so the generator works on plain
/// mutable objects instead of System.Text.Json nodes, which allow only one parent.
/// </summary>
public sealed class JObj : IEnumerable<KeyValuePair<string, object?>>
{
    private readonly List<string> _keys = new();
    private readonly Dictionary<string, object?> _map = new(StringComparer.Ordinal);

    /// <summary>Missing keys read as null. Setting a new key appends it; setting an existing key keeps its position.</summary>
    public object? this[string key]
    {
        get => _map.TryGetValue(key, out var v) ? v : null;
        set { if (!_map.ContainsKey(key)) _keys.Add(key); _map[key] = value; }
    }

    public void Add(string key, object? value) => this[key] = value;
    public bool ContainsKey(string key) => _map.ContainsKey(key);
    public bool Remove(string key) { if (!_map.Remove(key)) return false; _keys.Remove(key); return true; }
    public int Count => _keys.Count;
    public IReadOnlyList<string> Keys => _keys;

    public JObj Obj(string key) => this[key] as JObj ?? throw new InvalidDataException($"Expected '{key}' to be a JSON object.");
    public List<object?> Arr(string key) => this[key] as List<object?> ?? throw new InvalidDataException($"Expected '{key}' to be a JSON array.");
    public IEnumerable<JObj> Objects(string key) => (this[key] as List<object?>)?.OfType<JObj>() ?? Enumerable.Empty<JObj>();
    public string? Str(string key) => JsonTree.AsText(this[key]);

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
    {
        foreach (var k in _keys) yield return new(k, _map[k]);
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A JSON number kept as its source text, so values round-trip exactly.</summary>
public sealed record JsonNumber(string Text)
{
    public override string ToString() => Text;
}

/// <summary>Parses JSON into JObj / List&lt;object?&gt; / string / JsonNumber / bool / null, and writes it back.</summary>
public static class JsonTree
{
    private static readonly JsonDocumentOptions ReadOptions = new() { MaxDepth = 1024, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static object? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, ReadOptions);
        return Convert(doc.RootElement);
    }

    public static JObj ParseObject(string json) => Parse(json) as JObj ?? throw new InvalidDataException("Expected a JSON object.");

    private static object? Convert(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => ConvertObject(e),
        JsonValueKind.Array => e.EnumerateArray().Select(Convert).ToList(),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => new JsonNumber(e.GetRawText()),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    private static JObj ConvertObject(JsonElement e)
    {
        var o = new JObj();
        foreach (var p in e.EnumerateObject()) o[p.Name] = Convert(p.Value);
        return o;
    }

    public static string Write(object? value, bool indented = false)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = indented, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, SkipValidation = true }))
            WriteValue(w, value);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteValue(Utf8JsonWriter w, object? v)
    {
        switch (v)
        {
            case null: w.WriteNullValue(); break;
            case JObj o:
                w.WriteStartObject();
                foreach (var (k, x) in o) { w.WritePropertyName(k); WriteValue(w, x); }
                w.WriteEndObject();
                break;
            case string s: w.WriteStringValue(s); break;
            case bool b: w.WriteBooleanValue(b); break;
            case JsonNumber n: w.WriteRawValue(n.Text, skipInputValidation: true); break;
            case int i: w.WriteNumberValue(i); break;
            case long l: w.WriteNumberValue(l); break;
            case double d: w.WriteNumberValue(d); break;
            case decimal m: w.WriteNumberValue(m); break;
            case IEnumerable list:
                w.WriteStartArray();
                foreach (var x in list) WriteValue(w, x);
                w.WriteEndArray();
                break;
            default: throw new InvalidOperationException($"Cannot write {v.GetType().Name} as JSON.");
        }
    }

    /// <summary>The value as text the way Decisions stores scalars (numbers as their source text, bools as True/False).</summary>
    public static string? AsText(object? v) => v switch
    {
        null => null,
        string s => s,
        JsonNumber n => n.Text,
        bool b => b ? "True" : "False",
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };
}
