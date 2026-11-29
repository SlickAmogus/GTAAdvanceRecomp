using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;

namespace GTAAdvanceLauncher
{
    /// <summary>Updates from the GitHub releases of the game's repository
    /// (prereleases included). A release is a build when it has the
    /// <see cref="AssetName"/> zip; the build in this folder is named by
    /// version.txt, which every release zip carries.</summary>
    internal static class Updater
    {
        public const string Repo      = "SlickAmogus/GTAAdvanceRecomp";
        public const string AssetName = "GTAAdvance-win64.zip";
        public const string LauncherExe = "GTAAdvanceLauncher.exe";

        // Never replaced by an update: the player's own files.
        private static readonly string[] Keep =
        {
            "gta_online.ini", "gta_pc.ini", "config.ini", "input.ini", "rom.cfg", "bios.cfg",
            GameFiles.RomName, GameFiles.BiosName,
        };
        private static readonly string[] KeepExt = { ".sav", ".state", ".log", ".dmp" };

#pragma warning disable CS0649
        [DataContract]
        public sealed class Release
        {
            [DataMember(Name = "tag_name")]     public string Tag;
            [DataMember(Name = "name")]         public string Name;
            [DataMember(Name = "draft")]        public bool Draft;
            [DataMember(Name = "prerelease")]   public bool Prerelease;
            [DataMember(Name = "published_at")] public string Published;
            [DataMember(Name = "body")]         public string Body;
            [DataMember(Name = "html_url")]     public string Page;
            [DataMember(Name = "assets")]       public List<Asset> Assets;

            public Asset Zip => Assets?.FirstOrDefault(a => a.Name == AssetName);
        }

#pragma warning disable CS0649
        [DataContract]
        public sealed class Asset
        {
            [DataMember(Name = "name")]                 public string Name;
            [DataMember(Name = "size")]                 public long Size;
            [DataMember(Name = "browser_download_url")] public string Url;
        }

        public static string LocalVersion
        {
            get
            {
                try
                {
                    string p = Path.Combine(GameFiles.Dir, "version.txt");
                    return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
                }
                catch { return null; }
            }
        }

        private static HttpClient Client()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("GTAAdvanceLauncher/1.0");
            return c;
        }

        /// <summary>The newest build on the repository, or null when there is none.</summary>
        public static async Task<Release> LatestAsync()
        {
            using (var c = Client())
            {
                c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                string json = await c.GetStringAsync("https://api.github.com/repos/" + Repo + "/releases?per_page=30");
                var ser = new DataContractJsonSerializer(typeof(List<Release>));
                List<Release> all;
                using (var m = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    all = (List<Release>)ser.ReadObject(m);
                return all.Where(r => !r.Draft && r.Zip != null)
                          .OrderByDescending(r => r.Published ?? "")
                          .FirstOrDefault();
            }
        }

        public static bool IsNewer(Release r)
        {
            return r != null && !string.Equals(r.Tag, LocalVersion, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Downloads the release zip and puts its files in the game folder.
        /// Returns true when the launcher itself was replaced (restart it).</summary>
        public static async Task<bool> ApplyAsync(Release r, IProgress<double> progress)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "GTAAdvance-update-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using (var c = Client())
                using (var resp = await c.GetAsync(r.Zip.Url, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? r.Zip.Size;
                    using (var src = await resp.Content.ReadAsStreamAsync())
                    using (var dst = File.Create(tmp))
                    {
                        var buf = new byte[1 << 16];
                        long done = 0;
                        int n;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n);
                            done += n;
                            if (total > 0) progress.Report(0.9 * done / total);
                        }
                    }
                }
                return await Task.Run(() => Extract(tmp));
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        private static bool Extract(string zipPath)
        {
            bool launcherReplaced = false;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                // The zip holds one folder; its files go straight into ours.
                var exe = zip.Entries.FirstOrDefault(e => e.Name == GameFiles.GameExe)
                          ?? throw new InvalidDataException("the download has no " + GameFiles.GameExe);
                string prefix = exe.FullName.Substring(0, exe.FullName.Length - exe.Name.Length);
                string root = Path.GetFullPath(GameFiles.Dir);

                foreach (var e in zip.Entries)
                {
                    if (e.Name.Length == 0 || !e.FullName.StartsWith(prefix)) continue;
                    string rel = e.FullName.Substring(prefix.Length).Replace('/', Path.DirectorySeparatorChar);
                    string dest = Path.GetFullPath(Path.Combine(root, rel));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                    string name = Path.GetFileName(dest);
                    if (Keep.Any(k => k.Equals(rel, StringComparison.OrdinalIgnoreCase)) ||
                        KeepExt.Any(x => name.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
                        if (File.Exists(dest)) continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    if (name.Equals(LauncherExe, StringComparison.OrdinalIgnoreCase))
                    {
                        // A running exe cannot be overwritten, but it can be renamed.
                        string fresh = dest + ".new";
                        e.ExtractToFile(fresh, true);
                        if (File.Exists(dest) && FilesEqual(fresh, dest)) { File.Delete(fresh); continue; }
                        string old = dest + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        if (File.Exists(dest)) File.Move(dest, old);
                        File.Move(fresh, dest);
                        launcherReplaced = true;
                    }
                    else e.ExtractToFile(dest, true);
                }
            }
            return launcherReplaced;
        }

        private static bool FilesEqual(string a, string b)
        {
            return new FileInfo(a).Length == new FileInfo(b).Length &&
                   File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        }

        /// <summary>Left behind by a launcher that replaced itself.</summary>
        public static void CleanUp()
        {
            try
            {
                string old = Path.Combine(GameFiles.Dir, LauncherExe + ".old");
                if (File.Exists(old)) File.Delete(old);
            }
            catch { }
        }

        static Updater()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }
    }
}
