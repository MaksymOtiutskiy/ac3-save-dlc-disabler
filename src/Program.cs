using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace Ac3SaveDlcDisabler
{
    // Stored in HKEY_CURRENT_USER, and only after the user changes something. "" means the default.
    class Settings
    {
        const string Key = @"Software\ac3-save-dlc-disabler";

        public string Language = DefaultLanguage, SaveFolder = "", BackupFolder = "", GameFolder = "", DlcFolder = "";

        // Ukrainian on a Ukrainian Windows, English everywhere else, until the user chooses.
        static string DefaultLanguage
        {
            get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "uk" ? "uk" : "en"; }
        }

        public static Settings Load()
        {
            var settings = new Settings();
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Key))
            {
                if (key == null) return settings;
                string language = Read(key, "Language");
                if (language == "en" || language == "uk") settings.Language = language;
                settings.SaveFolder = Read(key, "SaveFolder");
                settings.BackupFolder = Read(key, "BackupFolder");
                settings.GameFolder = Read(key, "GameFolder");
                settings.DlcFolder = Read(key, "DlcFolder");
            }
            return settings;
        }

        static string Read(RegistryKey key, string name) { return key.GetValue(name) as string ?? ""; }

        public void Store()
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key))
            {
                key.SetValue("Language", Language);
                Write(key, "SaveFolder", SaveFolder);
                Write(key, "BackupFolder", BackupFolder);
                Write(key, "GameFolder", GameFolder);
                Write(key, "DlcFolder", DlcFolder);
            }
        }

        static void Write(RegistryKey key, string name, string value)
        {
            if (value == "") key.DeleteValue(name, false);
            else key.SetValue(name, value);
        }
    }

    static class Program
    {
        class EndOfInput : Exception { }

        static Settings settings;

        static string DlcName(int number)
        {
            switch (number)
            {
                case 2: return "The Benedict Arnold Missions";
                case 3: return "The Hidden Secrets Pack (?)";
                case 4: return T("Мовні дані, без сюжету", "Language data, no story content");
                case 6: return "Tyranny of King Washington 1: The Infamy";
                case 8: return "Tyranny of King Washington 2: The Betrayal";
                case 10: return "Tyranny of King Washington 3: The Redemption";
                default: return "DLC " + number;
            }
        }

        static string T(string uk, string en) { return settings.Language == "uk" ? uk : en; }

        static int Main(string[] args)
        {
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { }
            settings = new Settings();
            try
            {
                settings = Settings.Load();
                if (args.Length == 0) { Menu(); return 0; }
                return Command(args);
            }
            catch (EndOfInput) { return 0; }
            catch (Exception error)
            {
                if (!Expected(error)) throw;
                Console.Error.WriteLine("Error: " + error.Message);
                return 1;
            }
        }

        static bool Expected(Exception error)
        {
            return error is SaveException || error is IOException || error is UnauthorizedAccessException
                || error is ArgumentException || error is NotSupportedException
                || error is System.Security.SecurityException;
        }

        // --- commands ---------------------------------------------------------

        static int Command(string[] args)
        {
            if (args[0] == "show" && args.Length > 1)
            {
                foreach (string path in args.Skip(1))
                    Console.WriteLine(path + ": " + Describe(new SaveFile(File.ReadAllBytes(path))));
                return 0;
            }
            List<int> numbers;
            if (args[0] == "disable" && args.Length >= 3 && args.Length <= 4 && ParseNumbers(args[2], out numbers))
            {
                if (GameRunning()) throw new SaveException(RunningText);
                if (CloudSyncOn()) Console.Error.WriteLine(CloudText);
                string copy = SafeWriter.Disable(args[1], numbers, args.Length == 4 ? args[3] : BackupsFor(args[1]));
                Console.WriteLine(copy == null ? NothingText : SavedText + copy);
                return 0;
            }
            if ((args[0] == "move-out" || args[0] == "move-back") && args.Length == 2 && ParseNumbers(args[1], out numbers))
            {
                string game = GameFolder();
                if (game == null) throw new SaveException(NoGameText);
                MoveDlc(game, args[0] == "move-out", numbers);
                return 0;
            }
            Console.WriteLine("Ac3SaveDlcDisabler.exe\n"
                + "Ac3SaveDlcDisabler.exe show <file> [<file> ...]\n"
                + "Ac3SaveDlcDisabler.exe disable <file> <2,3,6 | all> [<backup folder>]\n"
                + "Ac3SaveDlcDisabler.exe move-out <2,3,6 | all>     move DLC files out of the game folder\n"
                + "Ac3SaveDlcDisabler.exe move-back <2,3,6 | all>    return them");
            return 2;
        }

        static bool ParseNumbers(string value, out List<int> numbers)
        {
            numbers = new List<int>();
            if (value == "all") { numbers.AddRange(Enumerable.Range(1, 32)); return true; }
            foreach (string part in value.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int number;
                if (!int.TryParse(part, out number) || number < 1 || number > 32) return false;
                numbers.Add(number);
            }
            return numbers.Count > 0;
        }

        // --- environment ------------------------------------------------------

        static List<string> FindSaveFolders()
        {
            var roots = new List<string>();
            var installed = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Ubisoft\Launcher", "InstallDir", null) as string;
            if (!string.IsNullOrEmpty(installed)) roots.Add(installed);
            roots.Add(@"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher");
            var found = new List<string>();
            foreach (string root in roots)
            {
                string saves = Path.Combine(root, "savegames");
                if (!Directory.Exists(saves)) continue;
                foreach (string user in Directory.GetDirectories(saves))
                {
                    string folder = Path.GetFullPath(Path.Combine(user, "54"));   // 54 = Assassin's Creed III
                    if (Directory.Exists(folder) && !found.Contains(folder, StringComparer.OrdinalIgnoreCase)) found.Add(folder);
                }
            }
            return found;
        }

        static string BackupsFor(string save)
        {
            return settings.BackupFolder != "" ? settings.BackupFolder
                : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(save)), "backups");
        }

        static bool IsGame(string folder) { return File.Exists(Path.Combine(folder, "AC3SP.exe")); }

        // Ubisoft Connect records the folder of every installed game; 54 = Assassin's Creed III.
        static string GameFolder()
        {
            if (settings.GameFolder != "") return IsGame(settings.GameFolder) ? settings.GameFolder : null;
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (RegistryKey key = root.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs\54"))
                {
                    string folder = key == null ? null : key.GetValue("InstallDir") as string;
                    if (!string.IsNullOrEmpty(folder) && IsGame(folder)) return Path.GetFullPath(folder).TrimEnd('\\');
                }
            return null;
        }

        // Inside the game folder: the same drive makes moving instant, and the game does not look there.
        static string DlcFolderFor(string game)
        {
            return settings.DlcFolder != "" ? settings.DlcFolder : Path.Combine(game, "DLC_backup");
        }

        static void MoveDlc(string game, bool moveOut, ICollection<int> numbers)
        {
            if (GameRunning()) throw new SaveException(RunningText);
            string storage = DlcFolderFor(game);
            int count = DlcFiles.Move(moveOut ? game : storage, moveOut ? storage : game, numbers, file => Console.WriteLine("  " + file));
            Console.WriteLine(count == 0 ? NothingText : T("Перенесено файлів: ", "Files moved: ") + count);
            if (moveOut && count > 0) Console.WriteLine(T("Тепер вимкни ці DLC у збереженнях, які їх вимагають.", "Now disable these DLC in the saves that require them."));
        }

        static bool GameRunning() { return Process.GetProcessesByName("AC3SP").Length > 0; }

        static bool CloudSyncOn()
        {
            string path = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Ubisoft Game Launcher", "settings.yml");
            try
            {
                return File.Exists(path) && File.ReadAllLines(path).Any(line =>
                    line.Trim().Equals("syncsavegames: true", StringComparison.OrdinalIgnoreCase));
            }
            catch (IOException) { return false; }
        }

        // --- console menu -----------------------------------------------------

        static string RunningText { get { return T("Гра запущена. Закрий її та спробуй ще раз.", "The game is running. Close it and try again."); } }
        static string CloudText { get { return T("Увага: хмарні збереження увімкнено. Вимкни їх, інакше хмара може повернути старий файл.", "Warning: cloud saves are on. Turn them off, or the cloud may bring the old file back."); } }
        static string NothingText { get { return T("Нічого не змінено.", "Nothing changed."); } }
        static string SavedText { get { return T("Готово. Оригінал: ", "Done. Original: "); } }
        static string NoGameText { get { return T("Папку гри не знайдено. Вкажи її в налаштуваннях.", "Game folder not found. Set it in settings."); } }
        static string FolderText { get { return T("Папка збережень: ", "Save folder: "); } }

        static string Ask(string prompt)
        {
            Console.Write(prompt);
            string line = Console.ReadLine();
            if (line == null) throw new EndOfInput();
            return line.Trim();
        }

        static string Describe(SaveFile save)
        {
            string list = "DLC: " + (save.Dlcs.Count == 0 ? "-" : string.Join(", ", save.Dlcs));
            if (save.Seconds == 0) return T("налаштування гри", "game options").PadRight(34) + " " + list;
            return string.Format(CultureInfo.InvariantCulture, "{0,3}%  {1,5:0.0} {2}  {3:yyyy-MM-dd HH:mm}  {4}",
                save.Percent, save.Seconds / 3600.0, T("год", "h"), save.Date, list);
        }

        static string CurrentFolder()
        {
            if (settings.SaveFolder != "") return settings.SaveFolder;
            List<string> found = FindSaveFolders();
            if (found.Count > 1)
            {
                Console.WriteLine(T("Знайдено кілька папок, вибери потрібну в налаштуваннях:", "Several folders found, choose one in settings:"));
                foreach (string folder in found) Console.WriteLine("  " + folder);
                return null;
            }
            return found.FirstOrDefault();
        }

        static void Menu()
        {
            while (true)
            {
                Console.WriteLine("\n=== " + T("AC3 Save DLC Disabler: прибрати вимогу DLC зі збережень", "AC3 Save DLC Disabler: remove DLC requirements from saves") + " ===");
                string folder = CurrentFolder();
                Console.WriteLine(FolderText + (folder ?? T("не знайдено", "not found")));
                string[] files = folder != null && Directory.Exists(folder)
                    ? Directory.GetFiles(folder, "*.save").Where(f => f.EndsWith(".save", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f).ToArray()
                    : new string[0];
                for (int i = 0; i < files.Length; i++)
                {
                    string line;
                    try { line = Describe(new SaveFile(File.ReadAllBytes(files[i]))); }
                    catch (Exception error)
                    {
                        if (!Expected(error)) throw;
                        line = T("не читається: ", "unreadable: ") + error.Message;
                    }
                    Console.WriteLine("  {0}. {1,-8} {2}", i + 1, Path.GetFileName(files[i]), line);
                }
                if (files.Length > 0)
                    Console.WriteLine(T("Підказка: щоб вимкнути всі DLC, введи номер збереження, потім a, w, y. Після кожного натискай Enter.",
                        "Hint: to disable all DLC, type the save number, then a, w, y. Press Enter after each."));
                Console.WriteLine(T("[номер] вибрати збереження   [d] файли DLC   [s] налаштування   [l] English   [q] вихід",
                    "[number] choose a save   [d] DLC files   [s] settings   [l] Українська   [q] quit"));
                string choice = Ask("> ").ToLowerInvariant();
                int number;
                if (choice == "q") return;
                try
                {
                    if (choice == "s") SettingsMenu();
                    else if (choice == "d") FilesMenu();
                    else if (choice == "l")
                    {
                        settings.Language = settings.Language == "uk" ? "en" : "uk";
                        settings.Store();
                    }
                    else if (int.TryParse(choice, out number) && number >= 1 && number <= files.Length) EditMenu(files[number - 1]);
                }
                catch (Exception error)
                {
                    if (!Expected(error)) throw;
                    Console.WriteLine(T("ПОМИЛКА: ", "ERROR: ") + error.Message);
                    Ask(T("Натисни Enter, щоб продовжити.", "Press Enter to continue."));
                }
            }
        }

        static void EditMenu(string path)
        {
            var dropped = new HashSet<int>();
            while (true)
            {
                var save = new SaveFile(File.ReadAllBytes(path));
                Console.WriteLine("\n" + Path.GetFileName(path) + ": " + Describe(save));
                if (save.Dlcs.Count == 0)
                {
                    Console.WriteLine(T("У цьому збереженні DLC не вказано.", "This save lists no DLC."));
                    return;
                }
                foreach (int dlc in save.Dlcs)
                    Console.WriteLine("  {0,2}  [{1}]  {2}", dlc,
                        dropped.Contains(dlc) ? T("ВИМКНУТИ", "DISABLE") : T("потрібне", "required"),
                        DlcName(dlc));
                Console.WriteLine(dropped.Count == 0
                    ? T("Підказка: a вимикає всі DLC. Щоб вибрати окремі, введи номери через кому, наприклад 2,4,6.",
                        "Hint: a disables all DLC. To choose some of them, type their numbers with commas, for example 2,4,6.")
                    : T("Підказка: тепер введи w, потім y, щоб записати зміни.", "Hint: now type w, then y, to write the changes."));
                Console.WriteLine(T("[номери DLC] вибрати або скасувати   [a] вимкнути всі   [w] записати   [b] назад",
                    "[DLC numbers] select or unselect   [a] disable all   [w] write   [b] back"));
                string choice = Ask("> ").ToLowerInvariant();
                List<int> numbers;
                if (choice == "b") return;
                if (choice == "a") dropped.UnionWith(save.Dlcs);
                else if (ParseNumbers(choice, out numbers))
                {
                    int[] missing = numbers.Except(save.Dlcs).ToArray();
                    if (missing.Length > 0)
                        Console.WriteLine(T("У цьому збереженні немає DLC ", "This save does not list DLC ") + string.Join(", ", missing));
                    int[] known = numbers.Intersect(save.Dlcs).ToArray();
                    // One number, or a list that is already selected, can be unselected by typing it again.
                    if (known.All(dropped.Contains)) dropped.ExceptWith(known);
                    else dropped.UnionWith(known);
                }
                else if (choice == "w")
                {
                    if (dropped.Count == 0) { Console.WriteLine(NothingText); continue; }
                    if (CloudSyncOn()) Console.WriteLine(CloudText);
                    if (!Confirm(T("Записати зміни в ", "Write changes to ") + Path.GetFileName(path)
                        + T("? Спершу буде зроблено копію.", "? A backup is made first."))) { Console.WriteLine(NothingText); continue; }
                    if (GameRunning()) { Console.WriteLine(RunningText); continue; }
                    Console.WriteLine(SavedText + SafeWriter.Disable(path, dropped, BackupsFor(path)));
                    return;
                }
            }
        }

        static bool Confirm(string question)
        {
            string answer = Ask(question + " [y/n]: ").ToLowerInvariant();
            return answer == "y" || answer == "yes" || answer == "т" || answer == "так";
        }

        static void FilesMenu()
        {
            while (true)
            {
                string game = GameFolder();
                if (game == null) { Console.WriteLine(NoGameText); return; }
                string storage = DlcFolderFor(game);
                SortedDictionary<int, List<string>> inGame = DlcFiles.Find(game), stored = DlcFiles.Find(storage);
                Console.WriteLine("\n" + T("Папка гри: ", "Game folder: ") + game);
                Console.WriteLine(T("Сховище DLC: ", "DLC storage: ") + storage);
                int[] all = inGame.Keys.Union(stored.Keys).OrderBy(n => n).ToArray();
                if (all.Length == 0) { Console.WriteLine(T("Файлів DLC не знайдено.", "No DLC files found.")); return; }
                foreach (int dlc in all)
                    Console.WriteLine("  {0,2}  [{1}]  {2}", dlc,
                        !stored.ContainsKey(dlc) ? T("у грі", "in game") : !inGame.ContainsKey(dlc) ? T("у сховищі", "stored") : T("частково", "partly"),
                        DlcName(dlc));
                Console.WriteLine(T("Підказка: a, потім y переносить усі DLC з гри; r, потім y повертає їх. Окремі можна вказати через кому, наприклад 2,6.",
                    "Hint: a, then y moves all DLC out of the game; r, then y returns them. For some of them, type numbers with commas, for example 2,6."));
                Console.WriteLine(T("[номери DLC] перенести або повернути   [a] перенести всі   [r] повернути всі   [b] назад",
                    "[DLC numbers] move out or return   [a] move all out   [r] return all   [b] back"));
                string choice = Ask("> ").ToLowerInvariant();
                List<int> typed;
                if (choice == "b") return;
                bool moveOut;
                int[] numbers;
                if (choice == "a" || choice == "r") { moveOut = choice == "a"; numbers = all; }
                else if (ParseNumbers(choice, out typed) && typed.Any(all.Contains))
                {
                    numbers = typed.Intersect(all).ToArray();
                    moveOut = numbers.Any(inGame.ContainsKey);
                }
                else continue;
                numbers = numbers.Where((moveOut ? inGame : stored).ContainsKey).ToArray();
                if (numbers.Length == 0) { Console.WriteLine(NothingText); continue; }
                if (!Confirm((moveOut ? T("Перенести з гри DLC ", "Move out of the game DLC ") : T("Повернути в гру DLC ", "Return to the game DLC "))
                    + string.Join(", ", numbers) + "?")) { Console.WriteLine(NothingText); continue; }
                MoveDlc(game, moveOut, numbers);
            }
        }

        static void SettingsMenu()
        {
            while (true)
            {
                string game = GameFolder();
                Console.WriteLine("\n[1] " + FolderText + (settings.SaveFolder == "" ? "auto" : settings.SaveFolder));
                Console.WriteLine("[2] " + T("Резервні копії: ", "Backups: ") + (settings.BackupFolder == "" ? T("backups у папці збережень", "backups in the save folder") : settings.BackupFolder));
                Console.WriteLine("[3] " + T("Папка гри: ", "Game folder: ") + (game ?? T("не знайдено", "not found")));
                Console.WriteLine("[4] " + T("Сховище DLC: ", "DLC storage: ") + (game == null && settings.DlcFolder == "" ? "auto" : DlcFolderFor(game)));
                Console.WriteLine(T("[1-4] змінити   [b] назад", "[1-4] change   [b] back"));
                string choice = Ask("> ").ToLowerInvariant();
                if (choice == "b") return;
                if (choice != "1" && choice != "2" && choice != "3" && choice != "4") continue;
                string value = Ask(T("Новий шлях (порожньо = без змін, auto = типовий): ", "New path (empty = keep, auto = default): ")).Trim('"');
                if (value == "") continue;
                value = value == "auto" ? "" : Path.GetFullPath(value);
                if (value != "" && choice == "1" && !Directory.Exists(value)) { Console.WriteLine(T("Такої папки немає.", "No such folder.")); continue; }
                if (value != "" && choice == "3" && !IsGame(value)) { Console.WriteLine(T("У цій папці немає AC3SP.exe.", "This folder has no AC3SP.exe.")); continue; }
                if (choice == "1") settings.SaveFolder = value;
                else if (choice == "2") settings.BackupFolder = value;
                else if (choice == "3") settings.GameFolder = value;
                else settings.DlcFolder = value;
                settings.Store();
            }
        }
    }
}
