using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace GTAAdvanceLauncher
{
    /// <summary>The game folder: the files the player supplies (ROM, BIOS) and the
    /// settings the launcher shares with the game.</summary>
    internal static class GameFiles
    {
        public static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;

        // game.toml in the release names these two, relative to the game folder.
        public const string RomName  = "GTAAdvance.gba";
        public const string BiosName = "gba_bios.bin";
        public const string GameExe  = "GTAAdvanceRecomp.exe";

        public const string RomSha1  = "742fc0062ad930253ffea449953061381577649e";
        public const string BiosSha1 = "300c20df6731a33952ded8c436f7f186d25d3492";
        public const int    BiosSize = 16384;
        public const string DefaultServer = "server.sh1pc.com:27889";

        public static string RomPath  => Path.Combine(Dir, RomName);
        public static string BiosPath => Path.Combine(Dir, BiosName);

        public static string Sha1(byte[] data)
        {
            using (var h = SHA1.Create())
                return string.Concat(h.ComputeHash(data).Select(b => b.ToString("x2")));
        }

        public static bool RomReady()  => FileMatches(RomPath, RomSha1);
        public static bool BiosReady() => FileMatches(BiosPath, BiosSha1);

        private static bool FileMatches(string path, string sha1)
        {
            try { return File.Exists(path) && Sha1(File.ReadAllBytes(path)) == sha1; }
            catch { return false; }
        }

        /// <summary>Copies a ROM (a .gba, or a .zip holding one) into the game folder
        /// when it is the right cartridge. Returns null, or what is wrong.</summary>
        public static string InstallRom(string source)
        {
            byte[] data;
            try { data = ReadRom(source); }
            catch (Exception e) { return "Could not read the file: " + e.Message; }
            if (data == null) return "There is no .gba file in that archive.";
            if (Sha1(data) != RomSha1)
                return "That is not the cartridge this build needs: Grand Theft Auto Advance (USA), " +
                       "16 MiB, SHA-1 " + RomSha1 + ". The file you picked has SHA-1 " + Sha1(data) + ".";
            File.WriteAllBytes(RomPath, data);
            return null;
        }

        private static byte[] ReadRom(string source)
        {
            if (!source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                return File.ReadAllBytes(source);
            using (var zip = ZipFile.OpenRead(source))
            {
                var entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".gba", StringComparison.OrdinalIgnoreCase));
                if (entry == null) return null;
                using (var s = entry.Open())
                using (var m = new MemoryStream())
                {
                    s.CopyTo(m);
                    return m.ToArray();
                }
            }
        }

        public static string InstallBios(string source)
        {
            byte[] data;
            try { data = File.ReadAllBytes(source); }
            catch (Exception e) { return "Could not read the file: " + e.Message; }
            if (data.Length != BiosSize)
                return "A GBA BIOS dump is exactly 16384 bytes; that file has " + data.Length + ".";
            if (Sha1(data) != BiosSha1)
                return "That BIOS dump is not the one the game expects (SHA-1 " + BiosSha1 + ").";
            File.WriteAllBytes(BiosPath, data);
            return null;
        }

        /// <summary>A first start next to a ROM or BIOS someone already put in the
        /// folder under another name: take it.</summary>
        public static void AdoptLooseFiles()
        {
            try
            {
                if (!RomReady())
                    foreach (var f in Directory.GetFiles(Dir, "*.gba"))
                        if (!f.Equals(RomPath, StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length <= 32 << 20 &&
                            InstallRom(f) == null) break;
                if (!BiosReady())
                    foreach (var f in Directory.GetFiles(Dir, "*.bin"))
                        if (!f.Equals(BiosPath, StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length == BiosSize &&
                            InstallBios(f) == null) break;
            }
            catch { }
        }
    }

    /// <summary>A key=value settings file, rewritten in place: other lines and keys
    /// the launcher does not know about are kept.</summary>
    internal sealed class IniFile
    {
        private readonly string _path;
        private readonly List<string> _lines = new List<string>();

        public IniFile(string name)
        {
            _path = Path.Combine(GameFiles.Dir, name);
            try { if (File.Exists(_path)) _lines.AddRange(File.ReadAllLines(_path)); } catch { }
        }

        private int Find(string key)
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                int eq = _lines[i].IndexOf('=');
                if (eq > 0 && _lines[i].Substring(0, eq).Trim() == key) return i;
            }
            return -1;
        }

        public string Get(string key, string fallback)
        {
            int i = Find(key);
            if (i < 0) return fallback;
            string v = _lines[i].Substring(_lines[i].IndexOf('=') + 1).Trim();
            return v.Length == 0 ? fallback : v;
        }

        public int GetInt(string key, int fallback)
        {
            return int.TryParse(Get(key, ""), out int v) ? v : fallback;
        }

        public void Set(string key, string value)
        {
            int i = Find(key);
            if (i < 0) _lines.Add(key + "=" + value);
            else _lines[i] = key + "=" + value;
        }

        public void Save()
        {
            try { File.WriteAllLines(_path, _lines, new UTF8Encoding(false)); } catch { }
        }
    }
}
