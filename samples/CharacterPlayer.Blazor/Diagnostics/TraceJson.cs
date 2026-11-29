using System.Text.Json.Serialization;

namespace CharacterPlayer.Blazor.Diagnostics;

/// <summary>Measurements of the trace page's benchmark (every animation at 60 Hz through BlazorAgentHost and the canvas).</summary>
public sealed record BenchResult(string Character, long Bytes, double FetchMs, double LoadMs, int AnimationsPlayed, int Ticks, long CanvasDraws, double WallMs,
    double TickMedianMs, double TickP95Ms, double TickMaxMs, double DrawMedianMs, double DrawP95Ms, double DrawMaxMs, long Conversions,
    double PresentedCachePeakMiB, double ImageCachePeakMiB, double FrameCachePeakMiB, double ManagedHeapPeakMiB, double ManagedHeapEndMiB,
    double WasmMemoryPeakMiB, double JsHeapMiB, string Runtime);

/// <summary>Source-generated (trim-safe) JSON for the trace page.</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SeededTraceResult))]
[JsonSerializable(typeof(BenchResult))]
public sealed partial class TraceJson : JsonSerializerContext;

/// <summary>The query string of the page's URL (name → first value).</summary>
public static class PageQuery
{
    public static Dictionary<string, string> Parse(string uri)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in new Uri(uri).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string key = Uri.UnescapeDataString(eq < 0 ? part : part[..eq]), value = eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..]);
            result.TryAdd(key, value);
        }
        return result;
    }
}
