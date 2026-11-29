namespace CharacterRuntime.Acs;

/// <summary>
/// Which mouth overlay records the renderer can show: the frame has at least one image layer of its own, it carries at most seven
/// records, exactly one record has the shape, and that record is drawable: Replace Body 0 or 1, and its image index (bytes +2…+5, one
/// u32) is below the character's image count (Microsoft Agent 6.1 silently skips a record whose index is out of range).
/// The one definition used by every mouth composition path.
/// </summary>
/// <remarks>Each caller presents a refusal in its own way (exception type, wording, which fact it reports first), but all of them
/// evaluate the facts through <see cref="Check(IReadOnlyList{MouthOverlayRecord},MouthShape,int,long)"/>, so the rule itself
/// (<see cref="MouthShapeCheck.CanDraw"/>) exists once. Callers that do not pass the image count check the index against the 16-bit
/// range (<see cref="SixteenBitImageRange"/>); for a character with fewer than 65,536 images that refuses exactly the records whose
/// bytes +4/+5 are nonzero.</remarks>
public static class MouthEligibility
{
    /// <summary>The most mouth records a frame may carry (one per <see cref="MouthShape"/>).</summary>
    public const int MaxRecords = 7;
    /// <summary>Diagnostic code of a record whose 32-bit image index is not below the image count (the record is not drawn).</summary>
    public const string ImageOutOfRangeCode = "mouth-image-out-of-range";
    /// <summary>The image range assumed by callers that do not pass the image count: indices that fit in 16 bits.</summary>
    public const long SixteenBitImageRange = 0x10000;
    /// <summary><see cref="IsRenderable(MouthOverlayRecord,long)"/> with the 16-bit image range (<see cref="SixteenBitImageRange"/>).</summary>
    public static bool IsRenderable(MouthOverlayRecord record) => IsRenderable(record, SixteenBitImageRange);
    /// <summary>True when Replace Body is 0 or 1 and the image index is below <paramref name="imageCount"/>, so the record can be drawn
    /// with color-key transparency.</summary>
    public static bool IsRenderable(MouthOverlayRecord record, long imageCount) => record.ReplaceFlag <= 1 && IsImageInRange(record, imageCount);
    /// <summary>True when the record's 32-bit image index is below <paramref name="imageCount"/>.</summary>
    public static bool IsImageInRange(MouthOverlayRecord record, long imageCount) { ArgumentNullException.ThrowIfNull(record); return record.ImageIndex < imageCount; }
    /// <summary>Evaluates the rule for one shape of a frame with <paramref name="layerCount"/> image layers and these records, with the
    /// 16-bit image range (<see cref="SixteenBitImageRange"/>).</summary>
    public static MouthShapeCheck Check(IReadOnlyList<MouthOverlayRecord> records, MouthShape shape, int layerCount)
        => Check(records, shape, layerCount, SixteenBitImageRange);
    /// <summary>Evaluates the rule for one shape of a frame in a character with <paramref name="imageCount"/> images.</summary>
    public static MouthShapeCheck Check(IReadOnlyList<MouthOverlayRecord> records, MouthShape shape, int layerCount, long imageCount)
    {
        ArgumentNullException.ThrowIfNull(records);
        MouthOverlayRecord? first = null; int matches = 0;
        foreach (var record in records) if (record.Type == (byte)shape) { first ??= record; matches++; }
        return new(Enum.IsDefined(shape), layerCount > 0, records.Count, matches, first, imageCount);
    }
}

/// <summary>The facts of the mouth rule for one shape on one frame (see <see cref="MouthEligibility.Check(IReadOnlyList{MouthOverlayRecord},MouthShape,int,long)"/>).</summary>
/// <param name="ShapeDefined">The shape is one of the seven defined shapes.</param>
/// <param name="HasLayers">The frame has at least one image layer of its own.</param>
/// <param name="RecordCount">Mouth records of the frame.</param>
/// <param name="Matches">Records of this shape.</param>
/// <param name="Record">The first record of this shape, or null.</param>
/// <param name="ImageCount">The range the image index is checked against: the character's image count, or the 16-bit range.</param>
public readonly record struct MouthShapeCheck(bool ShapeDefined, bool HasLayers, int RecordCount, int Matches, MouthOverlayRecord? Record, long ImageCount = MouthEligibility.SixteenBitImageRange)
{
    /// <summary>More than <see cref="MouthEligibility.MaxRecords"/> records.</summary>
    public bool TooManyRecords => RecordCount > MouthEligibility.MaxRecords;
    /// <summary>The single matching record's image index is not below <see cref="ImageCount"/>: it is not drawn
    /// (<see cref="MouthEligibility.ImageOutOfRangeCode"/>).</summary>
    public bool ImageOutOfRange => Matches == 1 && !MouthEligibility.IsImageInRange(Record!, ImageCount);
    /// <summary>The single matching record is not drawable: Replace Body above 1, or <see cref="ImageOutOfRange"/>.</summary>
    public bool ReservedFlags => Matches == 1 && !MouthEligibility.IsRenderable(Record!, ImageCount);
    /// <summary>The rule: the shape can be drawn on this frame.</summary>
    public bool CanDraw => ShapeDefined && HasLayers && !TooManyRecords && Matches == 1 && !ReservedFlags;
}
