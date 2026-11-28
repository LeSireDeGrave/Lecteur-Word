using System.Buffers.Binary;
using System.Text;

namespace LecteurWord.DocxCore;

/// <summary>Projects unencrypted Word binary documents to the reader’s passive document model.</summary>
internal static partial class LegacyDoc
{
    internal const string GeometryMarker="LecteurWord.DocumentedDrawingBox";
    internal sealed class Refused(string code) : Exception(code);
    const int MaxCharacters = 500_000;
    const int MaxStructure = 12_000;
    const ushort UseTableOne = 0x0200;
    const ushort Encrypted = 0x0100, Obfuscated = 0x8000;
    // [MS-DOC] FcCompressed byte exceptions for 0x80–0x9F.
    const string CompressedExceptions = "\u0080\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008D\u008E\u008F\u0090‘’“”•–—˜™š›œ\u009D\u009EŸ";

    internal sealed record Source(string Text, int BodyLength, Piece[] Pieces, byte[][] PieceProperties,
        byte[] Word, byte[] Table, Func<string,byte[]> Streams)
    {
        internal ReadOnlySpan<byte> Pair(int index)
        {
            if (index >= U16(Word.AsSpan(152))) return [];
            var entry=Word.AsSpan(154+index*8,8);
            int size=I32(entry[4..]);
            return size==0 ? [] : Slice(Table,I32(entry),size);
        }
        internal ReadOnlySpan<byte> Tail(int index)
        {
            if(Pair(index).IsEmpty)return [];
            int at=I32(Word.AsSpan(154+index*8,4));
            return Table.AsSpan(at);
        }
    }

    internal sealed record Piece(int Start,int End,int FileStart,int Stride,ushort Modification);

    internal static Source Read(Func<string, byte[]> stream, Action check)
    {
        var wordBytes=stream("WordDocument");
        var word = wordBytes.AsSpan();
        // [MS-DOC] FIB, FibRgLw97.ccpText, and FibRgFcLcb97.fcClx/lcbClx.
        const int clxPair = 154 + 33 * 8;
        if (word.Length < clxPair + 8 || U16(word) != 0xa5ec ||
            U16(word[2..]) is not (0x00c1 or 0x00d9 or 0x0101 or 0x010c or 0x0112) ||
            U16(word[32..]) != 14 || U16(word[62..]) != 22 || U16(word[152..]) < 34)
            throw new Refused("DOC_BINARY_UNSUPPORTED");
        ushort flags = U16(word[10..]);
        if ((flags & (Encrypted | Obfuscated)) != 0) throw new Refused("DOC_BINARY_ENCRYPTED");
        if ((flags & 3) != 0) throw new Refused("DOC_BINARY_UNSUPPORTED"); // Template or glossary mode.
        int bytesUsed = I32(word[64..]);
        int bodyLength=I32(word[76..]);
        if (bytesUsed < clxPair + 8 || bytesUsed > word.Length || bodyLength < 0) throw Invalid();
        if (bodyLength > MaxCharacters) throw new Refused("DOC_BINARY_LIMIT");
        int characters=bodyLength;
        foreach(int offset in new[]{80,84,92,96,100,104})
        {
            int count=I32(word[offset..]);
            if(count<0||count>MaxCharacters) throw Invalid();
            characters+=count;
        }
        if (characters > MaxCharacters) throw new Refused("DOC_BINARY_LIMIT");
        word = word[..bytesUsed];
        var table = stream((flags & UseTableOne) == 0 ? "0Table" : "1Table");
        var clx = Slice(table, I32(word[clxPair..]), I32(word[(clxPair + 4)..]));
        var groups=new List<byte[]>();
        while (clx.Length >= 3 && clx[0] == 1)
        {
            if(groups.Count>=MaxStructure)throw new Refused("DOC_BINARY_LIMIT");
            if(groups.Count%128==0)check();
            var group=Slice(clx,3,U16(clx[1..]));
            groups.Add(group.ToArray());
            clx=clx[(3+group.Length)..];
        }
        if (clx.Length < 5 || clx[0] != 2 || I32(clx[1..]) != clx.Length - 5) throw Invalid();
        var plc = clx[5..];
        if (plc.Length < 4 || (plc.Length - 4) % 12 != 0 || I32(plc) != 0) throw Invalid();
        int pieces = (plc.Length - 4) / 12;
        if (pieces > MaxStructure) throw new Refused("DOC_BINARY_LIMIT");
        if (I32(plc[(pieces * 4)..]) < characters) throw Invalid();
        var text = new StringBuilder(characters);
        var offsets = new List<Piece>();
        for (int i = 0; i < pieces && text.Length < characters; i++)
        {
            if (i % 128 == 0) check();
            int from = I32(plc[(i * 4)..]);
            int to = I32(plc[((i + 1) * 4)..]);
            if (from != text.Length || to <= from) throw Invalid();
            var pcd = plc[((pieces + 1) * 4 + i * 8)..];
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(pcd[2..]);
            bool compressed = (encoded & 0x4000_0000) != 0;
            int offset = (int)(encoded & 0x3fff_ffff);
            if ((encoded & 0x8000_0000) != 0 || (compressed && (offset & 1) != 0)) throw Invalid();
            int count = Math.Min(to, characters) - from;
            offsets.Add(new(from,from+count,compressed?offset/2:offset,compressed?1:2,U16(pcd[6..])));
            if (compressed)
                foreach (byte value in Slice(word, offset / 2, count))
                    text.Append(value is >= 0x80 and < 0xa0 ? CompressedExceptions[value - 0x80] : (char)value);
            else
            {
                // Preserve the code units across pieces, including a pair split at a piece boundary.
                var piece = Slice(word, offset, count * 2);
                for (int j = 0; j < piece.Length; j += 2) text.Append((char)U16(piece[j..]));
            }
        }
        if (text.Length != characters) throw Invalid();
        return new(text.ToString(),bodyLength,offsets.ToArray(),groups.ToArray(),wordBytes,table,stream);
    }

    static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
    static int I32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes);
    static Refused Invalid() => new("DOC_BINARY_INVALID");
    static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> bytes, int offset, int count) =>
        offset < 0 || count < 0 || offset > bytes.Length || count > bytes.Length - offset
            ? throw Invalid() : bytes.Slice(offset, count);
}
