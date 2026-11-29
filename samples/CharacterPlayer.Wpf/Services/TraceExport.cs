using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CharacterPlayer.Wpf.Models;

namespace CharacterPlayer.Wpf.Services;

/// <summary>Machine-readable trace export: JSON Lines, one object per log row — time, agent id, character, category, event type, text and
/// the typed event's own fields (the runtime's record properties, serialized as they are).</summary>
public static class TraceExport
{
    static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() }, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Line(EventRow row)
    {
        var o = new JsonObject
        {
            ["timeMs"] = row.TimeMs, ["agentId"] = row.AgentId, ["character"] = row.Character, ["category"] = row.Category.ToString(),
            ["type"] = row.Event?.GetType().Name ?? "PlayerMessage", ["text"] = row.Text,
        };
        if (row.Event != null) o["event"] = JsonSerializer.SerializeToNode(row.Event, row.Event.GetType(), Json);
        return o.ToJsonString(Json);
    }
    public static void Write(string path, IEnumerable<EventRow> rows) => File.WriteAllLines(path, rows.Select(Line));
}
