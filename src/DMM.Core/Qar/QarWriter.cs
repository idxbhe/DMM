// QAR writer: raw reuse, parallel encode, read-back check
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using DMM.Core.Hashing;

namespace DMM.Core.Qar;

public abstract record QarSource;

/// <summary>Copy an existing entry unchanged (header and stored data).</summary>
public sealed record RawQarSource(QarArchive Archive, QarEntryInfo Entry) : QarSource;

/// <summary>Encode file content held in memory.</summary>
public sealed record BytesQarSource(byte[] Content, bool Compress, UInt128? Md5 = null) : QarSource;

/// <summary>Encode a file read from Open (a file on disk or an entry of a mod package). Md5 of the content is computed when not given.</summary>
public sealed record FileQarSource(Func<Stream> Open, long Length, bool Compress, UInt128? Md5 = null) : QarSource
{
    public static FileQarSource OnDisk(string path, bool compress) => new(() => File.OpenRead(path), new FileInfo(path).Length, compress);
}

/// <summary>Decode an entry of another archive and encode it again (GzsTool extract then repack).</summary>
public sealed record DecodedQarSource(QarArchive Archive, QarEntryInfo Entry, bool Compress) : QarSource;

public sealed record QarWriteItem(ulong Hash, string Name, QarSource Source);

public sealed record QarWriteResult(int Reused, int Encoded, long Length, UInt128? FileMd5 = null);

/// <summary>
/// Output layout matches GzsTool.Core QarFile.Write: 32 byte header, section table, entries aligned to the block size,
/// unknown table empty. Entries are encoded like GzsTool QarEntry.Write (MD5 of the content before compression,
/// zlib for compressed entries, Decrypt1 cipher keyed by the low hash dword). Lua entries are written unencrypted, as GzsTool does.
/// </summary>
public static class QarWriter
{
    private const int CopyBufferSize = 1 << 20;
    private const long BatchBytes = 128L << 20;
    private const int BatchItems = 512;
    private const long BufferedFileLimit = 16L << 20;

    public static QarWriteResult Write(string outputPath, uint flags, IReadOnlyList<QarWriteItem> items, bool verify = true)
    {
        var seen = new HashSet<ulong>(items.Count);
        foreach (QarWriteItem item in items)
            if (!seen.Add(item.Hash))
                throw new InvalidOperationException($"Duplicate QAR hash {item.Hash:x16} ({item.Name}) in write list");

        int shift = QarCipher.BlockShift(flags);
        int alignment = 1 << shift;
        long dataStart = Align(QarCipher.HeaderSize + 8L * items.Count, alignment);
        var sections = new ulong[items.Count];
        bool allExact = TryPlanExactLayout(outputPath, items, shift, alignment, dataStart, sections, out long plannedEnd);
        int reused = 0, encoded = 0;
        var encodedChecks = new List<(int Index, UInt128 Md5)>();
        UInt128? fileMd5 = null;

        var streamOptions = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            BufferSize = CopyBufferSize,
            PreallocationSize = allExact ? plannedEnd : EstimateMinimumLength(items, alignment, dataStart),
        };

