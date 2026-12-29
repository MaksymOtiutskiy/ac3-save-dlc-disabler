using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ac3SaveDlcDisabler
{
    static class Tests
    {
        static int failed;

        static void Check(string name, bool ok)
        {
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + name);
            if (!ok) failed++;
        }

        static bool Throws(Action action)
        {
            try { action(); return false; }
            catch (SaveException) { return true; }
            catch (IOException) { return true; }
        }

        static byte[] Field(byte[] id, uint value) { return id.Concat(new byte[9]).Concat(BitConverter.GetBytes(value)).ToArray(); }

        // A synthetic save: no real player data is stored in the repository.
        static byte[] MakeSave()
        {
            byte[] info = MakeInfo(0x2AE);
            return MakeSave(info, new[] { (byte)(17 + info.Length) }.Concat(info).Concat(new byte[] { 0x11, 0, 0 }).ToArray());
        }

        // Like a save rewritten by the game: the DLC list is a copy of earlier bytes, not stored as it is.
        static byte[] MakePackedSave(uint mask)
        {
            byte[] info = Field(new byte[] { 1, 2, 3, 4 }, mask).Concat(MakeInfo(mask)).ToArray();
            byte[] packed = null;
            for (int size = 4; packed == null; size++) packed = Lzo.Compress(info, size);
            return MakeSave(info, packed);
        }

        static byte[] MakeInfo(uint mask)
        {
            return new byte[20].Concat(Field(SaveFile.FieldDlc, mask)).Concat(Field(SaveFile.FieldPercent, 29))
                .Concat(Field(SaveFile.FieldSeconds, 7200)).Concat(Field(SaveFile.FieldDate, 1600000000)).ToArray();
        }

        static byte[] MakeSave(byte[] info, byte[] packed)
        {
            byte[] payload = new byte[24].Concat(SaveFile.Known).Concat(BitConverter.GetBytes(packed.Length))
                .Concat(BitConverter.GetBytes(info.Length)).Concat(BitConverter.GetBytes(SaveFile.Checksum(packed)))
                .Concat(packed).Concat(Enumerable.Repeat((byte)7, 600)).ToArray();
            for (int i = 0; i < payload.Length; i++) payload[i] ^= (byte)(100 + i % 16);
            return new byte[SaveFile.FileHeader].Concat(payload).ToArray();
        }

        static void TestDlcFiles()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ac3-save-dlc-disabler-test-" + Guid.NewGuid().ToString("N"));
            string game = Path.Combine(dir, "game"), storage = Path.Combine(game, "DLC_backup");
            string[] dlc =
            {
                "DataPC_DX11_2_dlc.forge", "DataPC_DX11_AC3_DLC_NewYork_10_dlc.forge", @"SoundData\pc\AC3_pc_dlc_6_eng.pck",
                @"Videos\AC3_DLCA_IntroVideo.bik", @"Videos\AC3_DLCC_EndVideo.bik"
            };
            string[] kept =
            {
                "AC3SP.exe", "DataPC_DX11.forge", "DataPC_DX11_4_dlc.forge", "DataPC_DX11_DLC_AI_Integration.forge",
                "DataPC_DX11_DLC_AI_Integration_6_dlc.forge", @"SoundData\pc\sounds_eng.pck", @"Videos\AC3_End.bik"
            };
            try
            {
                foreach (string name in dlc.Concat(kept))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(game, name)));
                    File.WriteAllText(Path.Combine(game, name), name);
                }
                Func<string, string[], bool> has = (root, names) => names.All(n => File.Exists(Path.Combine(root, n)) && File.ReadAllText(Path.Combine(root, n)) == n);
                int[] all = Enumerable.Range(1, 32).ToArray();

                Check("finds DLC numbers", DlcFiles.Find(game).Keys.SequenceEqual(new[] { 2, 6, 10 }));
                Check("moves only the selected DLC", DlcFiles.Move(game, storage, new[] { 6 }, null) == 2
                    && DlcFiles.Find(game).Keys.SequenceEqual(new[] { 2, 10 }) && DlcFiles.Find(storage).Keys.SequenceEqual(new[] { 6 }));
                Check("moves all and keeps game files", DlcFiles.Move(game, storage, all, null) == 3 && has(storage, dlc) && has(game, kept)
                    && DlcFiles.Find(game).Count == 0);

                string clash = Path.Combine(game, dlc[4]);
                File.WriteAllText(clash, "other");
                Check("never overwrites and moves nothing on a clash", Throws(() => DlcFiles.Move(storage, game, all, null))
                    && has(storage, dlc) && File.ReadAllText(clash) == "other");
                File.Delete(clash);
                Check("returns all files", DlcFiles.Move(storage, game, all, null) == 5 && has(game, dlc) && has(game, kept) && DlcFiles.Find(storage).Count == 0);
                Check("rejects the game folder as storage", Throws(() => DlcFiles.Move(game, game + "\\", all, null)) && has(game, dlc));

                string source = Path.Combine(game, dlc[0]), target = Path.Combine(storage, dlc[0]);
                DlcFiles.CopyThenDelete(source, target);
                Check("moves between drives", !File.Exists(source) && has(storage, new[] { dlc[0] }));
                File.WriteAllText(source, "new");
                Check("a failed copy keeps the original", Throws(() => DlcFiles.CopyThenDelete(source, target))
                    && File.ReadAllText(source) == "new" && Directory.GetFiles(storage).Length == 1);
            }
            finally { Directory.Delete(dir, true); }
        }

        static bool RoundTrips()
        {
            var random = new Random(1);
            for (int round = 0; round < 60; round++)
            {
                byte[] data = new byte[random.Next(1, 240)];
                int kinds = random.Next(1, 9);
                for (int i = 0; i < data.Length; i++) data[i] = (byte)(random.Next(4) == 0 ? random.Next(kinds) : 0);
                int made = 0;
                for (int size = 4; size <= data.Length + 4; size += random.Next(1, 12))
                {
                    byte[] packed = Lzo.Compress(data, size);
                    if (packed == null) continue;
                    made++;
                    if (packed.Length != size || !Lzo.Decompress(packed, 1000).SequenceEqual(data)) return false;
                }
                byte[] plain = Lzo.Compress(data, data.Length + 4);
                if (made == 0 && plain == null) return false;
            }
            return true;
        }

        static int Main()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ac3-save-dlc-disabler-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "1.save"), backups = Path.Combine(dir, "backups");
                byte[] original = MakeSave();
                File.WriteAllBytes(file, original);

                Check("reads the DLC list", new SaveFile(original).Dlcs.SequenceEqual(new[] { 2, 3, 4, 6, 8, 10 }));
                Check("nothing to do makes no backup", SafeWriter.Disable(file, new[] { 5 }, backups) == null && !Directory.Exists(backups));

                string first = SafeWriter.Disable(file, new[] { 2, 10 }, backups);
                byte[] changed = File.ReadAllBytes(file);
                Check("disables only the selected DLC", new SaveFile(changed).Dlcs.SequenceEqual(new[] { 3, 4, 6, 8 }));
                Check("progress data is untouched", changed.Length == original.Length
                    && changed.Skip(changed.Length - 600).SequenceEqual(original.Skip(original.Length - 600)));
                Check("backup equals the original", File.ReadAllBytes(first).SequenceEqual(original));

                string second = SafeWriter.Disable(file, new[] { 3 }, backups);
                Check("backups are never replaced", first != second && File.ReadAllBytes(first).SequenceEqual(original));
                Check("no temporary files remain", Directory.GetFiles(dir).Length == 1);

                byte[] rewritten = MakePackedSave(0x28);
                File.WriteAllBytes(file, rewritten);
                SafeWriter.Disable(file, new[] { 4, 6 }, backups);
                byte[] cleared = File.ReadAllBytes(file);
                Check("disables DLC in a save rewritten by the game", new SaveFile(rewritten).Dlcs.SequenceEqual(new[] { 4, 6 })
                    && new SaveFile(cleared).Dlcs.Count == 0 && cleared.Length == rewritten.Length
                    && cleared.Skip(cleared.Length - 600).SequenceEqual(rewritten.Skip(rewritten.Length - 600)));
                Check("compressor output unpacks to the input", RoundTrips());

                byte[] damaged = MakeSave();
                damaged[SaveFile.FileHeader + SaveFile.DataAt + 5] ^= 1;
                foreach (byte[] bad in new[] { damaged, new byte[0], new byte[5000] })
                {
                    File.WriteAllBytes(file, bad);
                    Check("rejects a bad file and leaves it alone",
                        Throws(() => SafeWriter.Disable(file, new[] { 2 }, backups)) && File.ReadAllBytes(file).SequenceEqual(bad));
                }

                File.WriteAllBytes(file, original);
                string blocked = Path.Combine(dir, "blocked");
                File.WriteAllText(blocked, "");
                Check("failed backup leaves the save alone",
                    Throws(() => SafeWriter.Disable(file, new[] { 2 }, Path.Combine(blocked, "x"))) && File.ReadAllBytes(file).SequenceEqual(original));
            }
            finally { Directory.Delete(dir, true); }
            TestDlcFiles();
            Console.WriteLine(failed == 0 ? "All tests passed" : failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
