using System.Buffers.Binary;
using System.Text;

namespace LecteurWord.DocxCore;

/// <summary>Reads CFB metadata and exposes allowlisted, passive root streams on request.</summary>
internal static class CompoundClassifier
{
    public static string Classify(byte[] bytes, Action check, Action<Func<string, byte[]>>? readWord = null)
    {
        const uint End = 0xfffffffe, Free = 0xffffffff;
        if (bytes.Length < 512) return "invalidCompoundOffice";
        ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
        uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
        int shift = U16(30), major = U16(26);
        if (U16(28) != 0xfffe || !(major == 3 && shift == 9 || major == 4 && shift == 12)) return "invalidCompoundOffice";
        int size = 1 << shift;
        int sectors = bytes.Length / size - 1;
        if (sectors < 1 || bytes.Length % size != 0) return "invalidCompoundOffice";
        int Offset(uint sector) => sector < sectors ? checked(((int)sector + 1) * size) : throw new InvalidDataException("Invalid CFB sector.");
        var fats = new List<uint>();
        for (int i = 0; i < 109; i++) { uint id = U32(76 + i * 4); if (id != Free) fats.Add(id); }
        uint difat = U32(68), difatCount = U32(72);
        var visitedDifat = new HashSet<uint>();
        if (difatCount > sectors) return "invalidCompoundOffice";
        for (int i = 0; i < difatCount; i++)
        {
            check();
            if (!visitedDifat.Add(difat)) return "invalidCompoundOffice";
            int offset = Offset(difat);
            for (int k = 0; k < size / 4 - 1; k++) { uint id = U32(offset + k * 4); if (id != Free) fats.Add(id); }
            if (fats.Count > sectors) return "invalidCompoundOffice";
            difat = U32(offset + size - 4);
        }
        if (fats.Count != U32(44) || fats.Count == 0 || fats.Count > sectors || fats.Distinct().Count() != fats.Count)
            return "invalidCompoundOffice";
        foreach (uint fat in fats) _ = Offset(fat);
        uint Next(uint sector)
        {
            int fatIndex = (int)(sector / (size / 4));
            if (fatIndex >= fats.Count) throw new InvalidDataException("Missing CFB FAT.");
            return U32(Offset(fats[fatIndex]) + (int)(sector % (size / 4)) * 4);
        }
        uint directory = U32(48);
        var visited = new HashSet<uint>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        List<int>? entries = readWord is null ? null : [];
        while (directory != End)
        {
            check();
            if (!visited.Add(directory) || visited.Count > sectors) return "invalidCompoundOffice";
            int offset = Offset(directory);
            for (int i = 0; i < size; i += 128)
            {
                int p = offset + i;
                entries?.Add(p);
                if (bytes[p + 66] != 2) continue; // Stream directory entry only.
                int length = U16(p + 64);
                if (length < 2 || length > 64 || length % 2 != 0 || U16(p + length - 2) != 0)
                    return "invalidCompoundOffice";
                names.Add(Encoding.Unicode.GetString(bytes, p, length - 2));
            }
            directory = Next(directory);
        }
        if (names.Contains("EncryptedPackage") && names.Contains("EncryptionInfo")) return "encryptedOffice";
        if (names.Contains("WordDocument"))
        {
            if (readWord is not null) ReadWordStreams(entries!, readWord);
            return "legacyDoc";
        }
        return "compoundOffice";

        void ReadWordStreams(List<int> slots, Action<Func<string, byte[]>> read)
        {
            if (slots.Count == 0 || bytes[slots[0] + 66] != 5 || U32(56) != 4096)
                throw new InvalidDataException("Invalid CFB root.");
            int root = slots[0];
            var regularUsed = fats.Concat(visitedDifat).Concat(visited).ToHashSet();
            if(regularUsed.Count!=fats.Count+visitedDifat.Count+visited.Count)
                throw new InvalidDataException("Overlapping CFB reserved sectors.");
            var miniUsed=new HashSet<uint>();
            var cache=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            var wordStreams = new Dictionary<string, int>(StringComparer.Ordinal);
            var pending = new Stack<uint>();
            var seen = new HashSet<uint>();
            pending.Push(U32(root + 76)); // Root storage child tree. Embedded storages are not traversed.
            while (pending.TryPop(out uint id))
            {
                if (id == Free) continue;
                if (id == 0 || id >= slots.Count || !seen.Add(id))
                    throw new InvalidDataException("Invalid CFB directory tree.");
                if (seen.Count % 128 == 0) check();
                int entry = slots[(int)id];
                pending.Push(U32(entry + 68));
                pending.Push(U32(entry + 72));
                if (bytes[entry + 66] != 2) continue;
                string name = Encoding.Unicode.GetString(bytes, entry, U16(entry + 64) - 2);
                if (name is "WordDocument" or "0Table" or "1Table" or "Data" or "\u0005SummaryInformation"
                    && !wordStreams.TryAdd(name, entry))
                    throw new InvalidDataException("Duplicate CFB Word stream.");
            }
            byte[]? miniFat = null, miniStream = null;
            read(name =>
            {
                if(cache.TryGetValue(name,out var prior))return prior;
                if (!wordStreams.TryGetValue(name, out int entry))
                {
                    if (name is "Data" or "\u0005SummaryInformation") return [];
                    throw new InvalidDataException("Missing CFB Word stream.");
                }
                int length = Length(entry);
                uint first = U32(entry + 116);
                if (length >= 4096) return cache[name]=Regular(first,length);

                uint miniFatSectors = U32(64);
                if (miniFatSectors > sectors) throw new InvalidDataException("Invalid CFB mini FAT size.");
                miniFat ??= Regular(U32(60), checked((int)miniFatSectors * size));
                miniStream ??= Regular(U32(root + 116), Length(root));
                return cache[name]=Copy(first, length, 64, miniStream,
                    id => id < miniStream.Length / 64 ? (int)id * 64 : throw new InvalidDataException("Invalid CFB mini sector."),
                    id => id < miniFat.Length / 4 ? BinaryPrimitives.ReadUInt32LittleEndian(miniFat.AsSpan((int)id * 4, 4))
                        : throw new InvalidDataException("Invalid CFB mini FAT entry."),miniUsed);
            });

            byte[] Regular(uint start,int length)=>Copy(start,length,size,bytes,Offset,Next,regularUsed);

            int Length(int entry)
            {
                ulong length = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(entry + 120, 8));
                if (length > (ulong)bytes.Length) throw new InvalidDataException("Invalid CFB stream length.");
                return (int)length;
            }
        }

        byte[] Copy(uint first, int length, int unit, byte[] source, Func<uint, int> offset, Func<uint, uint> next,
            HashSet<uint> used)
        {
            var result = new byte[length];
            uint sector = first;
            for (int position = 0; position < length; position += unit)
            {
                if ((position / unit) % 128 == 0) check();
                if(!used.Add(sector))throw new InvalidDataException("Overlapping or cyclic CFB stream chain.");
                int count = Math.Min(unit, length - position);
                source.AsSpan(offset(sector), count).CopyTo(result.AsSpan(position));
                sector = next(sector);
            }
            // A cycle or a chain longer than the declared stream cannot terminate here.
            if (sector != End && (length != 0 || sector != Free))
                throw new InvalidDataException("Invalid CFB stream chain.");
            return result;
        }
    }
}
