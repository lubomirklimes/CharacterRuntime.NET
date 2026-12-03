using System.Globalization;
using System.Text.Unicode;
using CharacterRuntime.Acs;

namespace CharacterRuntime.Pack;

/// <summary>The content checks of CharacterPack.md §8 (step 4 of every entry read, §10.2) and the MP3 frame walk of §8.1.</summary>
internal static class ContentChecks
{
    static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Null when <paramref name="bytes"/> pass the content check of <paramref name="mediaType"/>, otherwise the reason.
    /// <paramref name="mediaType"/> must be one of the media types of §8.</summary>
    public static string? Check(string mediaType, ReadOnlySpan<byte> bytes) => mediaType switch
    {
        "image/png" => bytes.StartsWith(PngSignature) ? null : "The data does not start with the PNG signature.",
        "image/jpeg" => bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? null : "The data does not start with the JPEG SOI marker FF D8 FF.",
        "audio/wav" => Wave(bytes),
        "audio/mpeg" => Mp3.Check(bytes),
        "text/plain" or "text/markdown" => Utf8.IsValid(bytes) ? null : "The text is not valid UTF-8.",
        "application/json" => Rfc8259.IsValid(bytes) ? null : "The data is not valid UTF-8 JSON (RFC 8259).",
        _ => throw new ArgumentOutOfRangeException(nameof(mediaType), mediaType, "Not a media type of CharacterPack.md §8."),
    };

    /// <summary>The runtime's portable WAVE decoder must read the data (<see cref="WaveAudio.Read"/>, its codecs and policies). The
    /// decoder is foreign code facing untrusted bytes: any failure it reports is a mismatch.</summary>
    static string? Wave(ReadOnlySpan<byte> bytes)
    {
        try { WaveAudio.Read(bytes); return null; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return "The portable WAVE decoder cannot read the data: " + ex.Message; }
    }

    /// <summary>MPEG-1 and MPEG-2 Layer III recordings (§8, §8.1).</summary>
    public static class Mp3
    {
        /// <summary>The frame walk of §8.1: the number of frames, their samples per frame and sample rate, and the duration estimate
        /// ⌊frames × samplesPerFrame × 1000 ÷ sampleRate⌋.</summary>
        public readonly record struct Walk(int Frames, int SamplesPerFrame, int SampleRate)
        {
            public long EstimateMs => (long)Frames * SamplesPerFrame * 1000 / SampleRate;
        }

        /// <summary>Length of an ID3v2 tag at the start (10-byte header, synchsafe size, optional 10-byte footer of version 4), 0 when
        /// there is none, −1 when the tag header is malformed.</summary>
        public static int Id3v2Length(ReadOnlySpan<byte> bytes)
        {
            if (!bytes.StartsWith("ID3"u8)) return 0;
            if (bytes.Length < 10 || bytes[3] is < 2 or > 4 || bytes[4] == 0xFF || (bytes[6] | bytes[7] | bytes[8] | bytes[9]) >= 0x80) return -1;
            long size = bytes[6] << 21 | bytes[7] << 14 | bytes[8] << 7 | bytes[9];
            long length = 10 + size + (bytes[3] == 4 && (bytes[5] & 0x10) != 0 ? 10 : 0);
            return length <= bytes.Length ? (int)length : -1;
        }

        /// <summary>A Layer III frame header of MPEG-1 or MPEG-2 (MPEG-2.5 is not part of the profile) whose emphasis is not the reserved
        /// value 2 (DECISIONS §L.4).</summary>
        public static MpegAudioFrames.Header? Header(ReadOnlySpan<byte> bytes)
            => MpegAudioFrames.TryHeader(bytes) is { Version: 1 or 2 } h && (bytes[3] & 3) != 2 ? h : null;

        /// <summary>The content check of §8: a valid frame header at offset 0 or after one ID3v2 tag at offset 0, and the next frame header
        /// (same MPEG version and sample rate) where the first frame's length says.</summary>
        public static string? Check(ReadOnlySpan<byte> bytes)
        {
            int start = Id3v2Length(bytes);
            if (start < 0) return "The ID3v2 tag at offset 0 is malformed.";
            if (Header(bytes[start..]) is not { } first) return start == 0 ? "No MPEG-1/2 Layer III frame header at offset 0." : "No MPEG-1/2 Layer III frame header after the ID3v2 tag.";
            long next = (long)start + first.Length;
            if (next > bytes.Length || Header(bytes[(int)next..]) is not { } second || second.Version != first.Version || second.SampleRate != first.SampleRate)
                return "No matching frame header where the first frame's length says the next frame starts.";
            return null;
        }

        /// <summary>The frame walk of §8.1 from the first frame to the end of the data (an ID3v1 tag of 128 bytes at the end is skipped):
        /// every frame has a valid header of the first frame's version and sample rate and lies inside the data, and the walk ends exactly at
        /// the end (or at the ID3v1 tag). Returns null with <paramref name="problem"/> otherwise.</summary>
        public static Walk? WalkFrames(ReadOnlySpan<byte> bytes, out string? problem)
        {
            problem = Check(bytes);
            if (problem != null) return null;
            int p = Id3v2Length(bytes);
            int end = bytes.Length;
            int tag = end - 128 >= p && bytes[(end - 128)..].StartsWith("TAG"u8) ? end - 128 : -1;
            var first = Header(bytes[p..])!.Value;
            int frames = 0;
            while (p != end && p != tag)
            {
                if (Header(bytes[p..]) is not { } h || h.Version != first.Version || h.SampleRate != first.SampleRate)
                { problem = string.Create(CultureInfo.InvariantCulture, $"The frame walk finds no matching frame header at offset {p}."); return null; }
                if ((long)p + h.Length > end) { problem = string.Create(CultureInfo.InvariantCulture, $"The frame at offset {p} extends past the end of the data."); return null; }
                p += h.Length;
                frames++;
            }
            return new Walk(frames, first.SamplesPerFrame, first.SampleRate);
        }

        /// <summary>True when the estimate differs from the declared duration by more than max(500, durationMs ÷ 20) ms (§8.1).</summary>
        public static bool IsDurationMismatch(long estimateMs, int durationMs) => Math.Abs(estimateMs - durationMs) > Math.Max(500, durationMs / 20);
    }
}
