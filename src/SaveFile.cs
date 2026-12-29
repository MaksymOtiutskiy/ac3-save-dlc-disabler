using System;
using System.Collections.Generic;
using System.IO;

namespace Ac3SaveDlcDisabler
{
    public class SaveException : Exception
    {
        public SaveException(string message) : base(message) { }
    }

    /// <summary>Description block of an Assassin's Creed III (2012, PC) save.</summary>
    public class SaveFile
    {
        public const int FileHeader = 0x228;   // plain Ubisoft Connect header, left untouched
        public const int KnownAt = 24;
        public const int ChunkAt = 40;         // compressed size, size, checksum
        public const int DataAt = 52;
        const int ValueOffset = 13;
        const int MaxBlock = 0x8000;

        // These payload bytes are always the same and cover every position of
        // the 16-byte XOR key, so the key can be read from the file itself.
        public static readonly byte[] Known =
        {
            0x33, 0xAA, 0xFB, 0x57, 0x99, 0xFA, 0x04, 0x10,
            0x01, 0x00, 0x00, 0x00, 0x80, 0x00, 0x00, 0x01
        };
        public static readonly byte[] FieldDlc = { 0x6B, 0x1F, 0xC7, 0xF5 };
        public static readonly byte[] FieldPercent = { 0x2B, 0x13, 0xF5, 0x28 };
        public static readonly byte[] FieldSeconds = { 0x32, 0xC4, 0x76, 0xEB };
        public static readonly byte[] FieldDate = { 0x1B, 0x19, 0x00, 0x8C };

        public byte[] Raw { get; private set; }
        byte[] key, packed, info;

        public SaveFile(byte[] raw)
        {
            Raw = raw;
            if (raw.Length < FileHeader + DataAt) throw new SaveException("file is too short");
            key = new byte[16];
            for (int i = 0; i < Known.Length; i++)
                key[(KnownAt + i) % 16] = (byte)(raw[FileHeader + KnownAt + i] ^ Known[i]);

            byte[] head = Decode(DataAt);
            uint packedSize = BitConverter.ToUInt32(head, ChunkAt);
            uint size = BitConverter.ToUInt32(head, ChunkAt + 4);
            if (packedSize == 0 || packedSize > MaxBlock || size > MaxBlock
                || packedSize > raw.Length - FileHeader - DataAt)
                throw new SaveException("not an Assassin's Creed III save");
            packed = Slice(Decode(DataAt + (int)packedSize), DataAt, (int)packedSize);
            if (Checksum(packed) != BitConverter.ToUInt32(head, ChunkAt + 8))
                throw new SaveException("checksum mismatch: not an Assassin's Creed III save, or damaged");
            info = packedSize == size ? packed : Lzo.Decompress(packed, MaxBlock);
            if (info.Length != size) throw new SaveException("unexpected block size");
            Position(FieldDlc);
        }

        public uint DlcMask { get { return Field(FieldDlc); } }
        public uint Percent { get { return Field(FieldPercent); } }
        public uint Seconds { get { return Field(FieldSeconds); } }

        public DateTime Date
        {
            get { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Field(FieldDate)).ToLocalTime(); }
        }

        public List<int> Dlcs
        {
            get
            {
                var list = new List<int>();
                for (int bit = 0; bit < 32; bit++)
                    if ((DlcMask >> bit & 1) != 0) list.Add(bit + 1);
                return list;
            }
        }

        /// <summary>New file contents that no longer list the given DLC numbers.</summary>
        public byte[] Without(IEnumerable<int> numbers)
        {
            uint mask = DlcMask;
            foreach (int number in numbers) mask &= ~(1u << (number - 1));
            var want = (byte[])info.Clone();
            BitConverter.GetBytes(mask).CopyTo(want, Position(FieldDlc));
            byte[] repacked = Repack(want);

            byte[] block = Decode(DataAt + repacked.Length);
            BitConverter.GetBytes(Checksum(repacked)).CopyTo(block, ChunkAt + 8);
            repacked.CopyTo(block, DataAt);
            var result = (byte[])Raw.Clone();
            for (int i = 0; i < block.Length; i++)
                result[FileHeader + i] = (byte)(block[i] ^ key[i % 16]);

            var check = new SaveFile(result);
            if (!Same(check.info, want)) throw new SaveException("self-check failed, nothing was written");
            return result;
        }

