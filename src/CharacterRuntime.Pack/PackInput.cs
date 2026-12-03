using Microsoft.Win32.SafeHandles;

namespace CharacterRuntime.Pack;

/// <summary>Random access to the bytes of an archive (CharacterPack.md §12: file, byte buffer, seekable stream, buffered non-seekable
/// stream). Reads are thread-safe; nothing is written anywhere. <see cref="Dispose"/> releases the input; later reads throw
/// <see cref="ObjectDisposedException"/>.</summary>
internal abstract class PackInput : IDisposable
{
    /// <summary>Archive size in bytes (fixed when the input is created).</summary>
    public abstract long Length { get; }
    /// <summary>Fills <paramref name="destination"/> with the bytes at <paramref name="offset"/>. The range must lie inside
    /// <see cref="Length"/> (callers check it).</summary>
    public abstract void Read(long offset, Span<byte> destination);
    public abstract void Dispose();
    public byte[] ReadArray(long offset, int count) { var bytes = new byte[count]; Read(offset, bytes); return bytes; }

    public static PackInput FromMemory(ReadOnlyMemory<byte> memory) => new MemoryInput(memory);

    sealed class MemoryInput(ReadOnlyMemory<byte> memory) : PackInput
    {
        /// <summary>The memory behind one reference, so that a read racing <see cref="Dispose"/> sees either the whole memory or none
        /// (a <see cref="ReadOnlyMemory{T}"/> field can be read torn).</summary>
        sealed class Holder(ReadOnlyMemory<byte> memory) { public readonly ReadOnlyMemory<byte> Memory = memory; }
        volatile Holder? data = new(memory);
        public override long Length { get; } = memory.Length;
        public override void Read(long offset, Span<byte> destination)
        {
            var holder = data;
            ObjectDisposedException.ThrowIf(holder == null, this);
            holder.Memory.Span.Slice(checked((int)offset), destination.Length).CopyTo(destination);
        }
        public override void Dispose() => data = null;
    }

    /// <summary>A file opened for reading; reads use positional I/O (<see cref="RandomAccess"/>), so they need no lock.</summary>
    internal sealed class FileInput : PackInput
    {
        readonly SafeFileHandle handle;
        FileInput(SafeFileHandle handle, long length) { this.handle = handle; Length = length; }
        public override long Length { get; }
        public static FileInput Open(string path)
        {
            var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
            try { return new FileInput(handle, RandomAccess.GetLength(handle)); }
            catch { handle.Dispose(); throw; }
        }
        public override void Read(long offset, Span<byte> destination)
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);
            while (destination.Length > 0)
            {
                int read = RandomAccess.Read(handle, destination, offset);
                if (read <= 0) throw new EndOfStreamException("The package file became shorter while it was open.");
                destination = destination[read..]; offset += read;
            }
        }
        public override void Dispose() => handle.Dispose();
    }

    /// <summary>A seekable stream: the archive is the bytes from the stream's position at open to its end. Reads seek under a lock.</summary>
    internal sealed class StreamInput : PackInput
    {
        readonly Stream stream;
        readonly long start;
        readonly bool leaveOpen;
        readonly Lock gate = new();
        bool disposed;
        public StreamInput(Stream stream, bool leaveOpen)
        {
            this.stream = stream; this.leaveOpen = leaveOpen; start = stream.Position; Length = Math.Max(0, stream.Length - start);
        }
        public override long Length { get; }
        public override void Read(long offset, Span<byte> destination)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                stream.Position = start + offset;
                stream.ReadExactly(destination);
            }
        }
        public override void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                if (!leaveOpen) stream.Dispose();
            }
        }
    }

    /// <summary>A non-seekable stream copied into memory, refused once it exceeds <paramref name="limit"/> bytes. The stream itself is
    /// disposed with the input unless <paramref name="leaveOpen"/>.</summary>
    internal sealed class BufferedInput : PackInput
    {
        readonly MemoryInput memory;
        readonly Stream stream;
        readonly bool leaveOpen;
        BufferedInput(byte[] bytes, int length, Stream stream, bool leaveOpen)
        { memory = new MemoryInput(bytes.AsMemory(0, length)); this.stream = stream; this.leaveOpen = leaveOpen; }
        public override long Length => memory.Length;
        /// <summary>Null when the stream holds more than <paramref name="limit"/> bytes.</summary>
        public static BufferedInput? Read(Stream stream, long limit, bool leaveOpen)
        {
            byte[] buffer = new byte[(int)Math.Min(limit + 1, 64 * 1024)];
            int length = 0;
            while (true)
            {
                if (length == buffer.Length)
                {
                    if (length > limit) return null;
                    Array.Resize(ref buffer, (int)Math.Min(limit + 1, (long)buffer.Length * 2));
                }
                int read = stream.Read(buffer, length, buffer.Length - length);
                if (read <= 0) break;
                length += read;
                if (length > limit) return null;
            }
            return new BufferedInput(buffer, length, stream, leaveOpen);
        }
        public override void Read(long offset, Span<byte> destination) => memory.Read(offset, destination);
        public override void Dispose() { memory.Dispose(); if (!leaveOpen) stream.Dispose(); }
    }
}
