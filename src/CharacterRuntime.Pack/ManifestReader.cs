using System.Globalization;

namespace CharacterRuntime.Pack;

/// <summary>The result of reading a manifest: the model (null when the format version is refused) and every diagnostic found, in the order
/// of the checks of CharacterPack.md §10.3 (then document order).</summary>
internal sealed record ManifestResult(PackManifest? Manifest, IReadOnlyList<PackDiagnostic> Diagnostics, IReadOnlyList<PackResourceEntry> UnavailableResources,
    IReadOnlyList<ZipEntry> UndeclaredEntries)
{
    public PackDiagnostic? FirstError => Diagnostics.FirstOrDefault(d => d.IsError);
}

/// <summary>Reads and checks the manifest against the prose rules of CharacterPack.md §5–§6, §10.3 and §14 (the JSON Schema of §16 is
/// not used). Diagnostics are grouped in the order of the §10.3 table: version, members and values (with <c>unknown-member</c>,
/// <c>unsupported-media-type</c> and <c>empty-package</c>), duplicates, entry existence, undeclared entries, reserved paths, variant
/// rules, references.</summary>
internal sealed class ManifestReader
{
    public static readonly IReadOnlySet<string> MediaTypes = new HashSet<string>(StringComparer.Ordinal)
        { "image/png", "image/jpeg", "audio/wav", "audio/mpeg", "text/plain", "text/markdown", "application/json" };
    const long MaxDeclaredSize = PackLimits.DefaultEntryBytes;
    const int MaxDurationMs = 600_000;

    enum Phase { Version, Members, Duplicates, Entries, Undeclared, Reserved, Variants, References }
    readonly List<(Phase Phase, int Order, PackDiagnostic Diagnostic)> diagnostics = [];
    readonly PackLimits limits;
    readonly ZipDirectory directory;
    bool newer;
    List<string> languages = [];
    /// <summary>Valid paths of every manifest item, including items with other errors: their entries are declared (no follow-on
    /// <c>undeclared-entry</c>).</summary>
    readonly HashSet<string> namedPaths = new(StringComparer.Ordinal);
    bool languagesDeclared;

    ManifestReader(PackLimits limits, ZipDirectory directory) { this.limits = limits; this.directory = directory; }

    void Add(Phase phase, string code, string pointer, string message) => diagnostics.Add((phase, diagnostics.Count, PackDiagnostic.Create(code, pointer, message)));
    void Warn(Phase phase, string code, string pointer, string message) => diagnostics.Add((phase, diagnostics.Count, PackCodes.Warning(code, pointer, message)));
    void Invalid(string pointer, string message) => Add(Phase.Members, PackCodes.ManifestInvalid, pointer, message);
    static string Ptr(string parent, string member) => parent + "/" + member.Replace("~", "~0").Replace("/", "~1");
    static string Ptr(string parent, int index) => parent + "/" + index.ToString(CultureInfo.InvariantCulture);
    static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static ManifestResult Read(JValue root, ZipDirectory directory, PackLimits limits)
    {
        var reader = new ManifestReader(limits, directory);
        var (manifest, unavailable, undeclared) = reader.ReadRoot(root);
        var ordered = reader.diagnostics.OrderBy(d => d.Phase).ThenBy(d => d.Order).Select(d => d.Diagnostic).ToArray();
        return new ManifestResult(manifest, ordered, unavailable, undeclared);
    }

