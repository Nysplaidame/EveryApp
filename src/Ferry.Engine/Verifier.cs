using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using EveryApp.Core.FileSystem;
using EveryApp.Core.Hashing;

namespace Ferry.Engine;

/// <summary>Reads a file back and compares it with the hash taken while it was copied.</summary>
public static class Verifier
{
    private const int ChunkSize = FileCopier.DefaultBufferSizeBytes;
    private const int Depth = FileCopier.PipelineDepth;
    private const int Alignment = 4096; // a whole number of sectors on every drive, so unbuffered reads stay legal

    /// <summary>
    /// True when <paramref name="destination"/> hashes to <paramref name="expectedHash"/>. The file is read UNBUFFERED, so the data comes from
    /// the disk and a stale page in the cache cannot fake a match. Read failures throw <see cref="FileSystemException"/>.
    /// </summary>
    public static async Task<bool> MatchesAsync(IFileSystem fs, string destination, byte[] expectedHash, HashAlgorithmKind kind, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentException.ThrowIfNullOrEmpty(destination);
        ArgumentNullException.ThrowIfNull(expectedHash);
        var actual = await HashAsync(fs, destination, unbuffered: true, kind, ct).ConfigureAwait(false);
        return actual.Length == expectedHash.Length && CryptographicOperations.FixedTimeEquals(actual, expectedHash);
    }

    /// <summary>
    /// True when every 4 KB block of <paramref name="destination"/> is either the same as in <paramref name="source"/> or all zeros: what a power
    /// cut leaves of a copy whose data had not all reached the disk. False as soon as a block holds anything else, or when the lengths differ.
    /// Read failures throw <see cref="FileSystemException"/>.
    /// </summary>
    public static async Task<bool> OnlyBlanksDifferAsync(IFileSystem fs, string source, string destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentException.ThrowIfNullOrEmpty(destination);
        var original = fs.OpenRead(source, unbuffered: false);
        await using (original.ConfigureAwait(false))
        {
            var copy = fs.OpenRead(destination, unbuffered: true);
            await using (copy.ConfigureAwait(false))
            {
                var length = original.Length;
                if (copy.Length != length)
                {
                    return false;
                }

                var pool = BufferPool.Shared;
                var chunk = (int)Math.Min(ChunkSize, (Math.Max(length, 1) + Alignment - 1) / Alignment * Alignment);
                var first = pool.Rent(chunk);
                var second = pool.Rent(chunk);
                try
                {
                    for (long offset = 0; offset < length; offset += chunk)
                    {
                        ct.ThrowIfCancellationRequested();
                        var want = (int)Math.Min(chunk, length - offset);
                        if (await FillAsync(original, first.Memory[..chunk], offset, want, hop: false, ct).ConfigureAwait(false) != want
                            || await FillAsync(copy, second.Memory[..chunk], offset, want, hop: false, ct).ConfigureAwait(false) != want
                            || !SameOrBlank(first.Memory.Span[..want], second.Memory.Span[..want]))
                        {
                            return false;
                        }
                    }

                    return true;
                }
                finally
                {
                    pool.Return(first);
                    pool.Return(second);
                }
            }
        }
    }

    private static bool SameOrBlank(ReadOnlySpan<byte> source, ReadOnlySpan<byte> copy)
    {
        for (var at = 0; at < copy.Length; at += Alignment)
        {
            var block = copy.Slice(at, Math.Min(Alignment, copy.Length - at));
            if (!block.SequenceEqual(source.Slice(at, block.Length)) && block.ContainsAnyExcept((byte)0))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Hashes a whole file. A file that ends early just hashes what is there (so it will not match). Up to
    /// <see cref="FileCopier.PipelineDepth"/> reads of <see cref="FileCopier.DefaultBufferSizeBytes"/> are in flight at once; they are hashed
    /// in file order.
    /// </summary>
    public static Task<byte[]> HashAsync(IFileSystem fs, string path, bool unbuffered, HashAlgorithmKind kind, CancellationToken ct) =>
        HashAsync(fs, path, unbuffered, kind, BufferPool.Shared, ct);

    /// <summary>As the public overload, renting its buffers from <paramref name="pool"/> (lets tests count them).</summary>
    internal static async Task<byte[]> HashAsync(IFileSystem fs, string path, bool unbuffered, HashAlgorithmKind kind, BufferPool pool, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(pool);
        var reader = fs.OpenRead(path, unbuffered);
        await using (reader.ConfigureAwait(false))
        {
            using var hasher = new StreamingHasher(kind);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var length = reader.Length;
            var reads = new (AlignedBuffer Buffer, int Want, ValueTask<int> Task)[Depth];

            // A file that fits in one chunk takes one buffer of its own size (rounded up) and is read right here, with no hop.
            var chunk = (int)Math.Min(ChunkSize, (Math.Max(length, 1) + Alignment - 1) / Alignment * Alignment);
            var oneChunk = length <= chunk;
            int head = 0, count = 0;
            try
            {
                long next = 0;
                var ended = false;
                while (!ended && (count > 0 || next < length))
                {
                    while (count < Depth && next < length)
                    {
                        var want = (int)Math.Min(ChunkSize, length - next);
                        var buffer = pool.Rent(chunk);
                        var slot = (head + count) % Depth;
                        reads[slot] = (buffer, want, default);
                        count++; // counted before it starts, so the buffer always goes back
#pragma warning disable CA2012 // Kept in a ring and awaited exactly once, in issue order (or drained once on failure).
                        reads[slot].Task = FillAsync(reader, buffer.Memory[..chunk], next, want, hop: !oneChunk, cts.Token);
#pragma warning restore CA2012
                        next += want;
                    }

                    var (held, expected, pending) = reads[head];
                    reads[head] = default;
                    head = (head + 1) % Depth;
                    count--;
                    try
                    {
                        var filled = await pending.ConfigureAwait(false);
                        hasher.Append(held.Memory.Span[..filled]);
                        ended = filled < expected; // the file ended early: what follows is not hashed
                    }
                    finally
                    {
                        pool.Return(held);
                    }
                }

                return hasher.Finish();
            }
            finally
            {
                // Stopped early (failure, cancel or a short file): wait for every read still running before its buffer goes back.
                if (count > 0)
                {
                    await cts.CancelAsync().ConfigureAwait(false);
                    for (; count > 0; count--, head = (head + 1) % Depth)
                    {
#pragma warning disable CA1031 // Abandoned reads: the failure that stopped the hash (if any) is the one reported.
                        try
                        {
                            await reads[head].Task.ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                        }
#pragma warning restore CA1031

                        pool.Return(reads[head].Buffer);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Reads up to <paramref name="want"/> bytes at <paramref name="offset"/> into <paramref name="memory"/> (on the thread pool when
    /// <paramref name="hop"/>); fewer only when the file ends.
    /// </summary>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    private static async ValueTask<int> FillAsync(IReadHandle reader, Memory<byte> memory, long offset, int want, bool hop, CancellationToken ct)
    {
        if (hop && ThreadPoolHop.YieldReachesPool)
        {
            await Task.Yield();
        }
        else if (hop)
        {
            await default(ThreadPoolHop);
        }

        // The whole chunk is asked for, so unbuffered reads stay whole sectors (the end of the file just returns fewer bytes).
        var filled = 0;
        while (filled < want)
        {
            var n = await reader.ReadAsync(memory[filled..], offset + filled, ct).ConfigureAwait(false);
            if (n <= 0)
            {
                break;
            }

            filled += n;
        }

        return Math.Min(filled, want);
    }
}