        using (var output = new FileStream(outputPath, streamOptions))
        using (IncrementalHash? fileHash = allExact ? IncrementalHash.CreateHash(HashAlgorithmName.MD5) : null)
        {
            if (allExact)
            {
                WriteHeaderAndSections(output, fileHash, flags, items.Count, plannedEnd, dataStart, shift, sections);
                WriteZeros(output, fileHash, (int)(dataStart - (QarCipher.HeaderSize + 8L * items.Count)));
            }
            else
            {
                output.SetLength(dataStart);
                output.Position = dataStart;
            }

            byte[] buffer = new byte[CopyBufferSize];
            int batchStart = 0;
            int batchEnd = batchStart < items.Count ? NextBatchEnd(items, batchStart) : 0;
            Task<PreparedEntry?[]>? currentTask = batchStart < batchEnd ? StartBatch(items, batchStart, batchEnd) : null;
            Task<PreparedEntry?[]>? nextTask = null;

            try
            {
                while (currentTask != null)
                {
                    PreparedEntry?[] prepared;
                    try
                    {
                        prepared = currentTask.GetAwaiter().GetResult();
                    }
                    catch (AggregateException e)
                    {
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.Flatten().InnerExceptions[0]).Throw();
                        throw;
                    }
                    currentTask = null;

                    int nextStart = batchEnd;
                    int nextEnd = nextStart < items.Count ? NextBatchEnd(items, nextStart) : nextStart;
                    if (nextStart < nextEnd)
                        nextTask = StartBatch(items, nextStart, nextEnd);

                    for (int i = batchStart; i < batchEnd; i++)
                    {
                        QarWriteItem item = items[i];
                        PreparedEntry? entry = prepared[i - batchStart];
                        if (item.Source is RawQarSource raw)
                        {
                            int runEnd = i + 1;
                            QarEntryInfo last = raw.Entry;
                            long expectedNextOffset = last.Offset + Align(last.RawLength, alignment);
                            if (raw.Archive.BlockShift == shift)
                            {
                                while (runEnd < batchEnd && items[runEnd].Source is RawQarSource nextRaw
                                    && nextRaw.Archive == raw.Archive && nextRaw.Entry.Offset == expectedNextOffset)
                                {
                                    last = nextRaw.Entry;
                                    expectedNextOffset = last.Offset + Align(last.RawLength, alignment);
                                    runEnd++;
                                }
                            }

                            long runStartOut = output.Position;
                            for (int k = i; k < runEnd; k++)
                            {
                                var kRaw = (RawQarSource)items[k].Source;
                                long entryOut = runStartOut + (kRaw.Entry.Offset - raw.Entry.Offset);
                                if (!allExact)
                                {
                                    if (entryOut >> shift > 0xFFFFFF)
                                        throw new InvalidOperationException($"{outputPath}: archive is too large for the QAR section table");
                                    sections[k] = SectionEntry(entryOut, shift, items[k].Hash);
                                }
                                prepared[k - batchStart] = null;
                            }

                            long runBytes = last.Offset + last.RawLength - raw.Entry.Offset;
                            raw.Archive.CopyRange(raw.Entry.Offset, runBytes, output, buffer, fileHash);
                            PadTo(output, fileHash, alignment);
                            reused += runEnd - i;
                            i = runEnd - 1;
                            continue;
                        }

                        if (!allExact)
                        {
                            if (output.Position >> shift > 0xFFFFFF)
                                throw new InvalidOperationException($"{outputPath}: archive is too large for the QAR section table");
                            sections[i] = SectionEntry(output.Position, shift, item.Hash);
                        }

                        if (item.Source is FileQarSource file && entry!.Raw == null)
                        {
                            WriteStreamedFile(output, fileHash, item, file, entry.Md5, buffer);
                            encoded++;
                        }
                        else
                        {
                            ReadOnlySpan<byte> rawSpan = entry!.Raw!.AsSpan(0, entry.RawLength);
                            fileHash?.AppendData(rawSpan);
                            output.Write(rawSpan);
                            if (entry.Compressed || item.Source is DecodedQarSource)
                                encodedChecks.Add((i, entry.Md5));
                            encoded++;
                        }
                        prepared[i - batchStart] = null;
                        PadTo(output, fileHash, alignment);
                    }

                    batchStart = nextStart;
                    batchEnd = nextEnd;
                    currentTask = nextTask;
                    nextTask = null;
                }
            }
            finally
            {
                // wait for any in-flight batch so callers can safely dispose shared archive/zip handles
                WaitQuietly(currentTask);
                WaitQuietly(nextTask);
            }