    (PackManifest?, IReadOnlyList<PackResourceEntry>, IReadOnlyList<ZipEntry>) ReadRoot(JValue root)
    {
        if (root is not JObject o) { Invalid("", $"The manifest is {root.KindName}, not an object."); return (null, [], []); }
        // Version (§14) decides how everything else is read.
        var formatValue = o["characterpack"];
        if (formatValue == null) { Invalid("/characterpack", "The required member is missing."); return (null, [], []); }
        if (formatValue is not JString { Value: var formatText } || !PackVersion.TryParse(formatText, out var format))
        { Invalid("/characterpack", "The format version must be a string \"major.minor\"."); return (null, [], []); }
        if (format.Major != PackVersion.Reader.Major)
        { Add(Phase.Version, PackCodes.UnsupportedVersion, "/characterpack", $"Format {format} is not supported (this reader implements {PackVersion.Reader})."); return (null, [], []); }
        newer = format.Minor > PackVersion.Reader.Minor;

        Members(o, "", ["characterpack", "id", "version", "name", "description", "authors", "copyright", "license", "licenseText", "languages",
            "preview", "icon", "defaultCharacter", "defaultScript", "requires", "characters", "scripts", "resources"]);
        // languages first: localized text depends on the first language.
        if (o["languages"] is { } languagesValue)
        {
            languagesDeclared = true;
            if (Array(languagesValue, "/languages", 1, 64) is { } list)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < list.Count; i++)
                {
                    string pointer = Ptr("/languages", i);
                    if (Tag(list[i], pointer) is not { } tag) continue;
                    if (LanguageTags.IsUndetermined(tag)) { Invalid(pointer, "\"und\" is not allowed."); continue; }
                    if (!seen.Add(tag)) { Invalid(pointer, $"The language \"{tag}\" is listed twice."); continue; }
                    languages.Add(tag);
                }
            }
        }
        string id = Required(o, "", "id", v => ManifestSyntax.IsPackageId(v), "a package id (ids joined by '.', at most 128 characters)") ?? "";
        string version = Required(o, "", "version", ManifestSyntax.IsSemVer, "a SemVer 2.0.0 version of at most 64 characters") ?? "";
        LocalizedText? name = null;
        if (o["name"] is { } nameValue) name = Text(nameValue, "/name", 200, nonEmpty: true); else Invalid("/name", "The required member is missing.");
        var description = o["description"] is { } d ? Text(d, "/description", 4000, nonEmpty: false) : null;
        var authors = new List<PackAuthor>();
        if (o["authors"] is { } authorsValue && Array(authorsValue, "/authors", 0, 32) is { } authorList)
            for (int i = 0; i < authorList.Count; i++) if (Author(authorList[i], Ptr("/authors", i)) is { } a) authors.Add(a);
        string? copyright = Optional(o, "", "copyright", s => ManifestSyntax.Length(s) <= 500, "a string of at most 500 characters");
        string? license = Optional(o, "", "license", s => s.Length <= 200 && ManifestSyntax.IsSpdxExpression(s), "an SPDX license expression of at most 200 characters");
        string? licenseText = Optional(o, "", "licenseText", ManifestSyntax.IsId, "a resource id");
        string? preview = Optional(o, "", "preview", ManifestSyntax.IsId, "a resource id");
        string? icon = Optional(o, "", "icon", ManifestSyntax.IsId, "a resource id");
        string? defaultCharacter = Optional(o, "", "defaultCharacter", ManifestSyntax.IsId, "a character id");
        string? defaultScript = Optional(o, "", "defaultScript", ManifestSyntax.IsId, "a script id");
        PackVersion? requires = null;
        if (o["requires"] is { } requiresValue)
        {
            if (requiresValue is not JObject r) Invalid("/requires", "The member must be an object.");
            else
            {
                Members(r, "/requires", ["characterScript"]);
                string? level = Required(r, "/requires", "characterScript", s => PackVersion.TryParse(s, out _), "a version \"major.minor\" (1–3 digits each)");
                if (level != null) requires = PackVersion.Parse(level);
            }
        }

        var characters = new List<PackCharacterEntry>();
        var characterList = o["characters"] is { } cv ? Array(cv, "/characters", 0, int.MaxValue) : null;
        if (o["characters"] == null) Invalid("/characters", "The required member is missing.");
        if (characterList != null)
        {
            if (characterList.Count > limits.MaxCharacters) Invalid("/characters", $"{N(characterList.Count)} characters exceed the limit of {N(limits.MaxCharacters)}.");
            for (int i = 0; i < characterList.Count; i++) if (Character(characterList[i], Ptr("/characters", i)) is { } c) characters.Add(c);
        }
        var scripts = new List<PackScriptEntry>();
        var scriptList = o["scripts"] is { } sv ? Array(sv, "/scripts", 0, int.MaxValue) : null;
        if (scriptList != null)
        {
            if (scriptList.Count > limits.MaxScripts) Invalid("/scripts", $"{N(scriptList.Count)} scripts exceed the limit of {N(limits.MaxScripts)}.");
            for (int i = 0; i < scriptList.Count; i++) if (Script(scriptList[i], Ptr("/scripts", i)) is { } s) scripts.Add(s);
        }
        var resources = new List<PackResourceEntry>();
        var resourceList = o["resources"] is { } rv ? Array(rv, "/resources", 0, int.MaxValue) : null;
        if (resourceList != null)
        {
            if (resourceList.Count > limits.MaxResources) Invalid("/resources", $"{N(resourceList.Count)} resources exceed the limit of {N(limits.MaxResources)}.");
            for (int i = 0; i < resourceList.Count; i++) if (Resource(resourceList[i], Ptr("/resources", i)) is { } r) resources.Add(r);
        }
        if (characterList is { Count: 0 } && (scriptList == null || scriptList.Count == 0))
            Add(Phase.Members, PackCodes.EmptyPackage, "/characters", "The package declares no character and no script.");

        var entries = characters.Cast<PackEntry>().Concat(scripts).Concat(resources).ToArray();
        // Duplicates (§5.3–§5.5, §6.2): ids per kind (scripts and resources per language), paths across all entries.
        Duplicates(characters, c => c.Id, "id");
        Duplicates(scripts, s => s.Id + "\n" + (s.Language?.ToLowerInvariant() ?? ""), "(id, language)");
        Duplicates(resources, r => r.Id + "\n" + (r.Language?.ToLowerInvariant() ?? ""), "(id, language)");
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in entries)
            if (!paths.Add(e.Path)) Add(Phase.Duplicates, PackCodes.DuplicatePath, e.Pointer + "/path", $"The path \"{e.Path}\" is declared twice.");

        // Entries exist with the declared size (§10.3).
        foreach (var e in entries)
        {
            var zip = directory.Find(e.Path);
            if (zip == null) Add(Phase.Entries, PackCodes.MissingEntry, e.Pointer + "/path", $"The archive has no entry \"{e.Path}\".");
            else if (zip.UncompressedSize != e.Size)
                Add(Phase.Entries, PackCodes.SizeMismatch, e.Pointer + "/size", $"The declared size {N(e.Size)} differs from the archive's {N(zip.UncompressedSize)}.");
        }

        // Undeclared entries (§10.3; a warning under the newer-minor rule of §14) and reserved paths (§6.1).
        var undeclared = new List<ZipEntry>();
        foreach (var zip in directory.Entries)
        {
            if (zip.IsDirectory || zip.Name == PackPaths.Manifest || paths.Contains(zip.Name) || namedPaths.Contains(zip.Name)) continue;
            if (newer) { undeclared.Add(zip); Warn(Phase.Undeclared, PackCodes.UndeclaredEntry, zip.Name, "The entry is not declared by any member this reader knows; it is ignored."); }
            else if (!PackPaths.IsReserved(zip.Name)) Add(Phase.Undeclared, PackCodes.UndeclaredEntry, zip.Name, "The entry is not declared in the manifest.");
        }
        foreach (var e in entries)
            if (PackPaths.IsReserved(e.Path)) Add(Phase.Reserved, PackCodes.ReservedPath, e.Pointer + "/path", "Paths under signatures/ are reserved.");
        if (!newer)
            foreach (var zip in directory.Entries)
                if (PackPaths.IsReserved(zip.Name)) Add(Phase.Reserved, PackCodes.ReservedPath, zip.Name, "A 1.0 package has no entry under signatures/.");

        // Variant rules, requires, durationMs (§5.2, §5.4, §5.5, §6.2).
        if (o["scripts"] != null && o["requires"] == null)
            Add(Phase.Variants, PackCodes.ManifestInvalid, "/requires", "\"requires\" is required when \"scripts\" is present.");
        foreach (var e in scripts.Cast<PackEntry>().Concat(resources))
        {
            string? language = e is PackScriptEntry s ? s.Language : ((PackResourceEntry)e).Language;
            if (language == null) continue;
            if (LanguageTags.IsUndetermined(language))
                Add(Phase.Variants, PackCodes.ManifestInvalid, e.Pointer + "/language", "\"und\" is not allowed; a language-neutral variant omits \"language\".");
            else if (!languages.Any(l => LanguageTags.AreEqual(l, language)))
                Add(Phase.Variants, PackCodes.ManifestInvalid, e.Pointer + "/language", $"The language \"{language}\" is not listed in the package's \"languages\".");
        }
        foreach (var group in scripts.GroupBy(s => s.Id))
        {
            var first = group.First();
            foreach (var s in group.Skip(1))
            {
                if (!SameSet(s.Entries, first.Entries, StringComparer.OrdinalIgnoreCase))
                    Add(Phase.Variants, PackCodes.ManifestInvalid, s.Pointer + "/entries", $"The variants of script \"{s.Id}\" declare different entries.");
                if (!SameSet(s.HostCharacters, first.HostCharacters, StringComparer.Ordinal))
                    Add(Phase.Variants, PackCodes.ManifestInvalid, s.Pointer + "/hostCharacters", $"The variants of script \"{s.Id}\" declare different host characters.");
                if (!SameSet(s.HostObjects.Select(Key), first.HostObjects.Select(Key), StringComparer.Ordinal))
                    Add(Phase.Variants, PackCodes.ManifestInvalid, s.Pointer + "/hostObjects", $"The variants of script \"{s.Id}\" declare different host objects.");
            }
        }
        foreach (var group in resources.GroupBy(r => r.Id))
        {
            var first = group.First();
            foreach (var r in group.Skip(1))
                if (r.Type != first.Type) Add(Phase.Variants, PackCodes.ManifestInvalid, r.Pointer + "/type", $"The variants of resource \"{r.Id}\" have different types.");
        }
        foreach (var r in resources)
        {
            if (!MediaTypes.Contains(r.Type)) continue;
            if (r.Type == "audio/mpeg" && r.DurationMs == null) Add(Phase.Variants, PackCodes.ManifestInvalid, r.Pointer + "/durationMs", "An audio/mpeg resource requires \"durationMs\".");
            if (r.Type != "audio/mpeg" && r.DurationMs != null) Add(Phase.Variants, PackCodes.ManifestInvalid, r.Pointer + "/durationMs", "\"durationMs\" is allowed only on audio/mpeg resources.");
        }

        // References (§6.3, §10.3): unknown-id when no item of the referenced kind has the id (whatever other kinds have it);
        // invalid-reference only when a resource with the id exists and has a media type the member does not allow.
        var characterIds = characters.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var scriptIds = scripts.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var resourceTypes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in resources) resourceTypes.TryAdd(r.Id, r.Type);
        void Reference(string? reference, string pointer, string kind, IReadOnlySet<string>? ids, string[]? types)
        {
            if (reference == null) return;
            if (ids != null)
            {
                if (!ids.Contains(reference)) Add(Phase.References, PackCodes.UnknownId, pointer, $"No {kind} has the id \"{reference}\".");
                return;
            }
            if (resourceTypes.TryGetValue(reference, out string? type))
            {
                if (types!.Contains(type) || !MediaTypes.Contains(type)) return;
                Add(Phase.References, PackCodes.InvalidReference, pointer, $"Resource \"{reference}\" has type {type}; expected {string.Join(" or ", types!)}.");
                return;
            }
            Add(Phase.References, PackCodes.UnknownId, pointer, $"No resource has the id \"{reference}\".");
        }
        string[] images = ["image/png", "image/jpeg"], texts = ["text/plain", "text/markdown"];
        Reference(defaultCharacter, "/defaultCharacter", "character", characterIds, null);
        Reference(defaultScript, "/defaultScript", "script", scriptIds, null);
        Reference(preview, "/preview", "resource", null, images);
        Reference(icon, "/icon", "resource", null, images);
        Reference(licenseText, "/licenseText", "resource", null, texts);
        foreach (var c in characters)
        {
            Reference(c.Preview, c.Pointer + "/preview", "resource", null, images);
            Reference(c.Icon, c.Pointer + "/icon", "resource", null, images);
        }

        var manifest = new PackManifest
        {
            FormatVersion = format, Id = id, Version = version, Name = name ?? new LocalizedText("", [], "und"), Description = description,
            Authors = authors, Copyright = copyright, License = license, LicenseText = licenseText,
            Languages = languagesDeclared ? languages.ToArray() : ["und"], Preview = preview, Icon = icon,
            DefaultCharacter = defaultCharacter, DefaultScript = defaultScript, RequiredScriptVersion = requires,
            Characters = characters, Scripts = scripts, Resources = resources.Where(r => MediaTypes.Contains(r.Type)).ToArray(),
        };
        return (manifest, resources.Where(r => !MediaTypes.Contains(r.Type)).ToArray(), undeclared);
    }

    static string Key(PackHostObject h) => h.Name + "\n" + h.Interface.ToLowerInvariant();
    static bool SameSet(IEnumerable<string> a, IEnumerable<string> b, StringComparer comparer) => a.ToHashSet(comparer).SetEquals(b);

    void Duplicates<T>(IEnumerable<T> items, Func<T, string> key, string what) where T : PackEntry
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
            if (!seen.Add(key(item))) Add(Phase.Duplicates, PackCodes.DuplicateId, item.Pointer + "/id", $"Another entry of this kind has the same {what}.");
    }

    /// <summary>Unknown members: errors for a minor version up to the reader's, warnings (<c>unknown-member</c>) for a newer one (§14).</summary>
    void Members(JObject o, string pointer, string[] known)
    {
        foreach (var member in o.Members)
        {
            if (known.Contains(member.Key)) continue;
            if (newer) Warn(Phase.Members, PackCodes.UnknownMember, Ptr(pointer, member.Key), $"Unknown member \"{member.Key}\" (ignored: the package's minor version is newer).");
            else Invalid(Ptr(pointer, member.Key), $"Unknown member \"{member.Key}\".");
        }
    }

    IReadOnlyList<JValue>? Array(JValue value, string pointer, int min, int max)
    {
        if (value is not JArray a) { Invalid(pointer, $"The member must be an array, not {value.KindName}."); return null; }
        if (a.Items.Count < min) { Invalid(pointer, $"The array must have at least {N(min)} item(s)."); return null; }
        if (a.Items.Count > max) { Invalid(pointer, $"The array must have at most {N(max)} items."); return null; }
        return a.Items;
    }

    string? ReadString(JValue value, string pointer, Func<string, bool> rule, string expected)
    {
        if (value is JString { Value: var s } && rule(s)) return s;
        Invalid(pointer, value is JString ? $"The value must be {expected}." : $"The value must be {expected}, not {value.KindName}.");
        return null;
    }

    string? Required(JObject o, string pointer, string member, Func<string, bool> rule, string expected)
    {
        if (o[member] is { } v) return ReadString(v, Ptr(pointer, member), rule, expected);
        Invalid(Ptr(pointer, member), "The required member is missing.");
        return null;
    }

    string? Optional(JObject o, string pointer, string member, Func<string, bool> rule, string expected)
        => o[member] is { } v ? ReadString(v, Ptr(pointer, member), rule, expected) : null;

    string? Tag(JValue value, string pointer) => ReadString(value, pointer, LanguageTags.IsWellFormed, "a well-formed BCP 47 language tag of at most 35 characters");

    long? Size(JObject o, string pointer)
    {
        string p = Ptr(pointer, "size");
        if (o["size"] is not { } v) { Invalid(p, "The required member is missing."); return null; }
        if (v is JInteger { Value: >= 0 and <= MaxDeclaredSize } i) return i.Value;
        Invalid(p, $"The size must be an integer from 0 to {N(MaxDeclaredSize)}.");
        return null;
    }

    /// <summary>Localized text (§5.1): a string, or an object of language tags (well-formed, not <c>und</c>, unique ignoring case) to
    /// strings that contains the package's first language. Lengths count Unicode scalar values.</summary>
    LocalizedText? Text(JValue value, string pointer, int max, bool nonEmpty)
    {
        bool Fits(string s) { int n = ManifestSyntax.Length(s); return n <= max && (!nonEmpty || n > 0); }
        string first = languagesDeclared && languages.Count > 0 ? languages[0] : "und";
        string limit = nonEmpty ? $"1 to {N(max)} characters" : $"at most {N(max)} characters";
        if (value is JString { Value: var single })
        {
            if (Fits(single)) return new LocalizedText(single, [], first);
            Invalid(pointer, $"The text must have {limit}.");
            return null;
        }
        if (value is not JObject o) { Invalid(pointer, $"Localized text must be a string or an object, not {value.KindName}."); return null; }
        if (o.Members.Count == 0) { Invalid(pointer, "Localized text must have at least one language."); return null; }
        bool ok = true;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, text) in o.Members)
        {
            string p = Ptr(pointer, key);
            if (!LanguageTags.IsWellFormed(key) || LanguageTags.IsUndetermined(key)) { Invalid(p, $"\"{key}\" is not a language tag (well-formed BCP 47, not \"und\")."); ok = false; }
            else if (!seen.Add(key)) { Invalid(p, $"The language \"{key}\" appears twice (tags are compared ignoring case)."); ok = false; }
            if (text is not JString { Value: var s } || !Fits(s)) { Invalid(p, $"The text must be a string of {limit}."); ok = false; }
        }
        if (ok && !seen.Contains(first))
        {
            Invalid(pointer, languagesDeclared ? $"Localized text must contain the package's first language \"{first}\"."
                : "The package declares no languages, so localized text must be a string.");
            ok = false;
        }
        return ok ? new LocalizedText(null, o.Members.Select(m => new KeyValuePair<string, string>(m.Key, ((JString)m.Value).Value)).ToArray(), first) : null;
    }

    PackAuthor? Author(JValue value, string pointer)
    {
        if (value is not JObject o) { Invalid(pointer, "An author must be an object."); return null; }
        Members(o, pointer, ["name", "url", "email"]);
        string? name = Required(o, pointer, "name", s => ManifestSyntax.Length(s) <= 200, "a string of at most 200 characters");
        string? url = Optional(o, pointer, "url", s => ManifestSyntax.Length(s) <= 500 && ManifestSyntax.IsHttpsUrl(s), "an https:// URL of at most 500 characters");
        string? email = Optional(o, pointer, "email", s => ManifestSyntax.Length(s) <= 200, "a string of at most 200 characters");
        return name == null ? null : new PackAuthor(name, url, email);
    }

    /// <summary>The members every entry has: id, path, size, sha256 (§5.3–§5.5, §11.1).</summary>
    bool Common(JObject o, string pointer, out string id, out string path, out long size, out string sha256)
    {
        string? i = Required(o, pointer, "id", ManifestSyntax.IsId, "an id ([a-z][a-z0-9-]{0,63})");
        string? p = Required(o, pointer, "path", s => PackPaths.IsValid(s) && s != PackPaths.Manifest, "a valid entry path (CharacterPack.md §6.1) other than characterpack.json");
        long? n = Size(o, pointer);
        string? h = Required(o, pointer, "sha256", ManifestSyntax.IsSha256, "64 lowercase hexadecimal digits");
        if (p != null) namedPaths.Add(p);
        id = i ?? ""; path = p ?? ""; size = n ?? 0; sha256 = h ?? "";
        return i != null && p != null && n != null && h != null;
    }

    PackCharacterEntry? Character(JValue value, string pointer)
    {
        if (value is not JObject o) { Invalid(pointer, "A character entry must be an object."); return null; }
        Members(o, pointer, ["id", "path", "size", "sha256", "name", "description", "languages", "preview", "icon", "guid"]);
        bool ok = Common(o, pointer, out string id, out string path, out long size, out string sha);
        var name = o["name"] is { } n ? Text(n, pointer + "/name", 200, nonEmpty: true) : null;
        var description = o["description"] is { } d ? Text(d, pointer + "/description", 4000, nonEmpty: false) : null;
        var tags = new List<string>();
        if (o["languages"] is { } lv && Array(lv, pointer + "/languages", 0, 64) is { } list)
            for (int i = 0; i < list.Count; i++)
            {
                string p = Ptr(pointer + "/languages", i);
                if (Tag(list[i], p) is not { } tag) continue;
                if (LanguageTags.IsUndetermined(tag)) Invalid(p, "\"und\" is not allowed.");
                else tags.Add(tag);
            }
        string? preview = Optional(o, pointer, "preview", ManifestSyntax.IsId, "a resource id");
        string? icon = Optional(o, pointer, "icon", ManifestSyntax.IsId, "a resource id");
        string? guid = Optional(o, pointer, "guid", ManifestSyntax.IsGuid, "a GUID in lowercase text form (8-4-4-4-12 hexadecimal digits)");
        return ok ? new PackCharacterEntry
        {
            Id = id, Path = path, Size = size, Sha256 = sha, Pointer = pointer, Name = name, Description = description, Languages = tags,
            Preview = preview, Icon = icon, Guid = guid,
        } : null;
    }

    PackScriptEntry? Script(JValue value, string pointer)
    {
        if (value is not JObject o) { Invalid(pointer, "A script entry must be an object."); return null; }
        Members(o, pointer, ["id", "language", "path", "size", "sha256", "entries", "title", "hostCharacters", "hostObjects"]);
        bool ok = Common(o, pointer, out string id, out string path, out long size, out string sha);
        string? language = o["language"] is { } lv ? Tag(lv, pointer + "/language") : null;
        if (o["language"] != null && language == null) ok = false;
        var entries = new List<string>();
        if (o["entries"] is not { } ev) { Invalid(pointer + "/entries", "The required member is missing."); ok = false; }
        else if (Array(ev, pointer + "/entries", 1, 256) is not { } list) ok = false;
        else
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                string p = Ptr(pointer + "/entries", i);
                if (ReadString(list[i], p, ManifestSyntax.IsScriptName, "a procedure name ([A-Za-z][A-Za-z0-9_]{0,254})") is not { } e) { ok = false; continue; }
                if (!seen.Add(e)) { Invalid(p, $"The entry \"{e}\" is listed twice (entries are compared ignoring case)."); ok = false; continue; }
                entries.Add(e);
            }
        }
        var title = o["title"] is { } t ? Text(t, pointer + "/title", 200, nonEmpty: true) : null;
        var hostCharacters = new List<string>();
        if (o["hostCharacters"] is { } hv && Array(hv, pointer + "/hostCharacters", 0, 64) is { } hostList)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < hostList.Count; i++)
            {
                string p = Ptr(pointer + "/hostCharacters", i);
                if (ReadString(hostList[i], p, s => ManifestSyntax.Length(s) is >= 1 and <= 64, "a name of 1 to 64 characters") is not { } h) continue;
                if (!seen.Add(h)) Invalid(p, $"The host character \"{h}\" is listed twice."); else hostCharacters.Add(h);
            }
        }
        var hostObjects = new List<PackHostObject>();
        if (o["hostObjects"] is { } ov && Array(ov, pointer + "/hostObjects", 0, 64) is { } objectList)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < objectList.Count; i++)
            {
                string p = Ptr(pointer + "/hostObjects", i);
                if (objectList[i] is not JObject h) { Invalid(p, "A host object must be an object."); continue; }
                Members(h, p, ["name", "interface"]);
                string? name = Required(h, p, "name", s => ManifestSyntax.Length(s) is >= 1 and <= 64, "a name of 1 to 64 characters");
                string? type = Required(h, p, "interface", ManifestSyntax.IsScriptName, "an interface name ([A-Za-z][A-Za-z0-9_]{0,254})");
                if (name == null || type == null) continue;
                if (!seen.Add(name)) Invalid(p + "/name", $"The host object \"{name}\" is listed twice."); else hostObjects.Add(new PackHostObject(name, type));
            }
        }
        return ok ? new PackScriptEntry
        {
            Id = id, Path = path, Size = size, Sha256 = sha, Pointer = pointer, Language = language, Entries = entries, Title = title,
            HostCharacters = hostCharacters, HostObjects = hostObjects,
        } : null;
    }

    PackResourceEntry? Resource(JValue value, string pointer)
    {
        if (value is not JObject o) { Invalid(pointer, "A resource entry must be an object."); return null; }
        Members(o, pointer, ["id", "language", "type", "path", "size", "sha256", "durationMs", "description"]);
        bool ok = Common(o, pointer, out string id, out string path, out long size, out string sha);
        string? language = o["language"] is { } lv ? Tag(lv, pointer + "/language") : null;
        if (o["language"] != null && language == null) ok = false;
        string? type = null;
        if (o["type"] is not { } tv) { Invalid(pointer + "/type", "The required member is missing."); ok = false; }
        else if (tv is not JString { Value: var t }) { Invalid(pointer + "/type", $"The media type must be a string, not {tv.KindName}."); ok = false; }
        else
        {
            type = t;
            if (!MediaTypes.Contains(t))
            {
                if (newer) Warn(Phase.Members, PackCodes.UnsupportedMediaType, pointer + "/type", $"The media type \"{t}\" is not supported by this reader; the resource is unavailable.");
                else { Add(Phase.Members, PackCodes.UnsupportedMediaType, pointer + "/type", $"The media type \"{t}\" is not supported (CharacterPack.md §8)."); ok = false; }
            }
        }
        int? duration = null;
        if (o["durationMs"] is { } dv)
        {
            if (dv is JInteger { Value: >= 1 and <= MaxDurationMs } di) duration = (int)di.Value;
            else { Invalid(pointer + "/durationMs", $"The duration must be an integer from 1 to {N(MaxDurationMs)}."); ok = false; }
        }
        var description = o["description"] is { } d ? Text(d, pointer + "/description", 4000, nonEmpty: false) : null;
        return ok && type != null ? new PackResourceEntry
        {
            Id = id, Path = path, Size = size, Sha256 = sha, Pointer = pointer, Language = language, Type = type, DurationMs = duration,
            Description = description,
        } : null;
    }
}
