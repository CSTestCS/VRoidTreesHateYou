using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VRoidTreesHateYou.Installer
{
    /// <summary>Install / uninstall / avatar management, independent of the window.</summary>
    public static class InstallerCore
    {
        public static readonly string PluginRel = Path.Combine("BepInEx", "plugins", "VRoidTreesHateYou");
        public static readonly string ConfigRel = Path.Combine("BepInEx", "config", "com.vroidtreeshateyou.avatar.cfg");
        private static readonly int[] AppIds = { 4171850, 4307190 }; // full game, demo

        // ------------------------------------------------------------------ game folder

        public static bool IsGameDir(string dir)
        {
            try { return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) && Directory.GetDirectories(dir, "*_Data").Length > 0; }
            catch { return false; }
        }

        /// <summary>Looks the game up in every Steam library (full game first, then the demo).</summary>
        public static string FindGame()
        {
            foreach (var lib in SteamLibraries())
                foreach (var id in AppIds)
                {
                    try
                    {
                        var manifest = Path.Combine(lib, "steamapps", "appmanifest_" + id + ".acf");
                        if (!File.Exists(manifest)) continue;
                        var m = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"");
                        if (!m.Success) continue;
                        var dir = Path.Combine(lib, "steamapps", "common", m.Groups[1].Value);
                        if (IsGameDir(dir)) return dir;
                    }
                    catch { }
                }
            return null;
        }

        private static IEnumerable<string> SteamLibraries()
        {
            var roots = new List<string>();
            void AddReg(RegistryKey hive, string key, string value)
            {
                try
                {
                    using (var k = hive.OpenSubKey(key))
                        if (k?.GetValue(value) is string s && s.Length > 0) roots.Add(s.Replace('/', '\\'));
                }
                catch { }
            }
            AddReg(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            AddReg(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            AddReg(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                if (seen.Add(root)) yield return root;
                string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                string text = null;
                try { if (File.Exists(vdf)) text = File.ReadAllText(vdf); } catch { }
                if (text == null) continue;
                foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    var lib = m.Groups[1].Value.Replace(@"\\", @"\");
                    if (Directory.Exists(lib) && seen.Add(lib)) yield return lib;
                }
            }
        }

        public static bool IsGameRunning(string gameDir)
        {
            string full = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var file = p.MainModule?.FileName;
                    if (file != null && file.StartsWith(full, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { /* system processes cannot be inspected */ }
                finally { p.Dispose(); }
            }
            return false;
        }

        // ------------------------------------------------------------------ status

        public static string PluginDll(string gameDir) => Path.Combine(gameDir, PluginRel, "VRoidTreesHateYou.dll");
        public static string AvatarsDir(string gameDir) => Path.Combine(gameDir, PluginRel, "Avatars");
        public static bool IsBepInExInstalled(string gameDir) => File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.dll"));
        public static bool IsModInstalled(string gameDir) => File.Exists(PluginDll(gameDir));

        public static string InstalledVersion(string gameDir)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(PluginDll(gameDir)).FileVersion;
                return string.IsNullOrEmpty(v) ? "?" : TrimVersion(v);
            }
            catch { return null; }
        }

        public static string BundledVersion => TrimVersion(Assembly.GetExecutingAssembly().GetName().Version.ToString());

        private static string TrimVersion(string v) => v.EndsWith(".0") && v.Count(c => c == '.') == 3 ? v.Substring(0, v.Length - 2) : v;

        // ------------------------------------------------------------------ install

        /// <summary>Installs BepInEx (if missing) and the mod. Returns what was done.</summary>
        public static string Install(string gameDir)
        {
            var done = new List<string>();
            if (!IsBepInExInstalled(gameDir))
            {
                ExtractResource("bepinex_win.zip", gameDir);
                done.Add("installed the BepInEx mod loader");
            }
            bool update = IsModInstalled(gameDir);
            ExtractResource("plugin.zip", gameDir);
            done.Add(update ? "updated the avatar mod" : "installed the avatar mod");
            return char.ToUpper(done[0][0]) + string.Join(" and ", done).Substring(1) + ".";
        }

        private static void ExtractResource(string name, string dest)
        {
            string root = Path.GetFullPath(dest).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null) throw new InvalidOperationException("The setup program is missing " + name + ". Please download it again.");
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                    foreach (var entry in zip.Entries)
                    {
                        string path = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // never write outside the game folder
                        if (entry.FullName.EndsWith("/") || entry.Name.Length == 0)
                        {
                            Directory.CreateDirectory(path);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        entry.ExtractToFile(path, true);
                    }
            }
        }

        /// <summary>Removes the mod (backing up avatars), and BepInEx when no other mod uses it.</summary>
        public static string Uninstall(string gameDir)
        {
            var done = new List<string>();
            string plugin = Path.Combine(gameDir, PluginRel);
            if (Directory.Exists(plugin))
            {
                var avatars = ListAvatars(gameDir);
                if (avatars.Count > 0)
                {
                    string backup = BackupDir;
                    Directory.CreateDirectory(backup);
                    foreach (var a in avatars) File.Copy(a, Path.Combine(backup, Path.GetFileName(a)), true);
                    done.Add("your avatars were copied to " + backup);
                }
                Directory.Delete(plugin, true);
                string cfg = Path.Combine(gameDir, ConfigRel);
                if (File.Exists(cfg)) File.Delete(cfg);
                done.Insert(0, "Removed the avatar mod");
            }

            string plugins = Path.Combine(gameDir, "BepInEx", "plugins");
            bool otherMods = Directory.Exists(plugins) && Directory.EnumerateFileSystemEntries(plugins).Any();
            if (!otherMods && IsBepInExInstalled(gameDir))
            {
                foreach (var f in new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt" })
                {
                    string p = Path.Combine(gameDir, f);
                    if (File.Exists(p)) File.Delete(p);
                }
                string bep = Path.Combine(gameDir, "BepInEx");
                if (Directory.Exists(bep)) Directory.Delete(bep, true);
                done.Add("removed BepInEx");
            }
            else if (otherMods) done.Add("kept BepInEx because other mods use it");

            return done.Count == 0 ? "Nothing to remove." : string.Join("; ", done) + ".";
        }

        public static string BackupDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VRoidTreesHateYou Avatars");

        // ------------------------------------------------------------------ avatars

        public static List<string> ListAvatars(string gameDir)
        {
            string dir = AvatarsDir(gameDir);
            if (!Directory.Exists(dir)) return new List<string>();
            return Directory.GetFiles(dir)
                .Where(f => f.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Checks the file starts like a VRM/GLB so mistakes are caught before the game starts.</summary>
        public static bool LooksLikeVrm(string file)
        {
            try
            {
                using (var fs = File.OpenRead(file))
                {
                    var b = new byte[4];
                    return fs.Read(b, 0, 4) == 4 && b[0] == (byte)'g' && b[1] == (byte)'l' && b[2] == (byte)'T' && b[3] == (byte)'F';
                }
            }
            catch { return false; }
        }

        public static string AddAvatar(string gameDir, string file)
        {
            string dir = AvatarsDir(gameDir);
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, Path.GetFileName(file));
            if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                File.Copy(file, dest, true);
            SetActiveAvatar(gameDir, Path.GetFileName(dest));
            return dest;
        }

        public static void RemoveAvatar(string gameDir, string fileName)
        {
            string path = Path.Combine(AvatarsDir(gameDir), fileName);
            if (File.Exists(path)) File.Delete(path);
            if (string.Equals(GetActiveAvatar(gameDir), fileName, StringComparison.OrdinalIgnoreCase))
                SetActiveAvatar(gameDir, "");
        }

        /// <summary>The avatar the mod will use: the configured one, else the first in the folder.</summary>
        public static string GetActiveAvatar(string gameDir)
        {
            string cfg = Path.Combine(gameDir, ConfigRel);
            try
            {
                if (File.Exists(cfg))
                {
                    var m = Regex.Match(File.ReadAllText(cfg), @"^AvatarFile = (.*)$", RegexOptions.Multiline);
                    string name = m.Success ? m.Groups[1].Value.Trim() : "";
                    if (name.Length > 0 && File.Exists(Path.Combine(AvatarsDir(gameDir), name))) return name;
                }
            }
            catch { }
            var first = ListAvatars(gameDir).FirstOrDefault();
            return first != null ? Path.GetFileName(first) : null;
        }

        /// <summary>Writes AvatarFile into the mod's config (created if the game has not run yet).</summary>
        public static void SetActiveAvatar(string gameDir, string fileName)
        {
            string cfg = Path.Combine(gameDir, ConfigRel);
            Directory.CreateDirectory(Path.GetDirectoryName(cfg));
            string line = "AvatarFile = " + fileName;
            if (File.Exists(cfg))
            {
                string text = File.ReadAllText(cfg);
                if (Regex.IsMatch(text, @"^AvatarFile = .*$", RegexOptions.Multiline))
                    text = Regex.Replace(text, @"^AvatarFile = .*?(\r?)$", line + "$1", RegexOptions.Multiline);
                else if (text.Contains("[1. General]"))
                    text = text.Replace("[1. General]", "[1. General]\r\n\r\n" + line);
                else
                    text = "[1. General]\r\n\r\n" + line + "\r\n\r\n" + text;
                File.WriteAllText(cfg, text);
            }
            else
            {
                // BepInEx keeps this value and adds the remaining settings on the first launch.
                File.WriteAllText(cfg, "[1. General]\r\n\r\n" + line + "\r\n");
            }
        }
    }
}
