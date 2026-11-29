using System.Runtime.InteropServices;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance;

/// <summary>The canonical description of a parsed character (fixture kind <c>parse</c>, Conformance.md §5.1): every field a
/// runtime needs, with fixed names; preserved unknown data appears only as kind, length and hash (it is preserved, not understood).</summary>
public static class CharacterModel
{
    public static SortedDictionary<string, object?> Describe(ICharacterSource source)
    {
        var c = source.Character;
        var tts = CharacterMetadataCodec.Tts(c, out string? ttsProblem);
        var balloon = CharacterMetadataCodec.Balloon(c, out string? balloonProblem);
        return Obj(
            ("format", source is Acs15CharacterSource ? "acs15" : "acs2"),
            ("version", List((long)c.Major, (long)c.Minor)),
            ("guid", c.Id.ToString("D")),
            ("width", c.Width), ("height", c.Height), ("transparentIndex", c.TransparentIndex),
            ("style", (long)c.Style), ("headerWord", (long)c.UnknownHeader),
            ("names", c.Names.Select(n => (object?)Obj(("language", n.Language), ("name", n.Name), ("description", n.Description), ("extra", n.ExtraDescription))).ToList()),
            // Palette words as stored: four bytes per entry in file order (blue, green, red, reserved).
            ("palette", Obj(("count", c.Palette.Length), ("sha256", Sha256(MemoryMarshal.AsBytes(LittleEndian(c.Palette).AsSpan()))))),
            ("states", c.States.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => (object?)Obj(("name", s.Key), ("animations", ListOf(s.Value)))).ToList()),
            ("animations", c.Animations.Select(a => (object?)Obj(
                ("name", a.Name), ("storedName", a.StoredName), ("returnType", a.ReturnType), ("returnName", a.ReturnName),
                ("trailingBytes", a.UninterpretedTrailingBytes),
                ("frames", a.Frames.Select(Frame).ToList()))).ToList()),
            ("imageCount", c.Images.Length), ("soundCount", c.Sounds.Length),
            ("tts", tts == null ? null : Obj(("engine", tts.Engine.ToString("D")), ("mode", tts.Mode.ToString("D")), ("speed", tts.Speed), ("pitch", tts.Pitch),
                ("voice", tts.Voice is not { } v ? null : Obj(("language", v.Language), ("languageText", v.LanguageText), ("gender", v.Gender), ("age", v.Age), ("style", v.Style))))),
            ("ttsMalformed", ttsProblem != null),
            ("balloon", balloon == null ? null : Obj(("lines", balloon.Lines), ("charsPerLine", balloon.CharsPerLine), ("foreColor", (long)balloon.ForeColor),
                ("backColor", (long)balloon.BackColor), ("borderColor", (long)balloon.BorderColor), ("fontName", balloon.FontName), ("fontHeight", balloon.FontHeight),
                ("fontWeight", balloon.FontWeight), ("unknownWord1", balloon.UnknownWord1), ("unknownWord2", balloon.UnknownWord2))),
            ("balloonMalformed", balloonProblem != null),
            ("retained", c.RetainedBlocks.Select(b => (object?)Obj(("kind", b.Kind), ("length", b.Bytes.Length), ("sha256", Sha256(b.Bytes)))).ToList()),
            ("unavailable", ListOf(source.UnavailableAnimations.Keys.Order(StringComparer.Ordinal))));
    }

    static uint[] LittleEndian(uint[] words)
    {
        if (BitConverter.IsLittleEndian) return words;
        return words.Select(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness).ToArray();
    }

    /// <summary>One frame as a compact list: [duration in milliseconds, sound, exit, layers, branches, mouths].</summary>
    static object? Frame(Frame f)
    {
        var mouths = MouthOverlayRecords.Read(f.MouthOverlayBytes);
        return Obj(
            ("ms", f.DurationTicks * 10), ("sound", f.Sound), ("exit", f.ExitFrame),
            ("layers", f.Layers.Select(l => (object?)List((long)l.Image, (long)l.X, (long)l.Y)).ToList()),
            ("branches", f.Branches.Select(b => (object?)List((long)(b & 0xffff), (long)(b >> 16))).ToList()),
            ("mouths", mouths.Select(m => (object?)List((long)m.Type, (long)m.ReplaceFlag, (long)m.ImageIndex, (long)m.X, (long)m.Y, (long)m.UnknownX, (long)m.UnknownY)).ToList()));
    }
}
