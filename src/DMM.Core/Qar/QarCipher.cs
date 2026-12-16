// QAR header masks and section, entry and lua ciphers
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace DMM.Core.Qar;

// Ciphers from GzsTool.Core Qar/QarFile.cs (DecryptSectionList) and Qar/QarEntry.cs (Decrypt1, Decrypt2).
// Retail 1.0.15.4 decrypts entry data relative to the entry start (0x14005a620), so stored entries are position independent.
public static class QarCipher
{
    public const uint Magic = 0x52415153; // SQAR
    public const uint Mask1 = 0x41441043;
    public const uint Mask2 = 0x11C22050;
    public const uint Mask3 = 0xD05608C3;
    public const uint Mask4 = 0x532C7319;
    public const ulong HashMask = 0x4144104341441043;
    public const int HeaderSize = 32;
    public const int EntryHeaderSize = 32;

    private static readonly uint[] SectionKeys = [0x41441043, 0x11C22050, 0xD05608C3, 0x532C7319];
    private static readonly uint[] DataKeys = [0xBB8ADEDB, 0x65229958, 0x08453206, 0x88121302, 0x4C344955, 0x2C02F10C, 0x4887F823, 0xF3818583];
    // ((hashLow + (block * 8) / 11) % 4) repeats every 11 blocks (88 bytes); 5 repeats allow 352-byte runs from any start in 0..87
    private const int KeyPeriod = 88;
    private static readonly byte[][] KeyTables = BuildKeyTables();

    private static byte[][] BuildKeyTables()
    {
        var tables = new byte[4][];
        for (int phase = 0; phase < 4; phase++)
        {
            var table = new byte[KeyPeriod * 5];
            for (int block = 0; block < 11 * 5; block++)
            {
                int index = 2 * ((phase + (block * 8) / 11) & 3);
                BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(block * 8), DataKeys[index]);
                BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(block * 8 + 4), DataKeys[index + 1]);
            }
            tables[phase] = table;
        }
        return tables;
    }

    public static int BlockShift(uint flags) => (flags & 0x800) != 0 ? 12 : 10;

    /// <summary>Section table cipher. Applying it twice restores the input.</summary>
    public static void CryptSections(Span<byte> sections)
    {
        int count = sections.Length / 8;
        for (int i = 0; i < count; i++)
        {
            int lowOffset = i * 8;
            int highOffset = lowOffset + 4;
            Span<byte> low = sections.Slice(lowOffset, 4);
            Span<byte> high = sections.Slice(highOffset, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(low, BinaryPrimitives.ReadUInt32LittleEndian(low) ^ SectionKeys[(i + lowOffset / 5) % 4]);
            BinaryPrimitives.WriteUInt32LittleEndian(high, BinaryPrimitives.ReadUInt32LittleEndian(high) ^ SectionKeys[(i + highOffset / 5) % 4]);
        }
    }

    /// <summary>
    /// Entry data cipher (GzsTool Decrypt1). <paramref name="startOffset"/> is the position of <paramref name="data"/>
    /// inside the entry's stored data and must be a multiple of 8 unless it is the final chunk. Applying it twice restores the input.
    /// </summary>
    public static void CryptData(Span<byte> data, uint hashLow, long startOffset = 0)
    {
        int length = data.Length;
        if (length == 0)
            return;

        byte[] table = KeyTables[hashLow & 3];
        int keyPos = (int)(startOffset % KeyPeriod);
        int offset = 0;
        ref byte dst = ref MemoryMarshal.GetReference(data);
        ref byte key = ref MemoryMarshal.GetArrayDataReference(table);

        if (Vector256.IsHardwareAccelerated)
        {
            while (length - offset >= 352)
            {
                ref byte d = ref Unsafe.Add(ref dst, offset);
                ref byte k = ref Unsafe.Add(ref key, keyPos);
                for (int chunk = 0; chunk < 352; chunk += 32)
                    (Vector256.LoadUnsafe(ref d, (nuint)chunk) ^ Vector256.LoadUnsafe(ref k, (nuint)chunk)).StoreUnsafe(ref d, (nuint)chunk);
                offset += 352;
            }
            while (length - offset >= 32)
            {
                (Vector256.LoadUnsafe(ref dst, (nuint)offset) ^ Vector256.LoadUnsafe(ref key, (nuint)keyPos)).StoreUnsafe(ref dst, (nuint)offset);
                offset += 32;
                keyPos += 32;
                if (keyPos >= KeyPeriod)
                    keyPos -= KeyPeriod;
            }
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            while (length - offset >= 16)
            {
                (Vector128.LoadUnsafe(ref dst, (nuint)offset) ^ Vector128.LoadUnsafe(ref key, (nuint)keyPos)).StoreUnsafe(ref dst, (nuint)offset);
                offset += 16;
                keyPos += 16;
                if (keyPos >= KeyPeriod)
                    keyPos -= KeyPeriod;
            }
        }

        while (length - offset >= 8)
        {
            ulong value = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref dst, offset))
                ^ Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref key, keyPos));
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref dst, offset), value);
            offset += 8;
            keyPos += 8;
            if (keyPos >= KeyPeriod)
                keyPos -= KeyPeriod;
        }

        while (offset < length)
        {
            Unsafe.Add(ref dst, offset) ^= Unsafe.Add(ref key, keyPos);
            offset++;
            keyPos++;
            if (keyPos == KeyPeriod)
                keyPos = 0;
        }
    }

    /// <summary>Lua payload cipher (GzsTool Decrypt2). Whole 4-byte words only; trailing bytes are left as they are.</summary>
    public static void DecryptKeyed(Span<byte> data, uint key)
    {
        uint currentKey = key | ((key ^ 25974) << 16);
        uint step = 278 * key;
        Span<uint> words = MemoryMarshal.Cast<byte, uint>(data[..(data.Length / 4 * 4)]);
        for (int i = 0; i < words.Length; i++)
        {
            words[i] ^= currentKey;
            currentKey = step + 48828125 * currentKey;
        }
    }
}