        // The compressed block has to keep its size, because everything after it stays where it is.
        byte[] Repack(byte[] want)
        {
            if (packed.Length == info.Length) return want;
            byte[] data = EditLiterals(want) ?? Lzo.Compress(want, packed.Length);
            if (data == null) throw new SaveException(@"cannot store this DLC list in the same space, try ""all""");
            return data;
        }

        // The smallest possible edit. Works only when the changed bytes are stored as they are.
        byte[] EditLiterals(byte[] want)
        {
            var data = (byte[])packed.Clone();
            var current = (byte[])info.Clone();
            for (int pos = 0; pos < want.Length; pos++)
            {
                byte old = current[pos];
                if (old == want[pos]) continue;
                current[pos] = want[pos];
                bool found = false;
                for (int i = 0; i < data.Length && !found; i++)
                {
                    if (data[i] != old) continue;
                    data[i] = want[pos];
                    try { found = Same(Lzo.Decompress(data, MaxBlock), current); }
                    catch (SaveException) { }
                    if (!found) data[i] = old;
                }
                if (!found) return null;
            }
            return data;
        }

        byte[] Decode(int count)
        {
            var result = new byte[count];
            for (int i = 0; i < count; i++) result[i] = (byte)(Raw[FileHeader + i] ^ key[i % 16]);
            return result;
        }

        int Position(byte[] field)
        {
            for (int i = 0; i + ValueOffset + 4 <= info.Length; i++)
                if (info[i] == field[0] && info[i + 1] == field[1] && info[i + 2] == field[2] && info[i + 3] == field[3])
                    return i + ValueOffset;
            throw new SaveException("field not found");
        }

        uint Field(byte[] field) { return BitConverter.ToUInt32(info, Position(field)); }

        /// <summary>Adler-32 with both sums starting at 0.</summary>
        public static uint Checksum(byte[] data)
        {
            uint a = 0, b = 0;
            foreach (byte value in data)
            {
                a = (a + value) % 65521;
                b = (b + a) % 65521;
            }
            return b << 16 | a;
        }

        public static bool Same(byte[] x, byte[] y)
        {
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        static byte[] Slice(byte[] data, int start, int count)
        {
            var result = new byte[count];
            Array.Copy(data, start, result, 0, count);
            return result;
        }
    }

    /// <summary>LZO1X decompressor, and a compressor for small blocks that produces an exact size.</summary>
    public static class Lzo
    {
        const int MaxInput = 600, FirstRun = 238;

        // One step of the compressed stream: a literal run (Distance 0) or a match followed by 0-3 literals.
        struct Step { public short Length, Distance; public byte Trailing, From; public bool Used, Short; }

