using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Wpf;

/// <summary>The audio files (WAV, or MP3 for MPEG Layer-3 sounds) that WPF <see cref="System.Windows.Media.MediaPlayer"/> needs (it plays URIs, not memory streams), written into a
/// folder owned by one instance. Independent of the working directory and of where the application is installed.</summary>
/// <remarks>
/// Each instance creates its own new folder <c>&lt;root&gt;/&lt;process id&gt;-&lt;random&gt;</c> (default root:
/// <c>%TEMP%/CharacterRuntime/audio</c>), so overlapping sinks, agents and application instances never share or delete each other's files.
/// <see cref="Dispose"/> deletes exactly the files this instance wrote and then its folder only if it is empty; it never deletes
/// recursively and never touches anything else. A file that is still locked (a player that has not released it yet) is left behind,
/// listed in <see cref="LeftBehind"/>, and removed later by the operating system's temporary-file cleanup. Paths through symbolic links
/// or junctions are refused.
/// </remarks>
public sealed class TemporaryAudioFiles : IDisposable
{
    readonly Dictionary<object, string> files = new(ReferenceEqualityComparer.Instance);
    readonly string root;
    string? folder;
    bool disposed;

    /// <param name="root">Parent folder for this instance's folder; <c>null</c> uses <c>%TEMP%/CharacterRuntime/audio</c>.</param>
    public TemporaryAudioFiles(string? root = null) => this.root = Path.GetFullPath(root ?? DefaultRoot);

    /// <summary>The default parent folder: <c>Path.GetTempPath()/CharacterRuntime/audio</c>.</summary>
    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), "CharacterRuntime", "audio");
    /// <summary>This instance's folder, or <c>null</c> before the first clip is written.</summary>
    public string? Folder => folder;
    /// <summary>Files this instance wrote and could not delete during <see cref="Dispose"/> (still open by a player).</summary>
    public IReadOnlyList<string> LeftBehind { get; private set; } = [];

    /// <summary>The path of <paramref name="clip"/>'s file (<see cref="WaveAudio.FileExtension"/>), writing it on first use (one file per clip instance).</summary>
    public string PathOf(WaveAudio clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        return PathOf(clip, clip.FileExtension, () => clip.ToArray());
    }
    /// <summary>The path of encoded speech audio's file (<c>.mp3</c>, R3: Runtime.md §16.5), writing it on first use.</summary>
    public string PathOf(EncodedAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        return PathOf(audio, ".mp3", () => audio.Data.ToArray());
    }
    string PathOf(object key, string extension, Func<byte[]> bytes)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (files.TryGetValue(key, out string? existing)) return existing;
        if (folder == null)
        {
            string candidate = Path.Combine(root, $"{Environment.ProcessId}-{Guid.NewGuid():N}");
            RefuseLinks(candidate);
            Directory.CreateDirectory(root);
            if (Directory.Exists(candidate)) throw new IOException("Audio folder already exists: " + candidate);
            Directory.CreateDirectory(candidate);
            RefuseLinks(candidate);
            folder = candidate;
        }
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes());
        files.Add(key, path);
        return path;
    }

    /// <summary>Deletes this instance's files and then its folder if it is empty. Idempotent.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var kept = new List<string>();
        foreach (string path in files.Values)
            try { File.Delete(path); } catch (IOException) { kept.Add(path); } catch (UnauthorizedAccessException) { kept.Add(path); }
        files.Clear();
        LeftBehind = kept;
        if (folder != null && kept.Count == 0)
            try { Directory.Delete(folder, recursive: false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static void RefuseLinks(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Audio folder path traverses a link: " + dir.FullName);
    }
}