            long dataEnd = output.Position;
            if (!allExact)
            {
                if (dataEnd >> shift > uint.MaxValue)
                    throw new InvalidOperationException($"{outputPath}: archive end does not fit the header");
                output.Position = 0;
                WriteHeaderAndSections(output, null, flags, items.Count, dataEnd, dataStart, shift, sections);
            }
            else if (dataEnd != plannedEnd)
            {
                throw new InvalidOperationException($"{outputPath}: written size {dataEnd} did not match planned size {plannedEnd}");
            }
            output.Flush(flushToDisk: true);
            if (fileHash != null)
                fileMd5 = Md5Key.From(fileHash.GetHashAndReset());
        }

        long length = new FileInfo(outputPath).Length;
        if (verify)
            Verify(outputPath, flags, items, encodedChecks);
        return new QarWriteResult(reused, encoded, length, fileMd5);
    }

    private sealed class PreparedEntry
    {
        public byte[]? Raw;
        public int RawLength;
        public UInt128 Md5;
        public bool Compressed;
    }

    private static Task<PreparedEntry?[]> StartBatch(IReadOnlyList<QarWriteItem> items, int start, int end)
    {
        bool hasWork = false;
        for (int i = start; i < end; i++)
        {
            if (items[i].Source is not RawQarSource)
            {
                hasWork = true;
                break;
            }
        }
        if (!hasWork)
            return Task.FromResult(new PreparedEntry?[end - start]);

        return Task.Run(() =>
        {
            var prepared = new PreparedEntry?[end - start];
            Parallel.For(start, end, i => prepared[i - start] = Prepare(items[i]));
            return prepared;
        });
    }

    private static void WaitQuietly(Task? task)
    {
        if (task == null)
            return;
        try { task.GetAwaiter().GetResult(); }
        catch { }
    }

    private static bool TryPlanExactLayout(string outputPath, IReadOnlyList<QarWriteItem> items, int shift, int alignment, long dataStart, ulong[] sections, out long dataEnd)
    {
        long position = dataStart;
        for (int i = 0; i < items.Count; i++)
        {
            long rawLength;
            switch (items[i].Source)
            {
                case RawQarSource raw:
                    rawLength = raw.Entry.RawLength;
                    break;
                case BytesQarSource { Compress: false } bytes:
                    rawLength = QarCipher.EntryHeaderSize + (long)bytes.Content.Length;
                    break;
                case FileQarSource { Compress: false } file:
                    if (file.Length > uint.MaxValue)
                        throw new InvalidOperationException($"{items[i].Name}: too large for a QAR entry");
                    rawLength = QarCipher.EntryHeaderSize + file.Length;
                    break;
                default:
                    dataEnd = 0;
                    return false;
            }
            if (position >> shift > 0xFFFFFF)
                throw new InvalidOperationException($"{outputPath}: archive is too large for the QAR section table");
            sections[i] = SectionEntry(position, shift, items[i].Hash);
            position = Align(position + rawLength, alignment);
        }
        if (position >> shift > uint.MaxValue)
            throw new InvalidOperationException($"{outputPath}: archive end does not fit the header");
        dataEnd = position;
        return true;
    }

    private static long EstimateMinimumLength(IReadOnlyList<QarWriteItem> items, int alignment, long dataStart)
    {
        long total = dataStart;
        foreach (QarWriteItem item in items)
        {
            long known = item.Source switch
            {
                RawQarSource raw => raw.Entry.RawLength,
                BytesQarSource { Compress: false } bytes => QarCipher.EntryHeaderSize + (long)bytes.Content.Length,
                FileQarSource { Compress: false } file => QarCipher.EntryHeaderSize + file.Length,
                DecodedQarSource { Compress: false } decoded => QarCipher.EntryHeaderSize + (long)decoded.Entry.UncompressedSize,
                _ => QarCipher.EntryHeaderSize,
            };
            total = Align(total + known, alignment);
        }
        return total;
    }

    private static ulong SectionEntry(long position, int shift, ulong hash) =>
        ((ulong)(position >> shift) << 40) | ((hash & 0xFF) << 32) | ((hash >> 32) & 0xFFFFFFFFFF);

    private static void WriteHeaderAndSections(FileStream output, IncrementalHash? hash, uint flags, int count, long dataEnd, long dataStart, int shift, ulong[] sections)
    {
        Span<byte> header = stackalloc byte[QarCipher.HeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, QarCipher.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], flags ^ QarCipher.Mask1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)count ^ QarCipher.Mask2);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], QarCipher.Mask3); // unknown table count 0
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], (uint)(dataEnd >> shift) ^ QarCipher.Mask4);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)dataStart ^ QarCipher.Mask1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..], 1 ^ QarCipher.Mask1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..], 0 ^ QarCipher.Mask2);
        hash?.AppendData(header);
        output.Write(header);

        byte[] sectionBytes = new byte[8 * count];
        for (int i = 0; i < sections.Length; i++)
            BinaryPrimitives.WriteUInt64LittleEndian(sectionBytes.AsSpan(i * 8), sections[i]);
        QarCipher.CryptSections(sectionBytes);
        hash?.AppendData(sectionBytes);
        output.Write(sectionBytes);
    }

    private static int NextBatchEnd(IReadOnlyList<QarWriteItem> items, int start)
    {
        long bytes = 0;
        int end = start;
        while (end < items.Count && end - start < BatchItems && bytes < BatchBytes)
        {
            bytes += items[end].Source switch
            {
                BytesQarSource b => b.Content.Length,
                FileQarSource { Compress: true } f => f.Length,
                FileQarSource { Compress: false, Length: <= BufferedFileLimit } f => f.Length,
                DecodedQarSource d => Math.Max(d.Entry.StoredSize, d.Entry.UncompressedSize),
                _ => 0,
            };
            end++;
        }
        return end;
    }

    private static PreparedEntry? Prepare(QarWriteItem item)
    {
        switch (item.Source)
        {
            case RawQarSource:
                return null;
            case BytesQarSource bytes:
                return Encode(item.Hash, bytes.Content, bytes.Compress, bytes.Md5);
            case DecodedQarSource decoded:
                return Encode(item.Hash, decoded.Archive.ReadContent(decoded.Entry), decoded.Compress);
            case FileQarSource { Compress: true } file:
            {
                byte[] content = new byte[file.Length];
                using (Stream input = file.Open())
                {
                    input.ReadExactly(content);
                    if (input.ReadByte() != -1)
                        throw new IOException($"{item.Name} changed since its size was recorded");
                }
                UInt128 actual = Md5Key.Of(content);
                if (file.Md5 is { } expected && actual != expected)
                    throw new IOException($"{item.Name} changed since its MD5 was recorded");
                return Encode(item.Hash, content, true, actual);
            }
            case FileQarSource { Length: <= BufferedFileLimit } file:
            {
                int length = (int)file.Length;
                byte[] raw = new byte[QarCipher.EntryHeaderSize + length];
                Span<byte> payload = raw.AsSpan(QarCipher.EntryHeaderSize, length);
                using (Stream input = file.Open())
                {
                    input.ReadExactly(payload);
                    if (input.ReadByte() != -1)
                        throw new IOException($"{item.Name} changed since its size was recorded");
                }
                UInt128 actual = Md5Key.Of(payload);
                if (file.Md5 is { } expected && actual != expected)
                    throw new IOException($"{item.Name} changed since its MD5 was recorded");
                WriteEntryHeader(raw, item.Hash, (uint)length, (uint)length, actual);
                QarCipher.CryptData(payload, (uint)(item.Hash & 0xFFFFFFFF));
                return new PreparedEntry { Raw = raw, RawLength = raw.Length, Md5 = actual, Compressed = false };
            }
            case FileQarSource file:
                if (file.Md5 is { } known)
                    return new PreparedEntry { Md5 = known };
                using (Stream input = file.Open())
                    return new PreparedEntry { Md5 = Md5Key.From(MD5.HashData(input)) };
            default:
                throw new InvalidOperationException($"Unknown QAR source {item.Source.GetType().Name}");
        }
    }

    private static PreparedEntry Encode(ulong hash, byte[] content, bool compress, UInt128? knownMd5 = null)
    {
        UInt128 md5 = knownMd5 ?? Md5Key.Of(content);
        uint hashLow = (uint)(hash & 0xFFFFFFFF);
        if (!compress)
        {
            byte[] raw = new byte[QarCipher.EntryHeaderSize + content.Length];
            WriteEntryHeader(raw, hash, (uint)content.Length, (uint)content.Length, md5);
            content.CopyTo(raw, QarCipher.EntryHeaderSize);
            QarCipher.CryptData(raw.AsSpan(QarCipher.EntryHeaderSize), hashLow);
            return new PreparedEntry { Raw = raw, RawLength = raw.Length, Md5 = md5, Compressed = false };
        }

        using var output = new MemoryStream(QarCipher.EntryHeaderSize + content.Length / 2 + 64);
        output.SetLength(QarCipher.EntryHeaderSize);
        output.Position = QarCipher.EntryHeaderSize;
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(content);
        int totalLength = (int)output.Length;
        int storedLength = totalLength - QarCipher.EntryHeaderSize;
        byte[] compressedRaw = output.TryGetBuffer(out ArraySegment<byte> segment) && segment.Offset == 0
            ? segment.Array!
            : output.ToArray();
        WriteEntryHeader(compressedRaw, hash, (uint)storedLength, (uint)content.Length, md5);
        QarCipher.CryptData(compressedRaw.AsSpan(QarCipher.EntryHeaderSize, storedLength), hashLow);
        return new PreparedEntry { Raw = compressedRaw, RawLength = totalLength, Md5 = md5, Compressed = true };
    }

    private static void WriteEntryHeader(Span<byte> h, ulong hash, uint storedSize, uint uncompressedSize, UInt128 md5)
    {
        Span<byte> md5Bytes = stackalloc byte[16];
        Md5Key.Write(md5, md5Bytes);
        BinaryPrimitives.WriteUInt64LittleEndian(h, hash ^ QarCipher.HashMask);
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], storedSize ^ QarCipher.Mask2);
        BinaryPrimitives.WriteUInt32LittleEndian(h[12..], uncompressedSize ^ QarCipher.Mask3);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], BinaryPrimitives.ReadUInt32LittleEndian(md5Bytes) ^ QarCipher.Mask4);
        BinaryPrimitives.WriteUInt32LittleEndian(h[20..], BinaryPrimitives.ReadUInt32LittleEndian(md5Bytes[4..]) ^ QarCipher.Mask1);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], BinaryPrimitives.ReadUInt32LittleEndian(md5Bytes[8..]) ^ QarCipher.Mask1);
        BinaryPrimitives.WriteUInt32LittleEndian(h[28..], BinaryPrimitives.ReadUInt32LittleEndian(md5Bytes[12..]) ^ QarCipher.Mask2);
    }

    private static void WriteStreamedFile(FileStream output, IncrementalHash? fileHash, QarWriteItem item, FileQarSource file, UInt128 md5, byte[] buffer)
    {
        ulong hash = item.Hash;
        string path = item.Name;
        using Stream input = file.Open();
        long size = file.Length;
        if (size > uint.MaxValue)
            throw new InvalidOperationException($"{path}: too large for a QAR entry");

        Span<byte> header = stackalloc byte[QarCipher.EntryHeaderSize];
        WriteEntryHeader(header, hash, (uint)size, (uint)size, md5);
        fileHash?.AppendData(header);
        output.Write(header);

        using var check = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        uint hashLow = (uint)(hash & 0xFFFFFFFF);
        long offset = 0;
        int read;
        while ((read = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)) > 0)
        {
            Span<byte> chunk = buffer.AsSpan(0, read);
            check.AppendData(chunk);
            QarCipher.CryptData(chunk, hashLow, offset);
            fileHash?.AppendData(chunk);
            output.Write(chunk);
            offset += read;
        }
        if (offset != size || Md5Key.From(check.GetHashAndReset()) != md5)
            throw new IOException($"{path} changed while it was being written to the archive");
    }

    private static void Verify(string path, uint flags, IReadOnlyList<QarWriteItem> items, List<(int Index, UInt128 Md5)> encodedChecks)
    {
        using QarArchive archive = QarArchive.Open(path);
        if (archive.Flags != flags || archive.Entries.Count != items.Count)
            throw new InvalidDataException($"{path}: read-back found {archive.Entries.Count} entries with flags {archive.Flags}, expected {items.Count} with flags {flags}");
        if (archive.Length % (1 << archive.BlockShift) != 0)
            throw new InvalidDataException($"{path}: length is not a multiple of the block size");
        for (int i = 0; i < items.Count; i++)
            if (archive.Entries[i].Hash != items[i].Hash)
                throw new InvalidDataException($"{path}: entry {i} has hash {archive.Entries[i].Hash:x16}, expected {items[i].Hash:x16} ({items[i].Name})");

        try
        {
            Parallel.ForEach(encodedChecks, check =>
            {
                QarEntryInfo entry = archive.Entries[check.Index];
                if (Md5Key.Of(archive.ReadContent(entry)) != check.Md5)
                    throw new InvalidDataException($"{path}: {items[check.Index].Name} does not decode to the content that was written");
            });
        }
        catch (AggregateException e)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.Flatten().InnerExceptions[0]).Throw();
        }
    }

    private static long Align(long value, int alignment) => (value + alignment - 1) / alignment * alignment;

    private static void PadTo(Stream output, IncrementalHash? hash, int alignment)
    {
        long remainder = output.Position % alignment;
        if (remainder > 0)
            WriteZeros(output, hash, (int)(alignment - remainder));
    }

    private static void WriteZeros(Stream output, IncrementalHash? hash, int count)
    {
        if (count <= 0)
            return;
        Span<byte> zeros = stackalloc byte[count];
        zeros.Clear();
        hash?.AppendData(zeros);
        output.Write(zeros);
    }
}