        /// <summary>
        /// Compresses to exactly <paramref name="size"/> bytes, or returns null when that is not possible.
        /// Tries every reachable combination of position, decoder state and output size.
        /// </summary>
        public static byte[] Compress(byte[] src, int size)
        {
            int n = src.Length, budget = size - 3;   // 3 bytes for the end marker
            if (n == 0 || n > MaxInput || budget < 1) return null;
            var steps = new Step[n + 1, 5, budget + 1];

            // The stream starts with a literal run of its own kind.
            for (int run = 1; run <= Math.Min(n, FirstRun) && run + 1 <= budget; run++)
                steps[run, Math.Min(run, 4), run + 1] = new Step { Used = true, Length = (short)run, From = 5 };

            for (int pos = 1; pos < n; pos++)
            {
                int[] nearest = NearestMatches(src, pos);
                for (int state = 0; state < 5; state++)
                    for (int used = 0; used <= budget; used++)
                    {
                        if (!steps[pos, state, used].Used) continue;
                        if (state == 0)
                            for (int run = 4; run <= n - pos; run++)
                                Add(steps, budget, pos + run, 4, used + 1 + ExtraBytes(run - 18) + run,
                                    new Step { Length = (short)run, From = 0 });
                        for (int length = 2; length < nearest.Length; length++)
                        {
                            int distance = nearest[length];
                            bool tiny = length == 2 && state >= 1 && state <= 3 && distance <= 1024;
                            bool small = tiny || length >= 3 && length <= 8 && distance <= 2048;
                            for (int form = small ? 0 : 1; form < (length == 2 ? 1 : 2); form++)
                                for (int extra = 0; extra < 4 && pos + length + extra <= n; extra++)
                                    Add(steps, budget, pos + length + extra, extra,
                                        used + (form == 0 ? 2 : 3 + ExtraBytes(length - 33)) + extra,
                                        new Step { Length = (short)length, Distance = (short)distance, Trailing = (byte)extra, From = (byte)state, Short = form == 0 });
                        }
                    }
            }
            for (int state = 0; state < 5; state++)
                if (steps[n, state, budget].Used) return Write(src, steps, state, size);
            return null;
        }

        static void Add(Step[,,] steps, int budget, int pos, int state, int used, Step step)
        {
            if (used > budget || steps[pos, state, used].Used) return;
            step.Used = true;
            steps[pos, state, used] = step;
        }

        // Closest distance for every match length available at a position.
        static int[] NearestMatches(byte[] src, int pos)
        {
            var nearest = new List<int> { 0, 0 };
            for (int distance = 1; distance <= pos; distance++)
            {
                int length = 0;
                while (pos + length < src.Length && src[pos + length] == src[pos + length - distance]) length++;
                while (nearest.Count <= length) nearest.Add(distance);
            }
            return nearest.ToArray();
        }

        static int ExtraBytes(int rest) { return rest <= 0 ? 0 : (rest - 1) / 255 + 1; }

        static byte[] Write(byte[] src, Step[,,] steps, int state, int size)
        {
            // Walk back from the end, then write the steps in order.
            var path = new Stack<Step>();
            int pos = src.Length, used = size - 3;
            while (pos > 0)
            {
                Step step = steps[pos, state, used];
                path.Push(step);
                pos -= step.Length + step.Trailing;
                if (step.From == 5) break;
                used -= step.Distance == 0 ? 1 + ExtraBytes(step.Length - 18) + step.Length
                    : (step.Short ? 2 : 3 + ExtraBytes(step.Length - 33)) + step.Trailing;
                state = step.From;
            }

            var output = new List<byte>();
            pos = 0;
            foreach (Step step in path)
            {
                int length = step.Length, back = step.Distance - 1;
                if (step.From == 5) output.Add((byte)(17 + length));
                else if (step.Distance == 0) AddLength(output, 0, length - 3, 15);
                else if (step.Short && length == 2) { output.Add((byte)((back & 3) << 2 | step.Trailing)); output.Add((byte)(back >> 2)); }
                else if (step.Short) { output.Add((byte)(length - 1 << 5 | (back & 7) << 2 | step.Trailing)); output.Add((byte)(back >> 3)); }
                else
                {
                    AddLength(output, 32, length - 2, 31);
                    output.Add((byte)(back << 2 | step.Trailing));
                    output.Add((byte)(back >> 6));
                }
                int literals = step.Distance == 0 ? pos : pos + length;
                int count = step.Distance == 0 ? length : step.Trailing;
                for (int i = 0; i < count; i++) output.Add(src[literals + i]);
                pos += length + step.Trailing;
            }
            output.AddRange(new byte[] { 0x11, 0, 0 });
            return output.ToArray();
        }

