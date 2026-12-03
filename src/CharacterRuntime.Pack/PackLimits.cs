using System.Globalization;
using CharacterRuntime.Acs;

namespace CharacterRuntime.Pack;

/// <summary>The limits of CharacterPack.md §13. Hosts may lower them; a value above the default (or below its minimum) is refused with
/// <see cref="ArgumentOutOfRangeException"/> by <see cref="Validate"/>, which every open calls.</summary>
public sealed record PackLimits
{
    public const long DefaultPackageBytes = 512L * 1024 * 1024;
    public const int DefaultEntries = 2048;
    public const long DefaultEntryBytes = 128L * 1024 * 1024;
    public const long DefaultTotalBytes = 1024L * 1024 * 1024;
    public const int DefaultManifestBytes = 1024 * 1024;
    public const int DefaultJsonDepth = 16;
    public const int DefaultCharacters = 256, DefaultScripts = 1024, DefaultResources = 2048;

    /// <summary>Package (archive) size in bytes (<c>size-limit</c>). A non-seekable stream is buffered up to this size.</summary>
    public long MaxPackageBytes { get; init; } = DefaultPackageBytes;
    /// <summary>Archive entries (<c>entry-limit</c>).</summary>
    public int MaxEntries { get; init; } = DefaultEntries;
    /// <summary>Uncompressed size of one entry (<c>size-limit</c>).</summary>
    public long MaxEntryBytes { get; init; } = DefaultEntryBytes;
    /// <summary>Sum of the uncompressed sizes (<c>size-limit</c>).</summary>
    public long MaxTotalBytes { get; init; } = DefaultTotalBytes;
    /// <summary>Declared size of <c>characterpack.json</c> (<c>manifest-syntax</c>).</summary>
    public int MaxManifestBytes { get; init; } = DefaultManifestBytes;
    /// <summary>JSON nesting depth of the manifest (<c>manifest-syntax</c>).</summary>
    public int MaxJsonDepth { get; init; } = DefaultJsonDepth;
    /// <summary>Character, script and resource entries of the manifest (<c>manifest-invalid</c>).</summary>
    public int MaxCharacters { get; init; } = DefaultCharacters;
    public int MaxScripts { get; init; } = DefaultScripts;
    public int MaxResources { get; init; } = DefaultResources;

    /// <summary>The defaults of §13.</summary>
    public static PackLimits Default { get; } = new();

    /// <summary>Refuses a limit above its default or below its minimum (misuse).</summary>
    public void Validate()
    {
        static void Check(long value, long min, long max, string name)
        { if (value < min || value > max) throw new ArgumentOutOfRangeException(name, value, string.Create(CultureInfo.InvariantCulture, $"{name} must be between {min} and {max} (hosts may only lower the CharacterPack limits).")); }
        Check(MaxPackageBytes, 22, DefaultPackageBytes, nameof(MaxPackageBytes));
        Check(MaxEntries, 1, DefaultEntries, nameof(MaxEntries));
        Check(MaxEntryBytes, 0, DefaultEntryBytes, nameof(MaxEntryBytes));
        Check(MaxTotalBytes, 0, DefaultTotalBytes, nameof(MaxTotalBytes));
        Check(MaxManifestBytes, 2, DefaultManifestBytes, nameof(MaxManifestBytes));
        Check(MaxJsonDepth, 1, DefaultJsonDepth, nameof(MaxJsonDepth));
        Check(MaxCharacters, 0, DefaultCharacters, nameof(MaxCharacters));
        Check(MaxScripts, 0, DefaultScripts, nameof(MaxScripts));
        Check(MaxResources, 0, DefaultResources, nameof(MaxResources));
    }
}

/// <summary>Options of <see cref="CharacterPack.Open(ReadOnlyMemory{byte}, PackOptions?)"/>.</summary>
public sealed record PackOptions
{
    /// <summary>The package limits (§13).</summary>
    public PackLimits Limits { get; init; } = PackLimits.Default;
    /// <summary>The decode policy passed to the ACS readers when a character is opened or validated (ACS.md §10).</summary>
    public DecodeLimits? CharacterLimits { get; init; }
    public static PackOptions Default { get; } = new();
}

/// <summary>A <c>major.minor</c> version (the <c>characterpack</c> member, <c>requires.characterScript</c>, a script's <c>Version</c>
/// header and a script checker's supported version), compared numerically.</summary>
public readonly record struct PackVersion(int Major, int Minor) : IComparable<PackVersion>
{
    /// <summary>The CharacterPack format version this reader implements.</summary>
    public static PackVersion Reader { get; } = new(1, 0);

    /// <summary>Parses <c>major "." minor</c>: each a decimal integer of one to three digits without leading zeros (<c>0</c> itself is
    /// allowed; DECISIONS §L.2), so <c>"1.00"</c> and <c>"01.0"</c> are refused.</summary>
    public static bool TryParse(string? text, out PackVersion version)
    {
        version = default;
        if (text == null) return false;
        int dot = text.IndexOf('.');
        if (dot < 1 || dot > 3 || text.Length - dot - 1 < 1 || text.Length - dot - 1 > 3) return false;
        int major = 0, minor = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (i == dot) continue;
            char c = text[i];
            if (c is < '0' or > '9') return false;
            bool first = i == 0 || i == dot + 1, last = i == dot - 1 || i == text.Length - 1;
            if (c == '0' && first && !last) return false;
            if (i < dot) major = major * 10 + (c - '0'); else minor = minor * 10 + (c - '0');
        }
        version = new(major, minor);
        return true;
    }
    public static PackVersion Parse(string text) => TryParse(text, out var v) ? v : throw new FormatException($"'{text}' is not a major.minor version.");
    public int CompareTo(PackVersion other) => Major != other.Major ? Major.CompareTo(other.Major) : Minor.CompareTo(other.Minor);
    public static bool operator <(PackVersion a, PackVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(PackVersion a, PackVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(PackVersion a, PackVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(PackVersion a, PackVersion b) => a.CompareTo(b) >= 0;
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}");
}
