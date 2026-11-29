using System.Globalization;
using System.Text.Json;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal sealed class DiagramSettings
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public string Get(string key) => _values.GetValueOrDefault(key);
    public bool Flag(string key, bool fallback) => bool.TryParse(Get(key), out bool value) ? value : fallback;
    public float Spacing(string key, float fallback, float min = 0, float max = 200) =>
        float.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)
            ? Math.Clamp(value, min, max) : fallback;

    public void Set(string key, string value)
    {
        string text = value.Trim();
        if (text.Length >= 2 && text[0] == text[^1] && text[0] is '\'' or '"') text = text[1..^1];
        _values[key] = text;
    }

    public void ApplyDirective(string text)
    {
        int colon = text.IndexOf(':');
        int end = text.LastIndexOf("}%%", StringComparison.Ordinal);
        if (colon < 0 || end <= colon || text[3..colon].Trim() is not ("init" or "initialize")) return;
        string json = text[(colon + 1)..end].Trim();
        try
        {
            using var document = JsonDocument.Parse(json, new() { MaxDepth = 12, AllowTrailingCommas = true });
            Read(document.RootElement, "");
        }
        catch (JsonException)
        {
            // Mermaid examples also use single-quoted strings and bare property names.
            string normalized = System.Text.RegularExpressions.Regex.Replace(json,
                "'(?:\\\\.|[^'\\\\])*'|\"(?:\\\\.|[^\"\\\\])*\"|[A-Za-z_][\\w-]*(?=\\s*:)",
                match => match.Value[0] == '\'' ? JsonSerializer.Serialize(match.Value[1..^1].Replace("\\'", "'"))
                    : match.Value[0] == '"' ? match.Value : JsonSerializer.Serialize(match.Value));
            try
            {
                using var document = JsonDocument.Parse(normalized, new() { MaxDepth = 12, AllowTrailingCommas = true });
                Read(document.RootElement, "");
            }
            catch (JsonException) { }
        }

        void Read(JsonElement value, string key)
        {
            if (value.ValueKind == JsonValueKind.Object)
                foreach (var child in value.EnumerateObject()) Read(child.Value, key.Length == 0 ? child.Name : key + "." + child.Name);
            else if (value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                _values[key] = value.ToString();
        }
    }
}