        static void AddLength(List<byte> output, int code, int value, int max)
        {
            if (value <= max) { output.Add((byte)(code | value)); return; }
            output.Add((byte)code);
            for (value -= max; value > 255; value -= 255) output.Add(0);
            output.Add((byte)value);
        }

        public static byte[] Decompress(byte[] src, int limit)
        {
            try { return Run(src, limit); }
            catch (IndexOutOfRangeException) { throw new SaveException("truncated data"); }
        }

        static byte[] Run(byte[] src, int limit)
        {
            var output = new List<byte>();
            int ip = 0, state = 0;
            if (src[0] > 17)
            {
                int count = src[0] - 17;
                ip = 1;
                Literals(src, ref ip, count, output, limit);
                state = Math.Min(count, 4);
            }
            while (true)
            {
                int t = src[ip++], trailing;
                if (t < 16)
                {
                    if (state == 0)
                    {
                        if (t == 0) t = Extended(src, ref ip, 15);
                        Literals(src, ref ip, t + 3, output, limit);
                        state = 4;
                        continue;
                    }
                    int high = src[ip++];
                    if (state == 4) Match(output, (high << 2) + (t >> 2) + 2049, 3, limit);
                    else Match(output, (high << 2) + (t >> 2) + 1, 2, limit);
                    trailing = t & 3;
                }
                else if (t >= 64)
                {
                    int high = src[ip++];
                    Match(output, (high << 3) + ((t >> 2) & 7) + 1, (t >> 5) + 1, limit);
                    trailing = t & 3;
                }
                else
                {
                    bool far = t < 32;
                    int mask = far ? 7 : 31;
                    int length = t & mask;
                    if (length == 0) length = Extended(src, ref ip, mask);
                    int word = src[ip] | src[ip + 1] << 8;
                    ip += 2;
                    int distance = word >> 2;
                    if (far)
                    {
                        distance += (t & 8) << 11;
                        if (distance == 0) return output.ToArray();
                        distance += 16384;
                    }
                    else distance++;
                    Match(output, distance, length + 2, limit);
                    trailing = word & 3;
                }
                Literals(src, ref ip, trailing, output, limit);
                state = trailing;
            }
        }

        static int Extended(byte[] src, ref int ip, int start)
        {
            int total = start;
            while (src[ip] == 0) { total += 255; ip++; }
            return total + src[ip++];
        }

        static void Literals(byte[] src, ref int ip, int count, List<byte> output, int limit)
        {
            if (output.Count + count > limit) throw new SaveException("invalid data");
            for (int i = 0; i < count; i++) output.Add(src[ip++]);
        }

        static void Match(List<byte> output, int distance, int length, int limit)
        {
            if (distance > output.Count || output.Count + length > limit) throw new SaveException("invalid data");
            for (int i = 0; i < length; i++) output.Add(output[output.Count - distance]);
        }
    }

    public static class SafeWriter
    {
        /// <summary>Returns the backup path, or null when there was nothing to change.</summary>
        public static string Disable(string path, ICollection<int> numbers, string backups)
        {
            var save = new SaveFile(File.ReadAllBytes(path));
            if (!save.Dlcs.Exists(numbers.Contains)) return null;
            byte[] data = save.Without(numbers);
            string copy = Backup(path, backups);
            if (!SaveFile.Same(File.ReadAllBytes(copy), save.Raw))
                throw new SaveException("the save changed while it was being edited, try again");

            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew))
                {
                    stream.Write(data, 0, data.Length);
                    stream.Flush(true);
                }
                File.Replace(temp, path, null);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            return copy;
        }

        // Every backup gets its own folder; existing backups are never replaced.
        static string Backup(string path, string folder)
        {
            string stamp = Path.Combine(folder, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            string target = stamp;
            for (int n = 1; Directory.Exists(target) || File.Exists(target); n++) target = stamp + "_" + n;
            Directory.CreateDirectory(target);
            string copy = Path.Combine(target, Path.GetFileName(path));
            File.Copy(path, copy, false);
            return copy;
        }
    }
}
