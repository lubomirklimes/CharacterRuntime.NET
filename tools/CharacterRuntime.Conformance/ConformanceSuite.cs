namespace CharacterRuntime.Conformance;

/// <summary>
/// One suite of the conformance repository (Conformance.md §2, §12.1): the runtime suite at the root, the CharacterScript suite in
/// <c>script/</c> and the CharacterPack suite in <c>pack/</c>. Each has its own manifest, fixture format, result file format and digest;
/// file paths in every manifest are relative to the repository root.
/// </summary>
public sealed record ConformanceSuite(string Name, string Root, string FixtureFormat, string ResultFormat)
{
    public static ConformanceSuite Runtime { get; } = new("runtime", "", ConformanceFixture.Format, ConformanceFixture.ResultFormat);
    public static ConformanceSuite Script { get; } = new("script", "script/", "characterscript-conformance/1", "characterscript-conformance-result/1");
    public static ConformanceSuite Pack { get; } = new("pack", "pack/", "characterpack-conformance/1", "characterpack-conformance-result/1");
    public static IReadOnlyList<ConformanceSuite> All { get; } = [Runtime, Script, Pack];

    /// <summary>The manifest's path relative to the repository root.</summary>
    public string ManifestPath => Root + ConformanceManifest.FileName;

    /// <summary>The folders (relative to the repository root) that hold only generated fixture and input files of this suite.</summary>
    public IReadOnlyList<string> GeneratedFolders => Root.Length == 0 ? ["inputs", "fixtures"] : [Root + "fixtures", Root + "inputs"];

    /// <summary>The suite named <paramref name="name"/> (<c>runtime</c>, <c>script</c>, <c>pack</c>; a trailing <c>/</c> is allowed),
    /// or null.</summary>
    public static ConformanceSuite? Named(string name) => All.FirstOrDefault(s => s.Name == name.TrimEnd('/'));

    /// <summary>The suite whose fixtures and manifest carry <paramref name="format"/>, or null.</summary>
    public static ConformanceSuite? OfFormat(string format) => All.FirstOrDefault(s => s.FixtureFormat == format);
}
