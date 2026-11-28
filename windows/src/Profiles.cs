using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace SilkyScroll
{
    // Saved profiles: named snapshots of the mouse and knob settings, one small text file each in
    // %APPDATA%\SilkyScroll\profiles, or in the folder the user saved a profile in (Settings.ProfilesFolder).
    // App-wide choices (language, startup, game pause) are not part of a profile.
    internal static class Profiles
    {
        public static string DefaultFolder { get { return Path.Combine(Settings.FolderPath, "profiles"); } }

        // The applied settings' ProfilesFolder ("" = the default folder). The app sets it; until then (uninstall
        // from the command line) it is read from the settings file.
        static string custom;
        public static string CustomFolder
        {
            get { if (custom == null) custom = Settings.Load().ProfilesFolder; return custom; }
            set { custom = value ?? ""; }
        }

        public static string Folder { get { return CustomFolder.Length > 0 ? CustomFolder : DefaultFolder; } }
        public static string PathOf(string name) { return Path.Combine(Folder, name + ".ini"); }
        public static bool Exists(string name) { return !string.IsNullOrEmpty(name) && File.Exists(PathOf(name)); }

        // What Settings.ProfilesFolder holds for a folder: "" for the default one, so it follows %APPDATA%.
        public static string SettingFor(string folder)
        {
            if (SameFolder(folder, DefaultFolder)) return "";
            string full = Path.GetFullPath(folder);
            // no trailing backslash, except for a drive's root ("D:\")
            if (full.Length > Path.GetPathRoot(full).Length) full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }

        public static bool SameFolder(string a, string b)
        {
            try
            {
                char[] seps = { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
                return string.Equals(Path.GetFullPath(a).TrimEnd(seps), Path.GetFullPath(b).TrimEnd(seps), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static List<string> Names() { return NamesIn(Folder); }

        public static List<string> NamesIn(string folder)
        {
            List<string> l = new List<string>();
            try
            {
                if (!Directory.Exists(folder)) return l;
                foreach (string f in Directory.GetFiles(folder, "*.ini"))
                    if (IsProfileFile(f)) l.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { /* folder not readable: no profiles */ }
            l.Sort(StringComparer.CurrentCultureIgnoreCase);
            return l;
        }

        // A folder the user picked can hold other .ini files (desktop.ini, other apps' settings): list only
        // files that hold mouse or knob settings.
        static bool IsProfileFile(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if ((fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || fi.Length > 65536) return false;
                foreach (string raw in File.ReadLines(path))
                {
                    string line = raw.TrimStart();
                    if (line.StartsWith("Mouse.", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Knob.", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        // Moves profiles to another folder. One whose name is already taken there, or that could not be moved,
        // stays where it is. Returns the names that stayed.
        public static List<string> Move(IEnumerable<string> names, string from, string to)
        {
            List<string> stayed = new List<string>();
            Directory.CreateDirectory(to);
            foreach (string n in names)
            {
                string a = Path.Combine(from, n + ".ini"), b = Path.Combine(to, n + ".ini");
                try
                {
                    if (File.Exists(b)) { stayed.Add(n); continue; }
                    File.Copy(a, b);
                }
                catch { stayed.Add(n); continue; }
                try { File.Delete(a); } catch { }
            }
            return stayed;
        }

        static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                                              "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        // A name that works as a file name on Windows and Mac. Returns what is wrong, or null if it is fine.
        public static string Problem(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return L.T("Please type a name.");
            if (name.Length > 60) return L.T("Please use at most 60 characters.");
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(".") || name.StartsWith("."))
                return L.T("A name can't contain \\ / : * ? \" < > | or start or end with a dot.");
            if (Array.IndexOf(Reserved, name.ToUpperInvariant()) >= 0) return L.T("Windows reserves that name. Please choose another.");
            return null;
        }

        public static void Save(string name, Settings s) { SaveTo(PathOf(name), s); }

        public static void SaveTo(string path, Settings s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, s.ProfileText(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        // Loads a profile's mouse and knob settings into `into`. False if the file is missing or holds no settings.
        public static bool Load(string name, Settings into)
        {
            try { return Exists(name) && into.LoadProfile(PathOf(name)); }
            catch { return false; }
        }

        // Do the current settings equal what is saved in this profile?
        public static bool Matches(string name, Settings s)
        {
            Settings saved = s.Clone();
            return Load(name, saved) && saved.ProfileText() == s.ProfileText();
        }

        public static void Rename(string from, string to)
        {
            string a = PathOf(from), b = PathOf(to);
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {
                // only the case changes: go through a temporary name
                string tmp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
                File.Move(a, tmp);
                File.Move(tmp, b);
            }
            else File.Move(a, b);
        }

        // Moves the profile to the Recycle Bin, so a mistake can be undone.
        public static void Delete(string name)
        {
            FileSystem.DeleteFile(PathOf(name), UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }

        // Copies a profile file from elsewhere (for example one exported on another PC or a Mac).
        // Returns the name it was saved under; throws with a readable message if the file holds no settings.
        public static string Import(string file, Func<string, bool> confirmReplace)
        {
            Settings probe = new Settings();
            if (!probe.LoadProfile(file)) throw new InvalidDataException(L.T("That file is not a SilkyScroll profile."));
            string name = Path.GetFileNameWithoutExtension(file).Trim();
            if (Problem(name) != null) name = L.T("Imported profile");
            if (Exists(name) && !confirmReplace(name)) return null;
            Save(name, probe);
            return name;
        }

        public static void Export(string name, string file)
        {
            if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(PathOf(name)), StringComparison.OrdinalIgnoreCase)) return; // its own file
            File.Copy(PathOf(name), file, true);
        }
    }
}
