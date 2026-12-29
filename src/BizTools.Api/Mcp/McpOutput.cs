using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using BizTools.Core.Contracts.Mcp;

namespace BizTools.Api.Mcp;

/// <summary>
/// Priprema izlaza MCP alata (docs/SKILL.md §4.6):
/// - Automatski izbacuje sva svojstva označena sa [NotForChat] putem JsonTypeInfoResolver modifikatora;
/// - Ograničenje na 500 redova po listi i 90 000 znakova po odgovoru;
/// - Uklanja *Url polja unutar listi;
/// - Čitljiva slova č, ć, š, ž, đ (UnsafeRelaxedJsonEscaping) i enumi kao tekst.
/// </summary>
public static class McpOutput
{
    public const int MaxRowsPerList = 500;
    public const int MaxCharacters = 90_000;

    public static readonly JsonSerializerOptions Json = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(StripNotForChatProperties);

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            TypeInfoResolver = resolver,
            WriteIndented = false
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static void StripNotForChatProperties(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
            return;

        for (var i = typeInfo.Properties.Count - 1; i >= 0; i--)
        {
            var prop = typeInfo.Properties[i];
            if (prop.AttributeProvider?.IsDefined(typeof(NotForChatAttribute), inherit: true) == true)
            {
                typeInfo.Properties.RemoveAt(i);
            }
        }
    }

    public static (string Payload, int RowCount) FormatResult<T>(T value)
    {
        if (value is null)
            return (JsonSerializer.Serialize(new { ok = true }, Json), 0);

        var node = JsonSerializer.SerializeToNode(value, Json);
        if (node is null)
            return (JsonSerializer.Serialize(new { ok = true }, Json), 0);

        var rowCount = 1;
        var truncated = false;

        if (node is JsonArray rootArr)
        {
            StripUrlPropertiesFromArray(rootArr);
            var total = rootArr.Count;
            if (rootArr.Count > MaxRowsPerList)
            {
                while (rootArr.Count > MaxRowsPerList)
                    rootArr.RemoveAt(rootArr.Count - 1);
                truncated = true;
            }
            rowCount = rootArr.Count;
            node = WrapArray(rootArr, total, truncated);
        }
        else if (node is JsonObject rootObj)
        {
            rowCount = EnforceNestedArrays(rootObj, ref truncated);
        }

        var json = node.ToJsonString(Json);
        while (json.Length > MaxCharacters)
        {
            var longest = FindLongestArray(node);
            if (longest is null || longest.Count <= 1)
            {
                return (JsonSerializer.Serialize(new
                {
                    greska = "Odgovor premašuje ograničenje od 90 000 znakova — suzi filter (period, firmu ili pretragu)."
                }, Json), rowCount);
            }

            var target = Math.Max(1, longest.Count / 2);
            while (longest.Count > target)
                longest.RemoveAt(longest.Count - 1);

            if (node is JsonObject obj)
                obj["napomena"] = "Odgovor je skraćen radi ograničenja veličine — suzi filter.";

            rowCount = longest.Count;
            json = node.ToJsonString(Json);
        }

        return (json, rowCount);
    }

    private static JsonObject WrapArray(JsonArray items, int totalRows, bool truncated)
    {
        var envelope = new JsonObject
        {
            ["stavke"] = items,
            ["ukupno"] = totalRows
        };
        if (truncated)
            envelope["napomena"] = $"Prikazano je prvih {MaxRowsPerList} redova — suzi filter.";
        return envelope;
    }

    private static int EnforceNestedArrays(JsonObject obj, ref bool truncated)
    {
        var maxRows = 1;
        foreach (var kvp in obj.ToList())
        {
            if (kvp.Value is JsonArray arr)
            {
                StripUrlPropertiesFromArray(arr);
                maxRows = Math.Max(maxRows, arr.Count);
                if (arr.Count > MaxRowsPerList)
                {
                    while (arr.Count > MaxRowsPerList)
                        arr.RemoveAt(arr.Count - 1);
                    truncated = true;
                    obj["napomena"] = $"Lista '{kvp.Key}' je skraćena na {MaxRowsPerList} redova — suzi filter.";
                }
            }
            else if (kvp.Value is JsonObject child)
            {
                maxRows = Math.Max(maxRows, EnforceNestedArrays(child, ref truncated));
            }
        }
        return maxRows;
    }

    private static void StripUrlPropertiesFromArray(JsonArray arr)
    {
        foreach (var item in arr)
        {
            if (item is not JsonObject obj) continue;
            foreach (var key in obj.Select(k => k.Key)
                .Where(k => k.EndsWith("Url", StringComparison.OrdinalIgnoreCase))
                .ToList())
            {
                obj.Remove(key);
            }
        }
    }

    private static JsonArray? FindLongestArray(JsonNode? node)
    {
        JsonArray? best = null;
        void Walk(JsonNode? n)
        {
            if (n is JsonArray a)
            {
                if (best is null || a.Count > best.Count) best = a;
                foreach (var child in a) Walk(child);
            }
            else if (n is JsonObject o)
            {
                foreach (var kvp in o) Walk(kvp.Value);
            }
        }
        Walk(node);
        return best;
    }
}
