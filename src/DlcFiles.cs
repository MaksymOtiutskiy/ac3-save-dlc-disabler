using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ac3SaveDlcDisabler
{
    /// <summary>Moves DLC files between the game folder and a storage folder with the same layout.</summary>
    public static class DlcFiles
    {
        const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Data = new Regex(@"^DataPC_(?:.+_)?(\d{1,2})_dlc\.forge$", Options);
        static readonly Regex Sound = new Regex(@"^AC3_pc_dlc_(\d{1,2})_.+\.pck$", Options);
        static readonly Regex Video = new Regex(@"^AC3_DLC([ABC])_.+\.bik$", Options);

        /// <summary>DLC number of a file in the given subfolder, or 0 when it has to stay in the game.</summary>
        public static int NumberOf(string subfolder, string name)
        {
            Match match;
            int number = 0;
            if (subfolder == "")
            {
                // The DLC_AI files and DLC 4 come with the game itself.
                if (name.IndexOf("_DLC_AI_", StringComparison.OrdinalIgnoreCase) >= 0) return 0;
                if ((match = Data.Match(name)).Success) number = int.Parse(match.Groups[1].Value);
            }
            else if (subfolder == SoundFolder)
            {
                if ((match = Sound.Match(name)).Success) number = int.Parse(match.Groups[1].Value);
            }
            else if (subfolder == VideoFolder)
            {
                if ((match = Video.Match(name)).Success)
                    number = 6 + 2 * (char.ToUpperInvariant(match.Groups[1].Value[0]) - 'A');
            }
            return number == 4 ? 0 : number;
        }

        const string SoundFolder = @"SoundData\pc", VideoFolder = "Videos";

        /// <summary>Relative paths of the DLC files in a folder, grouped by DLC number.</summary>
        public static SortedDictionary<int, List<string>> Find(string root)
        {
            var found = new SortedDictionary<int, List<string>>();
            foreach (string sub in new[] { "", SoundFolder, VideoFolder })
            {
                string folder = Path.Combine(root, sub);
                if (!Directory.Exists(folder)) continue;
                foreach (string path in Directory.GetFiles(folder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    int number = NumberOf(sub, Path.GetFileName(path));
                    if (number == 0) continue;
                    if (!found.ContainsKey(number)) found[number] = new List<string>();
                    found[number].Add(Path.Combine(sub, Path.GetFileName(path)));
                }
            }
            return found;
        }

        /// <summary>Moves the files of the given DLC. Never overwrites; can be repeated after an interruption.</summary>
        public static int Move(string from, string to, ICollection<int> numbers, Action<string> progress)
        {
            from = Path.GetFullPath(from);
            to = Path.GetFullPath(to);
            if (string.Equals(from.TrimEnd('\\'), to.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new IOException("the game folder and the DLC storage folder must be different");
            List<string> files = Find(from).Where(p => numbers.Contains(p.Key)).SelectMany(p => p.Value).ToList();
            foreach (string file in files)
                if (File.Exists(Path.Combine(to, file)))
                    throw new IOException("nothing was moved, this file exists in both folders: " + file);

            bool sameDrive = string.Equals(Path.GetPathRoot(from), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                if (progress != null) progress(file);
                string source = Path.Combine(from, file), target = Path.Combine(to, file);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (sameDrive) File.Move(source, target);
                else CopyThenDelete(source, target);
            }
            return files.Count;
        }

        // The original is deleted only after a complete copy has its final name.
        public static void CopyThenDelete(string source, string target)
        {
            string part = target + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.Copy(source, part, false);
                if (new FileInfo(part).Length != new FileInfo(source).Length) throw new IOException("incomplete copy: " + source);
                File.Move(part, target);
            }
            finally
            {
                if (File.Exists(part)) File.Delete(part);
            }
            File.Delete(source);
        }
    }
}
