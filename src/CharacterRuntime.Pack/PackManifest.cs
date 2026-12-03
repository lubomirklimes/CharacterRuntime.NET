namespace CharacterRuntime.Pack;

/// <summary>Localized text (CharacterPack.md §5.1): a string, or language tags mapped to strings (the object form contains the package's
/// first language).</summary>
public sealed class LocalizedText
{
    internal LocalizedText(string? text, IReadOnlyList<KeyValuePair<string, string>> translations, string fallbackLanguage)
    { Text = text; Translations = translations; this.fallbackLanguage = fallbackLanguage; }
    readonly string fallbackLanguage;
    /// <summary>The string form, or null for the object form.</summary>
    public string? Text { get; }
    /// <summary>The object form in document order (empty for the string form).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Translations { get; }
    /// <summary>The text for <paramref name="languages"/> (RFC 4647 lookup, §9); otherwise the package's first language.</summary>
    public string Resolve(IReadOnlyList<string>? languages = null)
    {
        if (Text != null) return Text;
        var keys = Translations.Select(t => t.Key).ToArray();
        foreach (string preferred in languages ?? [])
        {
            int k = LanguageTags.Lookup(preferred, keys);
            if (k >= 0) return Translations[k].Value;
        }
        int first = LanguageTags.Lookup(fallbackLanguage, keys);
        return Translations[first >= 0 ? first : 0].Value;
    }
    public override string ToString() => Resolve();
}

/// <summary>An author (§5.2; URLs are never fetched).</summary>
public sealed record PackAuthor
{
    internal PackAuthor(string name, string? url, string? email) { Name = name; Url = url; Email = email; }
    public string Name { get; }
    public string? Url { get; }
    public string? Email { get; }
}

/// <summary>A <c>HostObject</c> binding a script needs: its name and interface (§5.4).</summary>
public sealed record PackHostObject(string Name, string Interface);

/// <summary>Members shared by every declared entry: path, uncompressed size and SHA-256 (§5.3–§5.5, §11.1).</summary>
public abstract class PackEntry
{
    private protected PackEntry() { }
    public string Id { get; internal init; } = "";
    public string Path { get; internal init; } = "";
    public long Size { get; internal init; }
    public string Sha256 { get; internal init; } = "";
    /// <summary>The JSON pointer of this entry in the manifest (for example <c>/scripts/2</c>).</summary>
    public string Pointer { get; internal init; } = "";
}

/// <summary>A character entry (§5.3).</summary>
public sealed class PackCharacterEntry : PackEntry
{
    internal PackCharacterEntry() { }
    public LocalizedText? Name { get; internal init; }
    public LocalizedText? Description { get; internal init; }
    public IReadOnlyList<string> Languages { get; internal init; } = [];
    public string? Preview { get; internal init; }
    public string? Icon { get; internal init; }
    /// <summary>The ACS GUID in lowercase text form, when declared.</summary>
    public string? Guid { get; internal init; }
}

/// <summary>A script entry: one language variant of a script id (§5.4).</summary>
public sealed class PackScriptEntry : PackEntry
{
    internal PackScriptEntry() { }
    /// <summary>The BCP 47 tag as written, or null for the language-neutral variant.</summary>
    public string? Language { get; internal init; }
    /// <summary>The <c>Public Sub</c> names in their declared spelling (compared ignoring case).</summary>
    public IReadOnlyList<string> Entries { get; internal init; } = [];
    public LocalizedText? Title { get; internal init; }
    public IReadOnlyList<string> HostCharacters { get; internal init; } = [];
    public IReadOnlyList<PackHostObject> HostObjects { get; internal init; } = [];
}

/// <summary>A resource entry: one language variant of a resource id (§5.5).</summary>
public sealed class PackResourceEntry : PackEntry
{
    internal PackResourceEntry() { }
    public string? Language { get; internal init; }
    /// <summary>The media type (§8).</summary>
    public string Type { get; internal init; } = "";
    /// <summary>The declared logical duration of an <c>audio/mpeg</c> recording (§8.1); null for other types.</summary>
    public int? DurationMs { get; internal init; }
    public LocalizedText? Description { get; internal init; }
}

/// <summary>The parsed manifest of an opened package (§5). Every member satisfied the rules of §5–§6 and §10.3.</summary>
public sealed class PackManifest
{
    internal PackManifest() { }
    /// <summary>The <c>characterpack</c> format version.</summary>
    public PackVersion FormatVersion { get; internal init; }
    public string Id { get; internal init; } = "";
    /// <summary>The SemVer content version (informational, §4).</summary>
    public string Version { get; internal init; } = "";
    public LocalizedText Name { get; internal init; } = null!;
    public LocalizedText? Description { get; internal init; }
    public IReadOnlyList<PackAuthor> Authors { get; internal init; } = [];
    public string? Copyright { get; internal init; }
    public string? License { get; internal init; }
    public string? LicenseText { get; internal init; }
    /// <summary>The content languages, preferred first; <c>["und"]</c> when the manifest declares none (§5.2).</summary>
    public IReadOnlyList<string> Languages { get; internal init; } = ["und"];
    public string? Preview { get; internal init; }
    public string? Icon { get; internal init; }
    public string? DefaultCharacter { get; internal init; }
    public string? DefaultScript { get; internal init; }
    /// <summary><c>requires.characterScript</c>; null when the package has no scripts and declares no requirement.</summary>
    public PackVersion? RequiredScriptVersion { get; internal init; }
    public IReadOnlyList<PackCharacterEntry> Characters { get; internal init; } = [];
    public IReadOnlyList<PackScriptEntry> Scripts { get; internal init; } = [];
    /// <summary>The resources of supported media types. In a package of a newer minor version, resources of media types this reader
    /// does not know are left out (they are unavailable, §14).</summary>
    public IReadOnlyList<PackResourceEntry> Resources { get; internal init; } = [];
    /// <summary>True when the format's minor version is newer than this reader's (§14).</summary>
    public bool IsNewerMinorVersion => FormatVersion.Minor > PackVersion.Reader.Minor;
}
