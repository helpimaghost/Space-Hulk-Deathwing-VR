using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using Microsoft.Win32;

namespace SHDVRInstaller
{
    static class Config
    {
        public const string DefaultGameDir = @"C:\Program Files (x86)\Steam\steamapps\common\Space Hulk Deathwing - Enhanced Edition";

        // VR mod: latest GitHub release of this repo (assets SpaceHulkGame-Win64-Shipping.zip + uevr*.zip).
        public const string GitHubRepo = "helpimaghost/Space-Hulk-Deathwing-VR";
        public const string ProfileAsset = "SpaceHulkGame-Win64-Shipping.zip";

        public const string LlodNexusUrl = "https://www.nexusmods.com/spacehulkdeathwing/mods/13?tab=files";
        public const string TexturesNexusUrl = "https://www.nexusmods.com/spacehulkdeathwing/mods/68?tab=files";

        public const string SteamAppId = "816090";

        // Update checks: the launcher's own release (its name carries the version, "Launcher 0.4") and LLoD's Nexus page.
        public const string LauncherTag = "Launcher";
        // The UEVR build (injector + patched backend) always comes from this release's uevr*.zip.
        public const string UevrTag = "build";
        public const int NexusGameId = 4221;
        public const int LlodModId = 13;
        public const int TexturesModId = 68;
        public const string GameProcess = "SpaceHulkGame-Win64-Shipping";
        public const string InjectorProcess = "UEVRInjector";
    }

    delegate void Log(string line);

    sealed class GamePaths
    {
        public readonly string Game, Roaming, Local;

        public GamePaths(string game, string roaming, string local)
        {
            Game = game.Trim().TrimEnd('\\', '/');
            Roaming = roaming;
            Local = local;
        }

        public static GamePaths ForUser(string game) => new GamePaths(game,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

        public string Win64 => Path.Combine(Game, @"SpaceHulkGame\Binaries\Win64");
        public string ShippingExe => Path.Combine(Win64, Config.GameProcess + ".exe");
        public string LauncherExe => Path.Combine(Game, "SpaceHulkGame.exe");
        public string Paks => Path.Combine(Game, @"SpaceHulkGame\Content\Paks");
        public string Mods => Path.Combine(Paks, "~mods");
        public string Llod => Path.Combine(Paks, "~LastLightOfDawn");
        public string Staging => Path.Combine(Game, "_SHDVR_staging");
        public string Profile => Path.Combine(Roaming, "UnrealVRMod", Config.GameProcess);
        public string Scripts => Path.Combine(Profile, "scripts");
        public string UserScript => Path.Combine(Profile, "user_script.txt");
        public string EngineIni => Path.Combine(Local, @"SpaceHulkEnhanced\Saved\Config\WindowsNoEditor\Engine.ini");
        public string GameUserSettingsIni => Path.Combine(Local, @"SpaceHulkEnhanced\Saved\Config\WindowsNoEditor\GameUserSettings.ini");
        public string InputIni => Path.Combine(Local, @"SpaceHulkEnhanced\Saved\Config\WindowsNoEditor\Input.ini");
        /// <summary>The game's own options save. It holds the key bindings the game applies at startup, over Input.ini.</summary>
        public string UserSave => Path.Combine(Local, @"SpaceHulkEnhanced\Saved\SaveGames\PersistentUserSave.sav");
        public string Data => Path.Combine(Local, "SpaceHulkDeathwingVR");
        public string Uevr => Path.Combine(Data, "UEVR");
        /// <summary>The flatscreen copy of UEVR's backend: the same DLLs without the VR runtime loaders, so UEVR starts no VR.</summary>
        public string UevrFlat => Path.Combine(Data, "UEVR-flat");
        public string Injector => Path.Combine(Uevr, "UEVRInjector.exe");
        public string Downloads => Path.Combine(Data, "downloads");
        public string Backups => Path.Combine(Data, "backup");
        public string Quarantine => Path.Combine(Data, "quarantine");

        public bool GameValid => Game.Length > 0 && File.Exists(ShippingExe);
    }

    /// <summary>installer.ini + the list of files the VR mod install wrote, both under %LOCALAPPDATA%\SpaceHulkDeathwingVR.</summary>
    sealed class Settings
    {
        readonly string dir;
        public string GamePath = Config.DefaultGameDir;
        public string VrVersion = "";
        public string DlssPercent = Dlss.NativePercent;
        public bool InjectorOpenXrSet;
        public string DlssAsset = "";
        public string FsrAsset = "";
        public string HapticsAsset = "";
        public string UevrAsset = "";
        public string TexturePreset = TextureBudget.Default;
        /// <summary>The launcher's cards folded to their toggles (vr, llod, textures, haptics).</summary>
        public readonly HashSet<string> CollapsedCards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public Settings(string dataDir) { dir = dataDir; }
        string IniPath => Path.Combine(dir, "installer.ini");
        string FilesPath => Path.Combine(dir, "vrmod-files.txt");

        public void Load()
        {
            if (!File.Exists(IniPath)) return;
            foreach (var line in File.ReadAllLines(IniPath))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                if (k == "GamePath" && v.Length > 0) GamePath = v;
                else if (k == "VrVersion") VrVersion = v;
                else if (k == "DlssPercent" && Dlss.IndexOf(v) >= 0) DlssPercent = Dlss.Percents[Dlss.IndexOf(v)];
                else if (k == "InjectorOpenXrSet") InjectorOpenXrSet = v == "1";
                else if (k == "DlssAsset") DlssAsset = v;
                else if (k == "FsrAsset") FsrAsset = v;
                else if (k == "HapticsAsset") HapticsAsset = v;
                else if (k == "UevrAsset") UevrAsset = v;
                else if (k == "TexturePreset" && TextureBudget.Find(v) != null) TexturePreset = v;
                else if (k == "CollapsedCards") CollapsedCards.UnionWith(v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(IniPath, "GamePath=" + GamePath + "\r\nVrVersion=" + VrVersion + "\r\nDlssPercent=" + DlssPercent +
                "\r\nInjectorOpenXrSet=" + (InjectorOpenXrSet ? "1" : "0") + "\r\nDlssAsset=" + DlssAsset + "\r\nFsrAsset=" + FsrAsset +
                "\r\nHapticsAsset=" + HapticsAsset + "\r\nUevrAsset=" + UevrAsset + "\r\nTexturePreset=" + TexturePreset +
                "\r\nCollapsedCards=" + string.Join(",", CollapsedCards.OrderBy(c => c)) + "\r\n");
        }

        public List<string> ReadVrFiles() =>
            File.Exists(FilesPath) ? File.ReadAllLines(FilesPath).Where(l => l.Length > 0).ToList() : new List<string>();

        public void WriteVrFiles(IEnumerable<string> files)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllLines(FilesPath, files);
        }

        string DlssFilesPath => Path.Combine(dir, "dlss-files.txt");

        public List<string> ReadDlssFiles() =>
            File.Exists(DlssFilesPath) ? File.ReadAllLines(DlssFilesPath).Where(l => l.Length > 0).ToList() : new List<string>();

        public void WriteDlssFiles(IEnumerable<string> files)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllLines(DlssFilesPath, files);
        }

        string FsrFilesPath => Path.Combine(dir, "fsr-files.txt");

        public List<string> ReadFsrFiles() =>
            File.Exists(FsrFilesPath) ? File.ReadAllLines(FsrFilesPath).Where(l => l.Length > 0).ToList() : new List<string>();

        public void WriteFsrFiles(IEnumerable<string> files)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllLines(FsrFilesPath, files);
        }

        string HapticsFilesPath => Path.Combine(dir, "haptics-files.txt");

        public List<string> ReadHapticsFiles() =>
            File.Exists(HapticsFilesPath) ? File.ReadAllLines(HapticsFilesPath).Where(l => l.Length > 0).ToList() : new List<string>();

        public void WriteHapticsFiles(IEnumerable<string> files)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllLines(HapticsFilesPath, files);
        }

        string BuiltTexturesPath => Path.Combine(dir, "textures-built-here.txt");

        /// <summary>
        /// Texture paks built on this PC (the author's own builds, installed before they go up on Nexus), as
        /// <see cref="Updates.BuiltKey"/> fingerprints. Written by textures\work\mark_built.py; players never have the file.
        /// Lines are "pak name TAB length TAB modified (Unix seconds, UTC)"; # starts a comment.
        /// </summary>
        public HashSet<string> ReadBuiltTextures()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(BuiltTexturesPath)) return set;
                foreach (var line in File.ReadAllLines(BuiltTexturesPath))
                {
                    var p = line.Split('\t');
                    if (p.Length >= 3 && !line.StartsWith("#")) set.Add(p[0].Trim() + "|" + p[1].Trim() + "|" + p[2].Trim());
                }
            }
            catch { }
            return set;
        }

        string ScriptManifestPath => Path.Combine(dir, "scripts-manifest.txt");

        /// <summary>The release's scripts as "sha256 name" lines: name -> sha256. Null before the first install that kept one.</summary>
        public Dictionary<string, string> ReadScriptManifest()
        {
            if (!File.Exists(ScriptManifestPath)) return null;
            var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(ScriptManifestPath))
            {
                int sp = line.IndexOf(' ');
                if (sp > 0) m[line.Substring(sp + 1)] = line.Substring(0, sp);
            }
            return m;
        }

        public void WriteScriptManifest(Dictionary<string, string> scripts)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllLines(ScriptManifestPath, scripts.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => k.Value + " " + k.Key));
        }
    }

    static class Util
    {
        public static bool GameRunning() => Process.GetProcessesByName(Config.GameProcess).Length > 0;

        public static string Size(long bytes) =>
            bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0") + " GB" : (bytes / (double)(1L << 20)).ToString("0.0") + " MB";

        public static bool IsUnder(string path, string root) =>
            Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        public static string Sha1(Stream s) { using (var h = SHA1.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant(); }

        public static string Sha1File(string path) { using (var s = File.OpenRead(path)) return Sha1(s); }

        public static string Sha256File(string path)
        {
            using (var s = File.OpenRead(path)) using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        public static bool SameFile(string a, string b) =>
            new FileInfo(a).Length == new FileInfo(b).Length && Sha1File(a) == Sha1File(b);

        public static void ClearReadOnly(string path)
        {
            var attr = File.GetAttributes(path);
            if ((attr & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
        }

        public static void DeleteFile(string path)
        {
            if (!File.Exists(path)) return;
            ClearReadOnly(path);
            File.Delete(path);
        }

        /// <summary>Copy that also replaces read-only files (LLoD ships its exe and movies read-only).</summary>
        public static void CopyOver(string src, string dest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            if (File.Exists(dest)) ClearReadOnly(dest);
            File.Copy(src, dest, true);
            ClearReadOnly(dest);
        }

        /// <summary>Extended-length form (\\?\C:\...): unpacked mod archives nest deep enough to pass 260 characters.</summary>
        public static string Long(string path) => path.StartsWith(@"\\?\") ? path : @"\\?\" + Path.GetFullPath(path);

        public static void DeleteDir(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) ClearReadOnly(f);
            Directory.Delete(dir, true);
        }

        /// <summary>Copy with progress; same-volume callers should move instead.</summary>
        public static void CopyFile(string src, string dest, Action<double> progress)
        {
            var buf = new byte[4 << 20];
            using (var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            using (var o = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                long total = i.Length, done = 0;
                int n;
                while ((n = i.Read(buf, 0, buf.Length)) > 0)
                {
                    o.Write(buf, 0, n);
                    done += n;
                    progress(total == 0 ? 1 : done / (double)total);
                }
            }
        }
    }

    static class Http
    {
        static Http() { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }

        static HttpWebRequest Request(string url, string accept)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "SpaceHulkDeathwingVR-Launcher";
            r.Accept = accept;
            r.AllowAutoRedirect = true;
            r.Timeout = 30000;
            r.ReadWriteTimeout = 60000;
            return r;
        }

        public static string GetString(string url)
        {
            using (var resp = Request(url, "application/vnd.github+json").GetResponse())
            using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return rd.ReadToEnd();
        }

        public static string PostJson(string url, string json)
        {
            var r = Request(url, "application/json");
            r.Method = "POST";
            r.ContentType = "application/json";
            var body = Encoding.UTF8.GetBytes(json);
            using (var o = r.GetRequestStream()) o.Write(body, 0, body.Length);
            using (var resp = r.GetResponse())
            using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return rd.ReadToEnd();
        }

        public static void Download(string url, string dest, Action<double> progress)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            string part = dest + ".part";
            using (var resp = Request(url, "application/octet-stream").GetResponse())
            using (var i = resp.GetResponseStream())
            using (var o = new FileStream(part, FileMode.Create, FileAccess.Write))
            {
                long total = resp.ContentLength, done = 0;
                var buf = new byte[1 << 16];
                int n;
                while ((n = i.Read(buf, 0, buf.Length)) > 0)
                {
                    o.Write(buf, 0, n);
                    done += n;
                    if (total > 0) progress(done / (double)total);
                }
            }
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(part, dest);
        }
    }

    /// <summary>
    /// A GitHub release carries SpaceHulkGame-Win64-Shipping.zip (UEVR profile export: EXTRAS/*.pak -> ~mods, EXTRAS/Engine.ini ->
    /// user Engine.ini, the rest -> %APPDATA%\UnrealVRMod\SpaceHulkGame-Win64-Shipping) and uevr*.zip (the UEVR build ->
    /// %LOCALAPPDATA%\SpaceHulkDeathwingVR\UEVR). A release without a UEVR zip takes it from the newest release that has one.
    /// </summary>
    static class VrMod
    {
        public sealed class Asset
        {
            public string Name, Url, Digest, Updated;
            public long Size;
            /// <summary>Changes whenever the file is replaced on GitHub.</summary>
            public string Key => Name + "|" + (Digest ?? Size + "|" + Updated);
        }
        public sealed class Release { public string Tag; public Asset Profile, Uevr; }

        static bool IsProfile(string name) => name.Equals(Config.ProfileAsset, StringComparison.OrdinalIgnoreCase);
        static bool IsUevr(string name) =>
            name.StartsWith("uevr", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        internal static object Api(string repo, string path)
        {
            string json;
            try { json = Http.GetString("https://api.github.com/repos/" + repo + path); }
            catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
            {
                throw new Exception("No release found at github.com/" + repo + ".");
            }
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
        }

        internal static Asset Find(Dictionary<string, object> release, Func<string, bool> match)
        {
            foreach (Dictionary<string, object> a in (object[])release["assets"])
                if (match((string)a["name"]))
                    return new Asset
                    {
                        Name = (string)a["name"], Url = (string)a["browser_download_url"], Size = Convert.ToInt64(a["size"]),
                        Digest = a.TryGetValue("digest", out var d) ? d as string : null,
                        Updated = a.TryGetValue("updated_at", out var u) ? u as string : null,
                    };
            return null;
        }

        /// <summary>
        /// The profile zip from the newest published release that carries it (not /releases/latest: other releases, the
        /// launcher's own for one, can be newer), and the UEVR build from the release tagged "build", always.
        /// </summary>
        public static Release GetLatest(string repo)
        {
            var all = ((object[])Api(repo, "/releases?per_page=100")).Cast<Dictionary<string, object>>().ToList();
            var releases = all
                .Where(r => !(r["draft"] is bool d && d) && !(r["prerelease"] is bool pre && pre))
                .OrderByDescending(r => r["published_at"] as string ?? "", StringComparer.Ordinal)
                .ToList();
            var latest = releases.FirstOrDefault(r => Find(r, IsProfile) != null)
                ?? throw new Exception("No release at github.com/" + repo + " has " + Config.ProfileAsset + ".");
            var build = all.FirstOrDefault(r => string.Equals(r["tag_name"] as string, Config.UevrTag, StringComparison.OrdinalIgnoreCase));
            return new Release
            {
                Tag = (string)latest["tag_name"],
                Profile = Find(latest, IsProfile),
                Uevr = (build == null ? null : Find(build, IsUevr))
                    ?? throw new Exception("The release tagged \"" + Config.UevrTag + "\" at github.com/" + repo + " has no UEVR zip."),
            };
        }

        public static string Download(GamePaths p, Asset a, Action<double> progress)
        {
            string dest = Path.Combine(p.Downloads, a.Name);
            Http.Download(a.Url, dest, progress);
            return dest;
        }

        const string InjectorName = "UEVRInjector.exe";

        static string InjectorEntry(ZipArchive zip) =>
            zip.Entries.Select(e => Norm(e.FullName)).FirstOrDefault(n => n.EndsWith(InjectorName, StringComparison.OrdinalIgnoreCase)
                && (n.Length == InjectorName.Length || n[n.Length - InjectorName.Length - 1] == '/'));

        public static bool IsUevrZip(string zipPath)
        {
            using (var zip = ZipFile.OpenRead(zipPath)) return InjectorEntry(zip) != null;
        }

        /// <summary>uevrZip may be null: the UEVR build already installed stays. profileZip may be null: only UEVR is replaced.</summary>
        public static void Install(GamePaths p, Settings s, string profileZip, string uevrZip, string version, Log log, Action<double> progress)
        {
            FlatMode.Leave(p, log); // VR-only paks a flatscreen game left renamed go back first, so the install sees them
            string backupDir = Path.Combine(p.Backups, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var previous = s.ReadVrFiles();
            var installed = new List<string>();
            int backedUp = 0;
            var switchedOff = ScriptToggle.All.Where(t => t.Installed(p) && !t.On(p)).ToList(); // stay off through the update
            var arriving = ScriptToggle.All.Where(t => !t.Installed(p)).ToList();                  // a DefaultOff one lands off

            void Put(ZipArchiveEntry e, string root, string dest, string backupName)
            {
                dest = Path.GetFullPath(dest.Replace('/', '\\'));
                if (!Util.IsUnder(dest, root)) throw new Exception("Unsafe path in release zip: " + e.FullName);
                // Profile files and Engine.ini can hold the user's own settings: keep a copy of anything we change
                // (a script switched off by its toggle included).
                string current = File.Exists(dest) ? dest : File.Exists(dest + ScriptToggle.Off) ? dest + ScriptToggle.Off : null;
                if (backupName != null && current != null && !SameContent(current, e))
                {
                    string bak = Path.Combine(backupDir, backupName);
                    Directory.CreateDirectory(Path.GetDirectoryName(bak));
                    File.Copy(current, bak, true);
                    backedUp++;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                e.ExtractToFile(dest, true);
                installed.Add(dest);
            }

            using (var profile = profileZip == null ? null : ZipFile.OpenRead(profileZip))
            using (var uevr = uevrZip == null ? null : ZipFile.OpenRead(uevrZip))
            {
                var profileEntries = profile == null ? new List<ZipArchiveEntry>() : profile.Entries.Where(e => e.Name.Length > 0).ToList();
                if (profile != null && !profileEntries.Any(e => Norm(e.FullName).Equals("config.txt", StringComparison.OrdinalIgnoreCase)))
                    throw new Exception(Path.GetFileName(profileZip) + " is not a UEVR profile export (no config.txt).");
                if (profile == null) installed.AddRange(previous.Where(f => !Util.IsUnder(f, p.Uevr))); // the profile and its paks stay

                var uevrEntries = new List<ZipArchiveEntry>();
                string uevrPrefix = "";
                if (uevr != null)
                {
                    string injector = InjectorEntry(uevr);
                    if (injector == null) throw new Exception(Path.GetFileName(uevrZip) + " is not a UEVR build (no " + InjectorName + ").");
                    uevrPrefix = injector.Substring(0, injector.Length - InjectorName.Length);
                    uevrEntries = uevr.Entries.Where(e => e.Name.Length > 0 && Norm(e.FullName).StartsWith(uevrPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
                }
                else installed.AddRange(previous.Where(f => Util.IsUnder(f, p.Uevr) && File.Exists(f)));

                int total = uevrEntries.Count + profileEntries.Count, done = 0, hapticsSkipped = 0;
                foreach (var e in uevrEntries)
                {
                    Put(e, p.Uevr, Path.Combine(p.Uevr, Norm(e.FullName).Substring(uevrPrefix.Length)), null);
                    progress(++done / (double)total);
                }
                foreach (var e in profileEntries)
                {
                    string rel = Norm(e.FullName);
                    // The haptics package's files belong to its own card: a profile zip that carries them must not overwrite them.
                    if (Haptics.Owns(rel)) hapticsSkipped++;
                    else if (rel.StartsWith("EXTRAS/", StringComparison.OrdinalIgnoreCase))
                    {
                        string sub = rel.Substring(7);
                        if (sub.Contains("/")) { }
                        else if (PakToggle.For(sub) is PakToggle toggle) Put(e, p.Mods, toggle.InstallPath(p), null);
                        else if (sub.EndsWith(".pak", StringComparison.OrdinalIgnoreCase)) Put(e, p.Mods, Path.Combine(p.Mods, sub), null);
                        else if (sub.Equals("Engine.ini", StringComparison.OrdinalIgnoreCase)) Put(e, Path.GetDirectoryName(p.EngineIni), p.EngineIni, "Engine.ini");
                        // readme etc. are skipped; DLSS comes from its own release (Dlss.GetPackage)
                    }
                    else
                    {
                        rel = ScriptToggle.LiveName(rel);
                        Put(e, p.Profile, Path.Combine(p.Profile, rel), Path.Combine("profile", rel.Replace('/', '\\')));
                    }
                    progress(++done / (double)total);
                }
                if (hapticsSkipped > 0) log("Skipped " + hapticsSkipped + " " + Haptics.Title + " file(s) in the VR zip; that package installs them.");
            }

            // Files the previous version installed that this one no longer ships (renamed scripts would otherwise keep running).
            foreach (var old in previous.Except(installed, StringComparer.OrdinalIgnoreCase))
            {
                // A pak's checkbox (Tourist Mode, Hide Hood) renames it, so the listed name may not be the one on disk.
                var toggled = PakToggle.All.FirstOrDefault(t => t.IsPak(old));
                if (toggled != null) { if (!installed.Any(toggled.IsPak)) toggled.Remove(p, log); continue; }
                if (!File.Exists(old) && File.Exists(old + ScriptToggle.Off))
                {
                    // not when this release ships it under that name (1.27 shipped ZZ_Seated.lua.disabled: it was deleted here)
                    if (!installed.Contains(old + ScriptToggle.Off, StringComparer.OrdinalIgnoreCase))
                    { Util.DeleteFile(old + ScriptToggle.Off); log("Removed " + old + ScriptToggle.Off); }
                    continue;
                }
                if (!File.Exists(old) || Util.IsUnder(old, p.Win64)) continue; // next to the exe = DLSS, which has its own list
                if (Util.IsUnder(old, p.Profile) && Haptics.Owns(old.Substring(Path.GetFullPath(p.Profile).TrimEnd('\\').Length + 1))) continue;
                if (Util.IsUnder(old, p.Profile))
                {
                    string bak = Path.Combine(backupDir, "profile", old.Substring(Path.GetFullPath(p.Profile).TrimEnd('\\').Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(bak));
                    File.Copy(old, bak, true);
                    backedUp++;
                }
                File.Delete(old);
                log("Removed " + old);
            }

            s.WriteVrFiles(installed);
            if (profileZip != null)
            {
                ScriptCheck.Record(p, s, installed);
                foreach (var t in switchedOff.Concat(arriving.Where(t => t.DefaultOff)).Where(t => t.Installed(p))) t.SetEnabled(p, false, log);
                s.VrVersion = version;
            }
            s.Save();
            log("Installed " + installed.Count + " files: UEVR to " + p.Uevr + ", profile to " + p.Profile + ", paks to " + p.Mods);
            if (backedUp > 0) log("Your previous versions of " + backedUp + " changed file(s) were saved to " + backupDir);
        }

        static string Norm(string zipName) => zipName.Replace('\\', '/').TrimStart('/');

        internal static bool SameContent(string file, ZipArchiveEntry e)
        {
            if (new FileInfo(file).Length != e.Length) return false;
            using (var a = File.OpenRead(file))
            using (var b = e.Open())
                return Util.Sha1(a) == Util.Sha1(b);
        }
    }

    /// <summary>
    /// The scripts UEVR runs at startup: every .lua directly in the profile's scripts folder (one in a subfolder runs only when a
    /// script loads it). The VR release defines that set; each install records it with every file's SHA-256. Install and Update
    /// enforce it: a script the release does not ship is moved to the quarantine folder (the few known to break the mod are
    /// deleted), and an edited or missing one is put back from the release, the edited copy going to the backup folder first.
    /// Launch only reports, so whatever is changed after an update stays as it is.
    /// </summary>
    static class ScriptCheck
    {
        /// <summary>Development diagnostics that hook the spawn functions the mod's scripts call from Lua, so every Lua spawn fails.</summary>
        static readonly string[] KnownBad = { "ZZ_SpawnTrace.lua", "ZZ_AlertProbe.lua", "ZZ_ClawGuard.lua" };

        public sealed class Result
        {
            public readonly List<string> Extra = new List<string>(), Changed = new List<string>(), Missing = new List<string>();
            public bool Clean => Count == 0;
            public int Count => Extra.Count + Changed.Count + Missing.Count;

            public override string ToString() => string.Join("; ", new[]
            {
                Extra.Count > 0 ? "not in the release: " + string.Join(", ", Extra) : null,
                Changed.Count > 0 ? "edited: " + string.Join(", ", Changed) : null,
                Missing.Count > 0 ? "missing: " + string.Join(", ", Missing) : null,
            }.Where(x => x != null));
        }

        public static bool Runs(GamePaths p, string path) =>
            path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(p.Scripts).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        // (*.lua alone would also match *.luac and the like: a three-letter wildcard extension matches longer ones.)
        static List<string> OnDisk(GamePaths p) =>
            Directory.Exists(p.Scripts) ? Directory.GetFiles(p.Scripts).Where(f => Runs(p, f)).ToList() : new List<string>();

        /// <summary>
        /// name -> SHA-256 of the release's scripts. Installed before the launcher kept hashes: the names from the install list, with
        /// no hash. Null when the launcher never installed the VR mod here, so there is nothing to compare with.
        /// </summary>
        static Dictionary<string, string> Expected(GamePaths p, Settings s)
        {
            var m = s.ReadScriptManifest();
            if (m != null) return m;
            var names = s.ReadVrFiles().Where(f => Runs(p, f)).Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return names.Count == 0 ? null : names.ToDictionary(n => n, n => "", StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>After a VR install: the scripts it wrote (a toggle's script may already be switched off again).</summary>
        public static void Record(GamePaths p, Settings s, IEnumerable<string> installed) =>
            s.WriteScriptManifest(installed.Where(f => Runs(p, f) && Present(p, Path.GetFileName(f)) != null).Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(Path.GetFileName, f => Util.Sha256File(Present(p, Path.GetFileName(f))), StringComparer.OrdinalIgnoreCase));

        public static Result Check(GamePaths p, Settings s)
        {
            var r = new Result();
            var expected = Expected(p, s);
            if (expected == null) return r;
            foreach (var f in OnDisk(p))
                if (!expected.ContainsKey(Path.GetFileName(f))) r.Extra.Add(Path.GetFileName(f));
            foreach (var kv in expected.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                string f = Present(p, kv.Key);
                if (f == null) r.Missing.Add(kv.Key);
                else if (kv.Value.Length > 0 && !kv.Value.Equals(Util.Sha256File(f), StringComparison.OrdinalIgnoreCase)) r.Changed.Add(kv.Key);
            }
            return r;
        }

        /// <summary>A release script on disk: running, or switched off by its toggle (name.lua.disabled); null when it is gone.</summary>
        static string Present(GamePaths p, string name)
        {
            string f = Path.Combine(p.Scripts, name);
            if (File.Exists(f)) return f;
            return ScriptToggle.Owns(name) && File.Exists(f + ScriptToggle.Off) ? f + ScriptToggle.Off : null;
        }

        /// <summary>Whether Update needs the profile zip to put scripts back (or, installed before hashes were kept, to record them).</summary>
        public static bool NeedsRelease(GamePaths p, Settings s, Result r) =>
            r.Changed.Count > 0 || r.Missing.Count > 0 || (s.ReadScriptManifest() == null && Expected(p, s) != null);

        /// <summary>
        /// Update with the release already installed: every script the profile zip ships is made to match it (an edited copy goes to
        /// the backup folder first), and the manifest is recorded from the zip. Nothing else in the profile is touched.
        /// </summary>
        public static void Restore(GamePaths p, Settings s, string profileZip, Log log)
        {
            string backupDir = Path.Combine(p.Backups, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var written = new List<string>();
            using (var zip = ZipFile.OpenRead(profileZip))
                foreach (var e in zip.Entries)
                {
                    string rel = ScriptToggle.LiveName(e.FullName.Replace('\\', '/').TrimStart('/'));
                    if (!rel.StartsWith("scripts/", StringComparison.OrdinalIgnoreCase) || rel.IndexOf('/', 8) >= 0) continue;
                    string name = rel.Substring(8);
                    string dest = Path.Combine(p.Scripts, name);
                    if (!Runs(p, dest)) continue;
                    written.Add(dest);
                    dest = Present(p, name) ?? dest; // a script switched off by its toggle stays off
                    if (File.Exists(dest) && VrMod.SameContent(dest, e)) continue;
                    string note = "";
                    if (File.Exists(dest))
                    {
                        string bak = Path.Combine(backupDir, "profile", "scripts", name);
                        Directory.CreateDirectory(Path.GetDirectoryName(bak));
                        File.Copy(dest, bak, true);
                        Util.ClearReadOnly(dest);
                        note = " (your edited copy is in " + bak + ")";
                    }
                    Directory.CreateDirectory(p.Scripts);
                    e.ExtractToFile(dest, true);
                    log("Restored " + dest + note);
                }
            Record(p, s, written);
        }

        /// <summary>Install/Update: scripts the release does not ship leave the scripts folder; the known-bad ones are deleted.</summary>
        public static void RemoveExtra(GamePaths p, Settings s, Log log)
        {
            var expected = Expected(p, s);
            if (expected == null) return;
            string dir = null;
            foreach (var f in OnDisk(p))
            {
                string name = Path.GetFileName(f);
                if (expected.ContainsKey(name)) continue;
                Util.ClearReadOnly(f);
                if (KnownBad.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    File.Delete(f);
                    log("Deleted " + f + " (a development script that breaks the VR mod).");
                    continue;
                }
                dir = dir ?? Path.Combine(p.Quarantine, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(dir);
                string dest = Path.Combine(dir, name);
                File.Move(f, dest);
                log("Moved " + f + " to " + dest + " (not part of the VR release).");
            }
        }
    }

    /// <summary>
    /// A VR mod feature that is one or more of the release's scripts, switched in the VR card. Off = each script renamed to
    /// name.lua.disabled, so UEVR does not run it (the other scripts check for it before using it). The state survives VR updates
    /// and the script check, and like every script change it takes effect the next time the game starts.
    /// </summary>
    sealed class ScriptToggle
    {
        public const string Off = ".disabled";
        public readonly string Title, Description;
        /// <summary>A picker instead of a checkbox (Play style): Choices[0] = the script running, Choices[1] = switched off.</summary>
        public readonly string[] Choices;
        /// <summary>A first install leaves it switched off (Emperor Mode); after that the player's choice stays.</summary>
        public bool DefaultOff { get; private set; }
        readonly string[] scripts;

        ScriptToggle(string title, string description, params string[] scripts) : this(title, description, null, scripts) { }
        ScriptToggle(string title, string description, string[] choices, params string[] scripts)
        { Title = title; Description = description; Choices = choices; this.scripts = scripts; }

        public static readonly ScriptToggle[] All =
        {
            // BodyYaw.lua reads the mode ZZ_Seated.lua sets; with the file switched off it uses its standing model.
            new ScriptToggle("Play style", null, // no description box (the user's call)
                new[] { "Seated", "Standing" }, "ZZ_Seated.lua"),
            new ScriptToggle("Active Reload",
                "Enabled - Eject the current magazine with (B), grab a replacement magazine from your left hip with (Left Grip), " +
                "and insert the magazine into the weapon, racking the slide if the chamber is empty.\n" +
                "Disabled - Stock reload (B)",
                "ZZ_Reload.lua"),
            // The game's own god mode, held on by the script (see ZZ_GodMode.lua).
            new ScriptToggle("Emperor Mode", null, "ZZ_GodMode.lua") { DefaultOff = true },
        };

        public static bool Owns(string name) => All.Any(t => t.scripts.Contains(name, StringComparer.OrdinalIgnoreCase));

        /// <summary>A profile path in a release zip (forward slashes). A toggle's script the release shipped switched off
        /// (VR 1.27: scripts/ZZ_Seated.lua.disabled) installs under its own name; the player's choice is put back after.</summary>
        public static string LiveName(string rel)
        {
            const string dir = "scripts/";
            if (!rel.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || !rel.EndsWith(Off, StringComparison.OrdinalIgnoreCase)) return rel;
            string name = rel.Substring(dir.Length, rel.Length - dir.Length - Off.Length);
            return !name.Contains("/") && Owns(name) ? dir + name : rel;
        }

        IEnumerable<string> Paths(GamePaths p) => scripts.Select(n => Path.Combine(p.Scripts, n));

        public bool Installed(GamePaths p) => Paths(p).All(f => File.Exists(f) || File.Exists(f + Off));
        public bool On(GamePaths p) => Paths(p).All(File.Exists);

        public void SetEnabled(GamePaths p, bool on, Log log)
        {
            foreach (var f in Paths(p))
            {
                if (on && !File.Exists(f) && File.Exists(f + Off)) File.Move(f + Off, f);
                else if (on) Util.DeleteFile(f + Off); // a live copy wins
                else if (File.Exists(f)) { Util.DeleteFile(f + Off); File.Move(f, f + Off); }
            }
            log((Choices != null ? Title + ": " + Choices[on ? 0 : 1] : Title + (on ? " on" : " off"))
                + " (" + string.Join(", ", scripts) + (on ? "" : " switched off") + "); it takes effect the next time the game starts.");
        }
    }

    /// <summary>
    /// Active Reload's Visual Guide (2026-10-29): the highlights ZZ_Reload.lua draws while reloading. None (no highlights),
    /// Default (each class its own colour) or Custom (a colour, and an opacity 0-100 that is the strength of every
    /// highlight). Written for the script as data\zz_reload_guide.txt in the UEVR profile -- outside scripts\, so the script
    /// check leaves it alone and a VR update keeps it. No file = Default.
    /// </summary>
    sealed class VisualGuide
    {
        public const string Title = "Visual Guide";
        public static readonly string[] Modes = { "None", "Default", "Custom" };
        public const int None = 0, Default = 1, Custom = 2;
        public int Mode = Default;
        public int R = 42, G = 84, B = 255; // Custom's colour, as picked: the Librarian's Default blue (ZZ_Reload GHOST.GUIDE.CLASSES, linear 0.015, 0.07, 0.8)
        public int Strength = 60;            // Custom's opacity, percent

        public static string PathIn(GamePaths p) => Path.Combine(p.Profile, "data", "zz_reload_guide.txt");

        public static VisualGuide Load(GamePaths p)
        {
            var v = new VisualGuide();
            string f = PathIn(p);
            if (!File.Exists(f)) return v;
            foreach (var line in File.ReadAllLines(f))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant(), val = line.Substring(eq + 1).Trim();
                if (k == "mode")
                {
                    int i = Array.FindIndex(Modes, m => m.Equals(val, StringComparison.OrdinalIgnoreCase));
                    if (i >= 0) v.Mode = i;
                }
                else if (k == "strength" && int.TryParse(val, out int s)) v.Strength = Math.Max(0, Math.Min(100, s));
                else if (k == "color")
                {
                    var c = val.Split(',');
                    if (c.Length == 3 && int.TryParse(c[0].Trim(), out int r) && int.TryParse(c[1].Trim(), out int g) && int.TryParse(c[2].Trim(), out int b))
                    { v.R = Byte(r); v.G = Byte(g); v.B = Byte(b); }
                }
            }
            return v;
        }

        public void Save(GamePaths p, Log log)
        {
            string f = PathIn(p);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, "mode=" + Modes[Mode].ToLowerInvariant() + "\r\ncolor=" + R + "," + G + "," + B + "\r\nstrength=" + Strength + "\r\n");
            log(Title + ": " + Describe() + "; it takes effect the next time the game starts.");
        }

        public string Describe() => Mode == Custom ? string.Format("Custom (#{0:X2}{1:X2}{2:X2}, opacity {3}%)", R, G, B, Strength) : Modes[Mode];

        static int Byte(int x) => Math.Max(0, Math.Min(255, x));
    }

    /// <summary>What the d3d11.dll proxy runs in place of the game's TAA. Off = the game's own TAA (the proxy is not loaded).</summary>
    enum UpscalerMode { Off, Dlss, Fsr }

    /// <summary>
    /// The DLSS d3d11.dll proxy, from the repo's release tagged "dlss". Off = d3d11.dll renamed to d3d11.dll.disabled, so the
    /// game never loads it. The render scale is r.ScreenPercentage in the UEVR profile's user_script.txt (100 when DLSS is off).
    /// A proxy that can also run FSR says so with an "Upscaler=DLSS" line in its dlss_proxy.ini, which picks DLSS or FSR (see Fsr).
    /// </summary>
    static class Dlss
    {
        public const string ReleaseTag = "dlss";

        /// <summary>The DLSS zip on the "dlss" release; null when the repo has no such release.</summary>
        public static VrMod.Asset GetPackage(string repo)
        {
            Dictionary<string, object> release;
            try { release = (Dictionary<string, object>)VrMod.Api(repo, "/releases/tags/" + ReleaseTag); }
            catch (Exception ex) when (ex.Message.StartsWith("No release found")) { return null; }
            return VrMod.Find(release, n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && n.IndexOf("DLSS", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static bool IsPackage(string zipPath)
        {
            using (var zip = ZipFile.OpenRead(zipPath))
                return zip.Entries.Any(e => e.Name.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase))
                    && zip.Entries.Any(e => e.Name.Equals("dlss_proxy.ini", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Unpacks the package's .dll and .ini files next to the game exe (README and build script stay out).</summary>
        public static void Install(GamePaths p, Settings s, string zipPath, string key, Log log)
        {
            if (!IsPackage(zipPath)) throw new Exception(Path.GetFileName(zipPath) + " is not the DLSS package (no d3d11.dll / dlss_proxy.ini).");
            string backupDir = Path.Combine(p.Backups, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var previous = s.ReadDlssFiles();
            var installed = new List<string>();
            int backedUp = 0;
            Directory.CreateDirectory(p.Win64);
            using (var zip = ZipFile.OpenRead(zipPath))
                foreach (var e in zip.Entries.Where(x => x.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || x.Name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)))
                {
                    string dest = Path.GetFullPath(Path.Combine(p.Win64, e.Name));
                    // Something else under the same name (ReShade's d3d11.dll, say): keep a copy.
                    if (File.Exists(dest) && !previous.Contains(dest, StringComparer.OrdinalIgnoreCase) && !VrMod.SameContent(dest, e))
                    {
                        string bak = Path.Combine(backupDir, "Win64", e.Name);
                        Directory.CreateDirectory(Path.GetDirectoryName(bak));
                        File.Copy(dest, bak, true);
                        backedUp++;
                    }
                    if (File.Exists(dest)) Util.ClearReadOnly(dest);
                    e.ExtractToFile(dest, true);
                    installed.Add(dest);
                }
            Util.DeleteFile(Off(p)); // the fresh d3d11.dll replaces a switched-off one; Restore puts the state back
            foreach (var old in previous.Except(installed, StringComparer.OrdinalIgnoreCase))
            {
                Util.DeleteFile(old);
                Util.DeleteFile(old + ".disabled");
            }
            s.WriteDlssFiles(installed);
            s.DlssAsset = key ?? "";
            s.Save();
            log("DLSS package " + Path.GetFileName(zipPath) + " installed to " + p.Win64);
            if (backedUp > 0) log("Your previous versions of " + backedUp + " file(s) were saved to " + backupDir);
        }

        public static readonly string[] Names = { "DLAA", "Ultra Quality", "Quality", "Balanced", "Performance" };
        public static readonly string[] Percents = { "100", "87.5", "75", "62.5", "50" };
        public const string NativePercent = "100";

        static string Dll(GamePaths p) => Path.Combine(p.Win64, "d3d11.dll");
        static string Off(GamePaths p) => Dll(p) + ".disabled";
        static string Ini(GamePaths p) => Path.Combine(p.Win64, "dlss_proxy.ini");

        public static bool Installed(GamePaths p) => File.Exists(Ini(p)) && (File.Exists(Dll(p)) || File.Exists(Off(p)));
        public static bool On(GamePaths p) => File.Exists(Ini(p)) && File.Exists(Dll(p));

        // "Upscaler=DLSS" / "Upscaler=FSR" in dlss_proxy.ini. The launcher only ever changes that line, never adds it: a proxy from
        // before FSR has no such line, so the line being there is how the launcher knows the installed proxy can run FSR.
        const string UpscalerKey = "Upscaler";

        /// <summary>Whether the installed proxy can run FSR (its dlss_proxy.ini has an Upscaler line).</summary>
        public static bool SupportsFsr(GamePaths p) => IniFile.Get(Ini(p), UpscalerKey) != null;

        /// <summary>Off when the proxy is switched off (or missing); otherwise what its dlss_proxy.ini picks (DLSS when it does not say).</summary>
        public static UpscalerMode Mode(GamePaths p) =>
            !On(p) ? UpscalerMode.Off
            : string.Equals(IniFile.Get(Ini(p), UpscalerKey), "FSR", StringComparison.OrdinalIgnoreCase) ? UpscalerMode.Fsr
            : UpscalerMode.Dlss;

        public static string Name(UpscalerMode mode) => mode == UpscalerMode.Fsr ? "FSR" : mode == UpscalerMode.Dlss ? "DLSS" : "Off";

        /// <summary>The quality names for the mode, matching Percents: DLSS's ("DLAA" ...) or FSR's ("Native AA" ...).</summary>
        public static string[] NamesFor(UpscalerMode mode) => mode == UpscalerMode.Fsr ? Fsr.Names : Names;

        public static int IndexOf(string percent)
        {
            if (!double.TryParse(percent, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return -1;
            for (int i = 0; i < Percents.Length; i++)
                if (Math.Abs(double.Parse(Percents[i], System.Globalization.CultureInfo.InvariantCulture) - v) < 0.01) return i;
            return -1;
        }

        public static string Label(string percent, UpscalerMode mode = UpscalerMode.Dlss)
        {
            int i = IndexOf(percent);
            return i >= 0 ? NamesFor(mode)[i] + " (" + Percents[i] + "%)" : percent + "%";
        }

        static readonly Regex Line = new Regex(@"^(\s*r\.ScreenPercentage\s+)(\S+)", RegexOptions.IgnoreCase);

        /// <summary>The value UEVR ends up with: the last uncommented r.ScreenPercentage line.</summary>
        public static string ScreenPercentage(GamePaths p)
        {
            if (!File.Exists(p.UserScript)) return null;
            string v = null;
            foreach (var l in File.ReadAllLines(p.UserScript))
            {
                var m = Line.Match(l);
                if (m.Success) v = m.Groups[2].Value;
            }
            return v;
        }

        public static void SetScreenPercentage(GamePaths p, string value)
        {
            var lines = File.Exists(p.UserScript) ? File.ReadAllLines(p.UserScript).ToList() : new List<string>();
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
                if (Line.IsMatch(lines[i])) { lines[i] = Line.Replace(lines[i], "${1}" + value); found = true; }
            if (!found) lines.Add("r.ScreenPercentage " + value);
            Directory.CreateDirectory(p.Profile);
            File.WriteAllLines(p.UserScript, lines);
        }

        /// <summary>
        /// Switches the proxy off, or on with DLSS or FSR at the given render scale. FSR needs a proxy that supports it and AMD's
        /// runtime from the FSR package (Fsr.Fetch); the caller makes sure of both, and this checks them again before changing anything.
        /// </summary>
        public static void Set(GamePaths p, UpscalerMode mode, string percent, Log log)
        {
            if (mode == UpscalerMode.Off)
            {
                if (File.Exists(Dll(p))) { Util.DeleteFile(Off(p)); File.Move(Dll(p), Off(p)); }
                SetScreenPercentage(p, NativePercent);
                log("Upscaler off: " + Dll(p) + " renamed to d3d11.dll.disabled, r.ScreenPercentage " + NativePercent + ".");
                return;
            }
            if (mode == UpscalerMode.Fsr)
            {
                if (!SupportsFsr(p)) throw new Exception(Fsr.NeedsNewerProxy);
                if (!Fsr.Installed(p)) throw new Exception("AMD's FSR files are not in " + p.Win64 + ". Pick FSR again to download them.");
            }
            if (!File.Exists(Dll(p)) && File.Exists(Off(p))) File.Move(Off(p), Dll(p));
            // A proxy from before FSR has no Upscaler line and always runs DLSS.
            if (SupportsFsr(p)) IniFile.Set(Ini(p), UpscalerKey, mode == UpscalerMode.Fsr ? "FSR" : "DLSS");
            SetScreenPercentage(p, percent);
            log(Name(mode) + " on: " + Label(percent, mode) + ", r.ScreenPercentage " + percent + " in " + p.UserScript);
        }

        public sealed class Snapshot { public bool Installed; public UpscalerMode Mode; public string Percent; }

        public static Snapshot Take(GamePaths p) => new Snapshot { Installed = Installed(p), Mode = Mode(p), Percent = ScreenPercentage(p) };

        /// <summary>
        /// After an install: a first proxy install starts off; an existing one keeps its state (off, DLSS or FSR) and quality. A new
        /// dlss_proxy.ini from the DLSS package says Upscaler=DLSS, so FSR is picked again here.
        /// </summary>
        public static void Restore(GamePaths p, Snapshot before, Settings s, Log log)
        {
            if (!Installed(p)) return;
            if (!before.Installed)
            {
                Set(p, UpscalerMode.Off, null, log);
                log("DLSS installed, switched off for now. Pick DLSS (NVIDIA RTX) or FSR (other graphics cards) under Upscaler to use it.");
            }
            else if (before.Mode == UpscalerMode.Fsr && !(SupportsFsr(p) && Fsr.Installed(p)))
            {
                Set(p, UpscalerMode.Off, null, log);
                log("FSR switched off: " + (SupportsFsr(p) ? "AMD's FSR files are missing; pick FSR again to download them." : Fsr.NeedsNewerProxy));
            }
            else Set(p, before.Mode, before.Percent ?? s.DlssPercent, log);
        }

        /// <summary>Name of the first NVIDIA RTX adapter; "" if there is none; null if Windows could not be asked.</summary>
        public static string NvidiaRtx()
        {
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    foreach (ManagementObject o in q.Get())
                    {
                        string n = o["Name"] as string ?? "";
                        if (n.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0) return n;
                    }
                return "";
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// AMD FidelityFX Super Resolution for the d3d11.dll proxy: AMD's FidelityFX runtime next to the game exe, from the repo's release
    /// tagged "fsr" (a zip whose name starts with SpaceHulkDeathwing-FSR). The proxy runs FSR in place of DLSS when its
    /// dlss_proxy.ini says Upscaler=FSR; the proxy itself, and the switch to the game's TAA, stay the DLSS package's (Dlss).
    /// The package is downloaded the first time FSR is picked, and Update keeps it current once it is installed.
    /// </summary>
    static class Fsr
    {
        public const string ReleaseTag = "fsr";
        public const string PackageStart = "SpaceHulkDeathwing-FSR";

        /// <summary>AMD's runtime: the loader, and the upscaler it loads (FSR 4 on the graphics cards that have it, FSR 3.1 on the rest).</summary>
        public static readonly string[] Runtime = { "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll" };

        /// <summary>FSR's names for Dlss.Percents.</summary>
        public static readonly string[] Names = { "Native AA", "Ultra Quality", "Quality", "Balanced", "Performance" };

        public const string NeedsNewerProxy =
            "The installed DLSS proxy (d3d11.dll) is from before FSR. Update the VR mod (Update above) for one that runs FSR, then pick FSR again.";

        /// <summary>The FSR zip on the "fsr" release; null when the repo has no such release.</summary>
        public static VrMod.Asset GetPackage(string repo)
        {
            Dictionary<string, object> release;
            try { release = (Dictionary<string, object>)VrMod.Api(repo, "/releases/tags/" + ReleaseTag); }
            catch (Exception ex) when (ex.Message.StartsWith("No release found")) { return null; }
            return VrMod.Find(release, n => n.StartsWith(PackageStart, StringComparison.OrdinalIgnoreCase) && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsPackage(string zipPath)
        {
            using (var zip = ZipFile.OpenRead(zipPath))
                return Runtime.All(n => zip.Entries.Any(e => e.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));
        }

        public static bool Installed(GamePaths p) => Runtime.All(n => File.Exists(Path.Combine(p.Win64, n)));

        /// <summary>
        /// Unpacks the package's DLLs and AMD's license next to the game exe. A d3d11.dll or dlss_proxy.ini in it is left out: the
        /// proxy comes from the DLSS package only, so there is never a second one to keep in step.
        /// </summary>
        public static void Install(GamePaths p, Settings s, string zipPath, string key, Log log)
        {
            if (!IsPackage(zipPath)) throw new Exception(Path.GetFileName(zipPath) + " is not the FSR package (no " + string.Join(" / ", Runtime) + ").");
            var previous = s.ReadFsrFiles();
            var installed = new List<string>();
            Directory.CreateDirectory(p.Win64);
            using (var zip = ZipFile.OpenRead(zipPath))
                foreach (var e in zip.Entries.Where(x => x.Name.Length > 0))
                {
                    bool dll = e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                    bool license = e.Name.IndexOf("license", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!dll && !license) continue; // README etc.
                    if (e.Name.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase) || e.Name.Equals("dlss_proxy.ini", StringComparison.OrdinalIgnoreCase))
                    {
                        log("Skipped " + e.Name + " in " + Path.GetFileName(zipPath) + ": the proxy comes from the DLSS package.");
                        continue;
                    }
                    string dest = Path.GetFullPath(Path.Combine(p.Win64, e.Name));
                    if (File.Exists(dest)) Util.ClearReadOnly(dest);
                    e.ExtractToFile(dest, true);
                    installed.Add(dest);
                }
            foreach (var old in previous.Except(installed, StringComparer.OrdinalIgnoreCase)) Util.DeleteFile(old);
            s.WriteFsrFiles(installed);
            s.FsrAsset = key ?? "";
            s.Save();
            log("FSR package " + Path.GetFileName(zipPath) + " installed to " + p.Win64);
        }

        /// <summary>Downloads and installs the FSR package unless it is already installed (Update keeps an installed one current).</summary>
        public static void Fetch(GamePaths p, Settings s, Log log, Action<double> progress)
        {
            if (Installed(p)) return;
            var a = GetPackage(Config.GitHubRepo)
                ?? throw new Exception("There is no FSR download at github.com/" + Config.GitHubRepo + " yet (release \"" + ReleaseTag + "\").");
            string zip = null;
            try
            {
                log("Downloading " + a.Name + " (" + Util.Size(a.Size) + ") ...");
                zip = VrMod.Download(p, a, progress);
                Install(p, s, zip, a.Key, log);
            }
            finally
            {
                if (zip != null) try { File.Delete(zip); } catch { }
            }
        }
    }

    /// <summary>Reads and changes "key=value" lines in an ini file in place (comments, order, encoding and line ends kept).</summary>
    static class IniFile
    {
        static Regex Line(string key) => new Regex(@"(?m)^([ \t]*" + Regex.Escape(key) + @"[ \t]*=[ \t]*)([^\r\n]*)");

        /// <summary>The last key=value line's value, trimmed; null when the file or the line is not there.</summary>
        public static string Get(string path, string key)
        {
            if (!File.Exists(path)) return null;
            var m = Line(key).Matches(File.ReadAllText(path));
            return m.Count == 0 ? null : m[m.Count - 1].Groups[2].Value.Trim();
        }

        /// <summary>Changes the value on every key=value line; the file is left alone when it has no such line.</summary>
        public static void Set(string path, string key, string value)
        {
            if (!File.Exists(path)) return;
            byte[] bytes = File.ReadAllBytes(path);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            string text = File.ReadAllText(path), changed = Line(key).Replace(text, m => m.Groups[1].Value + value);
            if (changed == text) return;
            Util.ClearReadOnly(path);
            File.WriteAllText(path, changed, new UTF8Encoding(bom));
        }
    }

    /// <summary>
    /// The texture streaming budget in the UEVR profile's user_script.txt, as a preset by graphics card memory. Each cvar line is
    /// rewritten in place (added when missing), as DLSS does with r.ScreenPercentage. The VR release ships the 32 GB values, so a
    /// lower preset is written again after a VR install. Like every user_script.txt change, it takes effect when the game starts.
    /// </summary>
    static class TextureBudget
    {
        public sealed class Preset
        {
            public string Name, Label;
            public KeyValuePair<string, string>[] Values;
        }

        static Preset Make(string name, string label, string pool, string limitToVram, string fullyLoad, string boost, string mipBias) => new Preset
        {
            Name = name, Label = label,
            Values = new[]
            {
                new KeyValuePair<string, string>("r.Streaming.PoolSize", pool),
                new KeyValuePair<string, string>("r.Streaming.LimitPoolSizeToVRAM", limitToVram),
                new KeyValuePair<string, string>("r.Streaming.FullyLoadUsedTextures", fullyLoad),
                new KeyValuePair<string, string>("r.Streaming.Boost", boost),
                new KeyValuePair<string, string>("r.Streaming.MipBias", mipBias),
            },
        };

        // 32: what the VR release ships (every texture fully loaded, 8 GB pool). 24: the same 8 GB pool, streamed: detail goes from
        // distant and unseen textures first. 16: as 24 in a 7 GB pool. 8: a 3.5 GB pool and every streamed texture one mip down (4K
        // shows as 2K). LimitPoolSizeToVRAM caps the pool at the memory the card has free, so the pools only need to leave room for the
        // VR render targets (estimated 4-5 GB, not measured); smaller fixed pools starved the 4K pack, which kept streaming mips in and
        // out (suspected cause of the pink/green confetti players saw in 16 and 8 GB, 2026-10-30).
        // Boost 2 in 24 and 16: the streamer's screen-size estimate is too low in the headset, so at Boost 1 close surfaces got 1K of a
        // 4K texture (LLoD armoury banner T_DABanner-03a-Color: 11 of 13 mips; Boost 2 brought it to 12, 2026-11-01).
        public static readonly Preset[] Presets =
        {
            Make("32", "32 GB", "8192", "0", "1", "2", "0"),
            Make("24", "24 GB", "8192", "1", "0", "2", "0"),
            Make("16", "16 GB", "7000", "1", "0", "2", "0"),
            Make("8", "8 GB", "3500", "1", "0", "1", "1"),
        };
        public const string Default = "32";

        // What earlier launchers wrote for these names (before 0.22; then 24/16 at Boost 1 until 2026-11-01). None may equal a current
        // preset: Upgrade goes by the values.
        static readonly Preset[] Retired =
        {
            Make("24", "24 GB", "6000", "1", "0", "1", "0"),
            Make("16", "16 GB", "3000", "1", "0", "1", "1"),
            Make("8", "8 GB", "1500", "1", "0", "1", "1"),
            Make("24", "24 GB", "8192", "1", "0", "1", "0"),
            Make("16", "16 GB", "7000", "1", "0", "1", "0"),
        };

        /// <summary>The engine's value when user_script.txt has no line for the cvar (the release's file has no MipBias line).</summary>
        static readonly Dictionary<string, string> EngineDefault = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["r.Streaming.MipBias"] = "0" };

        public static Preset Find(string name) => Presets.FirstOrDefault(x => x.Name == name);

        static Regex Line(string cvar) => new Regex(@"^(\s*" + Regex.Escape(cvar) + @"\s+)(\S+)", RegexOptions.IgnoreCase);

        /// <summary>The last uncommented value of each cvar in user_script.txt (what UEVR ends up with).</summary>
        static Dictionary<string, string> Read(GamePaths p)
        {
            var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(p.UserScript)) return v;
            var lines = File.ReadAllLines(p.UserScript);
            foreach (var cvar in Presets[0].Values.Select(kv => kv.Key))
                foreach (var l in lines)
                {
                    var m = Line(cvar).Match(l);
                    if (m.Success) v[cvar] = m.Groups[2].Value;
                }
            return v;
        }

        static bool Same(string a, string b) =>
            double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
            && double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)
                ? x == y : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>The preset user_script.txt matches; null when it matches none (edited by hand) or the file is missing.</summary>
        public static Preset Current(GamePaths p) => Match(p, Presets);

        static Preset Match(GamePaths p, Preset[] presets)
        {
            if (!File.Exists(p.UserScript)) return null;
            var v = Read(p);
            return presets.FirstOrDefault(pr => pr.Values.All(kv =>
                v.TryGetValue(kv.Key, out var have) ? Same(have, kv.Value) : EngineDefault.TryGetValue(kv.Key, out var d) && Same(d, kv.Value)));
        }

        /// <summary>At start: a user_script.txt still holding an earlier launcher's values for a preset gets that preset's current values.</summary>
        public static void Upgrade(GamePaths p, Log log)
        {
            var old = Match(p, Retired);
            if (old != null) Set(p, Find(old.Name), log);
        }

        public static void Set(GamePaths p, Preset preset, Log log)
        {
            if (!File.Exists(p.UserScript)) throw new Exception(p.UserScript + " is missing: install Space Hulk Deathwing VR first.");
            var lines = File.ReadAllLines(p.UserScript).ToList();
            foreach (var kv in preset.Values)
            {
                var re = Line(kv.Key);
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                    if (re.IsMatch(lines[i])) { lines[i] = re.Replace(lines[i], "${1}" + kv.Value); found = true; }
                if (!found) lines.Add(kv.Key + " " + kv.Value);
            }
            File.WriteAllLines(p.UserScript, lines);
            log("Video memory: " + preset.Label + " (" + string.Join(", ", preset.Values.Select(kv => kv.Key.Substring("r.Streaming.".Length) + " " + kv.Value)) +
                ") in " + p.UserScript + "; it takes effect the next time the game starts.");
        }

        /// <summary>After a VR install (which ships the 32 GB values): the player's lower preset is written again.</summary>
        public static void Reapply(GamePaths p, Settings s, Log log)
        {
            var preset = Find(s.TexturePreset);
            if (preset == null || preset.Name == Default || !File.Exists(p.UserScript)) return;
            if (Current(p) != preset) Set(p, preset, log);
        }
    }

    /// <summary>
    /// "BHaptics and ProTube Support", from the repo's release tagged "haptics" (asset SpaceHulkDeathwingVR-Haptics_*.zip). Its
    /// scripts/ files go into the UEVR profile: floh's bHaptics wrapper and bHaptics' runtime, protube.dll, bhaptics\tactsuit.lua and
    /// protube\gunstock.lua. The ProTube SDK DLL has no licence to redistribute, so it comes from ProTubeVR's own GitHub (a pinned
    /// commit, sha256-checked). Haptics.lua (VR mod 1.15 and later) loads the package when it is there and skips it when not.
    /// Off = every package file renamed to .disabled.
    /// </summary>
    static class Haptics
    {
        public const string ReleaseTag = "haptics";
        public const string Title = "BHaptics and ProTube Support";
        public const string SdkName = "ForceTubeVR_API_x64.dll";
        public const string SdkUrl = "https://raw.githubusercontent.com/ProTubeVR/ForceTubeVR-Unity-Package/" +
            "cd229d24b6fa1604b18dbaa115c755a908554688/new/Assets/Plugins/Windows/" + SdkName;
        public const string SdkSha256 = "1f5acd7e815ad4f6289f254f8452c86732d46baefc5e975b2202d569007c5b75";
        const string Off = ".disabled";

        /// <summary>Profile-relative paths the package owns; a folder ends in '/'.</summary>
        static readonly string[] Owned =
        {
            "scripts/bhaptics_wrapper.dll", "scripts/bhaptics_library.dll", "scripts/protube.dll", "scripts/" + SdkName,
            "scripts/bhaptics/", "scripts/protube/",
        };

        /// <summary>True for a profile-relative path (either slash, with or without .disabled) that belongs to this package.</summary>
        public static bool Owns(string rel)
        {
            rel = rel.Replace('\\', '/').TrimStart('/');
            if (rel.EndsWith(Off, StringComparison.OrdinalIgnoreCase)) rel = rel.Substring(0, rel.Length - Off.Length);
            return Owned.Any(o => o.EndsWith("/") ? rel.StartsWith(o, StringComparison.OrdinalIgnoreCase) && rel.Length > o.Length
                                                  : rel.Equals(o, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The package zip on the "haptics" release; null when the repo has no such release.</summary>
        public static VrMod.Asset GetPackage(string repo)
        {
            Dictionary<string, object> release;
            try { release = (Dictionary<string, object>)VrMod.Api(repo, "/releases/tags/" + ReleaseTag); }
            catch (Exception ex) when (ex.Message.StartsWith("No release found")) { return null; }
            return VrMod.Find(release, n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && n.IndexOf("Haptics", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>"SpaceHulkDeathwingVR-Haptics_1.0.zip" (or an asset key that starts with it) -> "1.0"; "" when there is none.</summary>
        public static string Version(string assetNameOrKey)
        {
            var m = Regex.Match(assetNameOrKey ?? "", @"Haptics_([^|]+?)\.zip", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        static string Norm(string zipName) => zipName.Replace('\\', '/').TrimStart('/');

        public static bool IsPackage(string zipPath)
        {
            using (var zip = ZipFile.OpenRead(zipPath))
                return zip.Entries.Select(e => Norm(e.FullName)).Any(n =>
                    n.Equals("scripts/bhaptics/tactsuit.lua", StringComparison.OrdinalIgnoreCase) ||
                    n.Equals("scripts/protube/gunstock.lua", StringComparison.OrdinalIgnoreCase));
        }

        static string Scripts(GamePaths p) => Path.Combine(p.Profile, "scripts");
        static string Sdk(GamePaths p) => Path.Combine(Scripts(p), SdkName);
        static readonly string[] Markers = { @"bhaptics\tactsuit.lua", @"protube\gunstock.lua" };

        /// <summary>The package files in the profile, switched on or off (with .disabled), found on disk.</summary>
        public static List<string> Files(GamePaths p)
        {
            var found = new List<string>();
            string scripts = Scripts(p);
            if (!Directory.Exists(scripts)) return found;
            foreach (var f in Directory.GetFiles(scripts, "*", SearchOption.AllDirectories))
                if (Owns(f.Substring(Path.GetFullPath(p.Profile).TrimEnd('\\').Length + 1))) found.Add(f);
            return found;
        }

        public static bool Installed(GamePaths p) =>
            Markers.Any(m => File.Exists(Path.Combine(Scripts(p), m)) || File.Exists(Path.Combine(Scripts(p), m) + Off));

        public static bool On(GamePaths p) => Markers.Any(m => File.Exists(Path.Combine(Scripts(p), m)));

        public static bool SdkPresent(GamePaths p) => File.Exists(Sdk(p)) || File.Exists(Sdk(p) + Off);

        /// <summary>Whether the profile's Haptics.lua loads the package (VR mod 1.15 and later); without that it does nothing.</summary>
        public static bool HooksPresent(GamePaths p)
        {
            string f = Path.Combine(Scripts(p), "Haptics.lua");
            if (!File.Exists(f)) return false;
            string s = File.ReadAllText(f);
            return s.IndexOf("tactsuit", StringComparison.Ordinal) >= 0 && s.IndexOf("gunstock", StringComparison.Ordinal) >= 0;
        }

        /// <summary>Downloads the ProTube SDK DLL from ProTubeVR's GitHub into the downloads folder and checks its sha256.</summary>
        public static string DownloadSdk(GamePaths p, Action<double> progress)
        {
            string dest = Path.Combine(p.Downloads, SdkName);
            Http.Download(SdkUrl, dest, progress);
            if (Util.Sha256File(dest) != SdkSha256)
            {
                Util.DeleteFile(dest);
                throw new Exception(SdkName + " from ProTubeVR's GitHub does not match the expected checksum; it was not installed.");
            }
            return dest;
        }

        /// <summary>
        /// Installs the package's scripts/ files and, when sdkFile is not null, the checked ProTube SDK. Only paths the package owns
        /// are written (never Haptics.lua or another script). An existing install keeps its on/off state; a first install is on.
        /// A file that differs from the new one (tunables the user edited) is copied to the backup folder first.
        /// </summary>
        public static void Install(GamePaths p, Settings s, string zipPath, string key, string sdkFile, Log log)
        {
            if (!IsPackage(zipPath)) throw new Exception(Path.GetFileName(zipPath) + " is not the " + Title + " package (no tactsuit.lua / gunstock.lua).");
            bool wasOff = Installed(p) && !On(p);
            if (wasOff) SetEnabled(p, true, _ => { }); // update in place, switched off again below
            string backupDir = Path.Combine(p.Backups, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var previous = s.ReadHapticsFiles();
            var installed = new List<string>();
            int backedUp = 0, skipped = 0;
            using (var zip = ZipFile.OpenRead(zipPath))
                foreach (var e in zip.Entries.Where(x => x.Name.Length > 0))
                {
                    string rel = Norm(e.FullName);
                    if (!Owns(rel) || rel.EndsWith(Off, StringComparison.OrdinalIgnoreCase)) { skipped++; continue; } // README and anything not ours
                    string dest = Path.GetFullPath(Path.Combine(p.Profile, rel.Replace('/', '\\')));
                    if (!Util.IsUnder(dest, Scripts(p))) throw new Exception("Unsafe path in the " + Title + " zip: " + e.FullName);
                    if (File.Exists(dest) && !VrMod.SameContent(dest, e))
                    {
                        string bak = Path.Combine(backupDir, "profile", dest.Substring(Path.GetFullPath(p.Profile).TrimEnd('\\').Length + 1));
                        Directory.CreateDirectory(Path.GetDirectoryName(bak));
                        File.Copy(dest, bak, true);
                        backedUp++;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    if (File.Exists(dest)) Util.ClearReadOnly(dest);
                    e.ExtractToFile(dest, true);
                    Util.DeleteFile(dest + Off);
                    installed.Add(dest);
                }
            if (sdkFile != null)
            {
                Util.CopyOver(sdkFile, Sdk(p));
                Util.DeleteFile(Sdk(p) + Off);
                installed.Add(Sdk(p));
            }
            else if (File.Exists(Sdk(p))) installed.Add(Sdk(p)); // the one already there stays
            else log("ProTube: " + SdkName + " was not downloaded, so ProTube stays off until Update succeeds. bHaptics works without it.");

            // Files the previous package had and this one does not.
            foreach (var old in previous.Except(installed, StringComparer.OrdinalIgnoreCase))
            {
                if (!Util.IsUnder(old, Scripts(p))) continue;
                Util.DeleteFile(old);
                Util.DeleteFile(old + Off);
                log("Removed " + old);
            }
            s.WriteHapticsFiles(installed);
            s.HapticsAsset = key ?? "";
            s.Save();
            log(Title + " " + Path.GetFileName(zipPath) + " installed to " + Scripts(p) + " (" + installed.Count + " files).");
            if (backedUp > 0) log("Your previous versions of " + backedUp + " changed file(s) were saved to " + backupDir);
            if (wasOff) SetEnabled(p, false, log);
            if (!HooksPresent(p)) log("Your Space Hulk Deathwing VR scripts do not load it yet: update the VR mod to 1.15 or later.");
        }

        /// <summary>On: .disabled names go back; off: every package file gets .disabled, so Haptics.lua finds none of them.</summary>
        public static void SetEnabled(GamePaths p, bool on, Log log)
        {
            int n = 0;
            foreach (var f in Files(p))
            {
                bool isOff = f.EndsWith(Off, StringComparison.OrdinalIgnoreCase);
                if (on && isOff)
                {
                    string target = f.Substring(0, f.Length - Off.Length);
                    if (File.Exists(target)) Util.DeleteFile(f); // a newer live copy wins
                    else File.Move(f, target);
                    n++;
                }
                else if (!on && !isOff)
                {
                    Util.DeleteFile(f + Off);
                    File.Move(f, f + Off);
                    n++;
                }
            }
            log(Title + (on ? " on" : " off") + ": " + n + " file(s) " + (on ? "restored" : "renamed to .disabled") + " in " + Scripts(p) + ".");
        }
    }

    /// <summary>
    /// A pak with its own checkbox, shipped in the VR profile zip's EXTRAS. Off = the pak renamed to .pak.disabled in ~mods.
    /// A first VR install puts it there switched off; an update keeps whichever state the player chose.
    /// </summary>
    sealed class PakToggle
    {
        const string Off = ".disabled";
        public readonly string Title, Description, Pak;
        /// <summary>A pak the player gets elsewhere: its mod page (the name opens it). Null for the release's own paks.</summary>
        public readonly string Url;
        /// <summary>
        /// A file in the UEVR profile's data\ that tells the scripts whether the pak is on ("on"/"off"): UEVR keeps script file
        /// reads inside data\, so they can't look in ~mods. Written on every switch and at Launch. Null = the scripts don't ask.
        /// </summary>
        public readonly string DataFile;

        PakToggle(string title, string description, string pak, string url = null, string dataFile = null)
        { Title = title; Description = description; Pak = pak; Url = url; DataFile = dataFile; }

        /// <summary>"Tourist Mode": no enemies.</summary>
        public static readonly PakToggle Tourist = new PakToggle("Tourist Mode",
            "Enemies are disabled. Explore the Olethros (mostly) at your leisure.\n\n" +
            "May require a level Restart after disabling.",
            "999-NoEnemies_P.pak");
        /// <summary>"Hide Hood": the hood walls of the first-person torso (SK_TL-TorsoFP-01a) are blanked; its floor and collar stay.</summary>
        public static readonly PakToggle Hood = new PakToggle("Hide Hood",
            "Hides the Librarian's hood from view.",
            "962-ZZHoodHide_P.pak", dataFile: "zz_hood_hide.txt"); // ZZ_Melee_BETA draws the chest at the game's size when on
        /// <summary>"Project Grim Dark" (Nexus mod 10): the player installs it into ~mods; the VR install never adds or removes it.</summary>
        public static readonly PakToggle GrimDark = new PakToggle("Project Grim Dark", "Lights out!",
            "505-ProjectGrimDark2.0_P.pak", "https://www.nexusmods.com/spacehulkdeathwing/mods/10");
        /// <summary>The paks the VR release ships (EXTRAS).</summary>
        public static readonly PakToggle[] All = { Tourist, Hood };
        /// <summary>Every pak with a checkbox in the VR card.</summary>
        public static readonly PakToggle[] Shown = { Tourist, Hood, GrimDark };

        /// <summary>The toggle that owns this EXTRAS pak name, or null.</summary>
        public static PakToggle For(string pak) => All.FirstOrDefault(t => t.Pak.Equals(pak, StringComparison.OrdinalIgnoreCase));

        string OnPath(GamePaths p) => Path.Combine(p.Mods, Pak);
        string OffPath(GamePaths p) => OnPath(p) + Off;
        /// <summary>On, but renamed for a flatscreen game (a VR-only pak, FlatMode).</summary>
        string FlatPath(GamePaths p) => OnPath(p) + FlatMode.Suffix;

        public bool IsPak(string path) => PakComponent.PakName(Path.GetFileName(path)).Equals(Pak, StringComparison.OrdinalIgnoreCase);

        public bool Installed(GamePaths p) => File.Exists(OnPath(p)) || File.Exists(OffPath(p)) || File.Exists(FlatPath(p));
        public bool Enabled(GamePaths p) => File.Exists(OnPath(p)) || File.Exists(FlatPath(p));

        /// <summary>Where the VR install writes the pak: on stays on (the off copy goes), anything else lands off.</summary>
        public string InstallPath(GamePaths p)
        {
            if (!Enabled(p)) return OffPath(p);
            Util.DeleteFile(OffPath(p));
            return OnPath(p);
        }

        public void SetEnabled(GamePaths p, bool on, Log log)
        {
            FlatMode.Leave(p, log); // a pak a flatscreen game left renamed goes back first
            string from = on ? OffPath(p) : OnPath(p), to = on ? OnPath(p) : OffPath(p);
            if (File.Exists(from)) { Util.DeleteFile(to); File.Move(from, to); }
            WriteState(p);
            log(Title + (on ? " on: " + Pak + " in " + p.Mods : " off: " + Pak + " renamed to " + Pak + Off) + "; it takes effect the next time the game starts.");
        }

        public string DataPath(GamePaths p) => DataFile == null ? null : Path.Combine(p.Profile, "data", DataFile);

        /// <summary>DataFile, from the pak on disk (so a pak renamed by hand counts too).</summary>
        public void WriteState(GamePaths p)
        {
            string f = DataPath(p);
            if (f == null || !Directory.Exists(p.Profile)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, Enabled(p) ? "on\r\n" : "off\r\n");
        }

        public void Remove(GamePaths p, Log log)
        {
            if (!Installed(p)) return;
            Util.DeleteFile(OnPath(p));
            Util.DeleteFile(OffPath(p));
            Util.DeleteFile(FlatPath(p));
            log("Removed " + OnPath(p) + " (" + Title + ")");
        }
    }

    /// <summary>
    /// "Skip Startup Videos". The logo video at startup is BPW_SplashVideo playing Content\Movies\SplashScreen.mp4 (FMS_SplashLogos);
    /// its sound is a separate cue that starts only once the video has opened. With the file renamed to SplashScreen.mp4.skipped
    /// the video fails to open and the widget takes its own skip path, so neither plays. Last Light of Dawn swaps the same file,
    /// so one switch covers both. On = the .skipped copy exists. A Steam verify puts the movie back, so Launch renames it again;
    /// LLoD's overlay works on it in place (Around). A flatscreen game puts its own black video in the movie's place
    /// (FlatSplash): that file is never parked, and never stands in the way of the real movie coming back.
    /// </summary>
    static class SkipIntro
    {
        public const string Title = "Skip Startup Videos";
        const string Movie = @"SpaceHulkGame\Content\Movies\SplashScreen.mp4", Off = ".skipped";

        internal static string Live(GamePaths p) => Path.Combine(p.Game, Movie);
        static string Parked(GamePaths p) => Live(p) + Off;

        public static bool Available(GamePaths p) => File.Exists(Live(p)) || File.Exists(Parked(p));
        public static bool On(GamePaths p) => File.Exists(Parked(p));

        /// <summary>The game's copy replaces an older .skipped one (it is the newer: a Steam verify, LLoD switched). Flatscreen's
        /// black video is not the game's: it is deleted instead, and the .skipped copy stays.</summary>
        static bool Park(GamePaths p)
        {
            if (!File.Exists(Live(p))) return false;
            if (FlatSplash.IsVideo(Live(p)))
            {
                Util.DeleteFile(Live(p));
                return false;
            }
            Util.DeleteFile(Parked(p));
            File.Move(Live(p), Parked(p));
            return true;
        }

        static void Unpark(GamePaths p)
        {
            if (!File.Exists(Parked(p))) return;
            if (FlatSplash.IsVideo(Live(p))) Util.DeleteFile(Live(p));
            if (File.Exists(Live(p))) Util.DeleteFile(Parked(p));
            else File.Move(Parked(p), Live(p));
        }

        public static void SetEnabled(GamePaths p, bool on, Log log)
        {
            if (!Available(p)) throw new Exception(Live(p) + " was not found.");
            if (on) Park(p); else Unpark(p);
            log(Title + (on ? " on: SplashScreen.mp4 renamed to SplashScreen.mp4" + Off : " off: SplashScreen.mp4 back in place") +
                "; it takes effect the next time the game starts.");
        }

        /// <summary>At launch: a Steam verify or update may have put the movie back while the switch is on.</summary>
        public static void Reapply(GamePaths p, Log log)
        {
            if (On(p) && Park(p)) log(Title + ": SplashScreen.mp4 was back in the game folder; renamed again.");
        }

        /// <summary>Puts the movie back while work runs on it in place (LLoD's overlay saves, swaps and hashes it), then renames it again.</summary>
        public static void Around(GamePaths p, Action work)
        {
            bool on = On(p);
            if (on) Unpark(p);
            try { work(); }
            finally { if (on) Park(p); }
        }
    }

    static class Updates
    {
        public sealed class LauncherRelease { public Version Version; public VrMod.Asset Exe; }

        public static Version Own => Normalize(Assembly.GetExecutingAssembly().GetName().Version);

        static Version Normalize(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

        /// <summary>The "Launcher" release; its version is the number in its name ("Launcher 0.4"). Null if there is none.</summary>
        public static LauncherRelease GetLauncher(string repo)
        {
            Dictionary<string, object> release;
            try { release = (Dictionary<string, object>)VrMod.Api(repo, "/releases/tags/" + Config.LauncherTag); }
            catch (Exception ex) when (ex.Message.StartsWith("No release found")) { return null; }
            var m = Regex.Match((release["name"] as string ?? "") + " " + release["tag_name"], @"\d+(\.\d+){1,3}");
            var exe = VrMod.Find(release, n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (!m.Success || exe == null) return null;
            return new LauncherRelease { Version = Normalize(new Version(m.Value)), Exe = exe };
        }

        /// <summary>
        /// Downloads the new launcher, swaps it in place of the running exe (a running exe can be renamed, not overwritten)
        /// and starts it. The old copy is left as .old and removed by CleanUp on the next start.
        /// </summary>
        public static void ReplaceSelf(GamePaths p, LauncherRelease r, Log log, Action<double> progress)
        {
            string self = Process.GetCurrentProcess().MainModule.FileName;
            string dl = Path.Combine(p.Downloads, "launcher-" + r.Version + ".exe");
            log("Downloading " + r.Exe.Name + " (" + Util.Size(r.Exe.Size) + ") ...");
            Http.Download(r.Exe.Url, dl, progress);
            Verify(dl, r.Exe.Digest);
            // A release renamed without its exe replaced would otherwise "update" to the same version again on every start.
            Version got;
            try { got = Normalize(new Version(FileVersionInfo.GetVersionInfo(dl).FileVersion)); } catch { got = null; }
            if (got == null || got <= Own)
            {
                Util.DeleteFile(dl);
                throw new Exception("The exe on the GitHub \"" + Config.LauncherTag + "\" release is version " + (got?.ToString(2) ?? "unknown") +
                    ", not " + r.Version.ToString(2) + " as its name says; nothing was changed.");
            }
            Swap(self, dl);
            log("Launcher updated to " + r.Version.ToString(2) + "; restarting.");
            Process.Start(new ProcessStartInfo(self) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(self) });
        }

        /// <summary>Checks a download against GitHub's "sha256:..." digest (skipped when GitHub gives none); deletes it on a mismatch.</summary>
        internal static void Verify(string file, string digest)
        {
            if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return;
            string got;
            using (var f = File.OpenRead(file)) using (var h = SHA256.Create())
                got = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
            if (got == digest.Substring(7).ToLowerInvariant()) return;
            Util.DeleteFile(file);
            throw new Exception("The downloaded " + Path.GetFileName(file) + " does not match GitHub's checksum; nothing was changed.");
        }

        /// <summary>self -> self.old, then the download takes its name; if that fails the old exe goes back.</summary>
        internal static void Swap(string self, string downloaded)
        {
            string old = self + ".old";
            Util.DeleteFile(old);
            File.Move(self, old);
            try { File.Move(downloaded, self); }
            catch { File.Move(old, self); throw; }
        }

        public static void CleanUp()
        {
            try { Util.DeleteFile(Process.GetCurrentProcess().MainModule.FileName + ".old"); } catch { }
        }

        /// <summary>LLoD's current version on Nexus, from Nexus's public GraphQL API (no key needed). Null when unreachable.</summary>
        public static string NexusVersion(int modId)
        {
            string q = "{\"query\":\"query { legacyMods(ids: [{gameId: " + Config.NexusGameId + ", modId: " + modId + "}]) { nodes { version } } }\"}";
            var o = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(Http.PostJson("https://api.nexusmods.com/v2/graphql", q));
            var nodes = (object[])((Dictionary<string, object>)((Dictionary<string, object>)o["data"])["legacyMods"])["nodes"];
            return nodes.Length > 0 ? ((Dictionary<string, object>)nodes[0])["version"] as string : null;
        }

        public sealed class NexusFile { public string Name, Version, Category, Description; public DateTime UploadedUtc; }

        /// <summary>Every file on a mod's Nexus page (name, version, upload time, MAIN / OLD_VERSION ...), from the public GraphQL API.</summary>
        public static List<NexusFile> NexusFiles(int modId)
        {
            string q = "{\"query\":\"query { modFiles(modId: " + modId + ", gameId: " + Config.NexusGameId + ") { name version date category description } }\"}";
            var o = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(Http.PostJson("https://api.nexusmods.com/v2/graphql", q));
            return ((object[])((Dictionary<string, object>)o["data"])["modFiles"]).Cast<Dictionary<string, object>>()
                .Select(f => new NexusFile
                {
                    Name = f["name"] as string ?? "",
                    Version = f["version"] as string ?? "",
                    Category = f["category"] as string ?? "",
                    Description = f.TryGetValue("description", out var d) ? d as string ?? "" : "",
                    UploadedUtc = DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(f["date"])).UtcDateTime,
                }).ToList();
        }

        /// <summary>
        /// The texture paks a Nexus file carries, by name (no .pak): the paks named in its description (since 2026-11-19 one
        /// zip holds several: "Enhanced4kTexturePack-Part1" lists its three 993 paks there) and the pak its own name is (the
        /// earlier one-pak-per-file uploads: "...EnvironmentPart2_P.zip" carries "...EnvironmentPart2_P.pak").
        /// </summary>
        public static List<string> Carried(NexusFile f)
        {
            var names = new List<string> { Path.GetFileNameWithoutExtension(f.Name) };
            foreach (Match m in Regex.Matches(f.Description ?? "", @"\b\d{3}[-_ ]?VRTexture[A-Za-z0-9]+[_ ]P\b", RegexOptions.IgnoreCase))
                names.Add(m.Value);
            return names.GroupBy(NexusKey).Select(g => g.First()).ToList();
        }

        /// <summary>Texture pak (by NexusKey) -> its name as Nexus gives it and the newest MAIN file that carries it.</summary>
        static Dictionary<string, KeyValuePair<string, NexusFile>> CurrentTextures(IEnumerable<NexusFile> nexus)
        {
            var current = new Dictionary<string, KeyValuePair<string, NexusFile>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in nexus.Where(f => f.Category.Equals("MAIN", StringComparison.OrdinalIgnoreCase)))
                foreach (string name in Carried(f))
                {
                    string key = NexusKey(name);
                    if (!current.TryGetValue(key, out var seen) || f.UploadedUtc > seen.Value.UploadedUtc)
                        current[key] = new KeyValuePair<string, NexusFile>(name, f);
                }
            return current;
        }

        /// <summary>
        /// Installed texture paks that have a newer current (MAIN) file on Nexus (Carried says which paks a file holds).
        /// A pak counts as older when that file was uploaded after the pak arrived on this PC (its creation time; unpacking
        /// keeps the old modified time, so that can't be used). Names are compared on letters and digits only: Nexus may
        /// show "992-VRTextureUpdates_P.zip" as "992 VRTextureUpdates P.pak".
        /// builtHere (<see cref="Settings.ReadBuiltTextures"/>): paks built on this PC are the source of the upload, so they
        /// are never older than it, though they arrived first. Only the exact file counts: same name, length and modified time.
        /// </summary>
        public static List<KeyValuePair<string, NexusFile>> OutdatedTextures(IEnumerable<FileInfo> installed, IEnumerable<NexusFile> nexus,
            ICollection<string> builtHere = null)
        {
            var current = CurrentTextures(nexus);
            var result = new List<KeyValuePair<string, NexusFile>>();
            foreach (var f in installed)
            {
                string pak = PakComponent.PakName(f.Name);
                if (builtHere != null && builtHere.Contains(BuiltKey(f))) continue;
                if (current.TryGetValue(NexusKey(Path.GetFileNameWithoutExtension(pak)), out var n) && n.Value.UploadedUtc > f.CreationTimeUtc.AddMinutes(5))
                    result.Add(new KeyValuePair<string, NexusFile>(pak, n.Value));
            }
            return result;
        }

        /// <summary>"x.pak|length|modified" (Unix seconds, UTC); switched off (.disabled) or not, it's the same pak.</summary>
        public static string BuiltKey(FileInfo f) =>
            PakComponent.PakName(f.Name) + "|" + f.Length + "|" + new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeSeconds();

        static string NexusKey(string name) => new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        /// <summary>
        /// The texture paks retired on 2026-11-19, when they were rebuilt into the six 993-VRTexture* packs, with the new packs
        /// that hold their textures (every texture is in one of those, byte for byte, and a 993 pak outranks them in game).
        /// They still work on their own. Measured from each pak's index with textures\work\build_six.py's grouping.
        /// </summary>
        public static readonly IDictionary<string, string[]> RetiredTextures = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["990-VRTexturePackEnvironmentPart1_P"] = new[] { "World", "Props" },
            ["990-VRTexturePackEnvironmentPart2_P"] = new[] { "World", "Props" },
            ["990-VRTexturePackEnvironmentPart3_P"] = new[] { "World" },
            ["990-VRTexturePackExtras_P"] = new[] { "World", "Props", "Skins", "GenestealersFX", "Marines", "Weapons" },
            ["990-VRTexturePackExtras2_P"] = new[] { "World", "Props", "Skins", "GenestealersFX", "Marines", "Weapons" },
            ["990-VRTexturePackExtras3_P"] = new[] { "World", "Props", "Skins", "GenestealersFX", "Marines", "Weapons" },
            ["990-VRTexturePackExtras4_P"] = new[] { "World", "GenestealersFX" },
            ["990-VRTexturePackExtras5_P"] = new[] { "Props", "Skins", "GenestealersFX", "Marines", "Weapons" },
            ["990-VRTexturePackFX_P"] = new[] { "World", "Props", "GenestealersFX" },
            ["990-VRTexturePackGenestealer_P"] = new[] { "GenestealersFX" },
            ["990-VRTexturePackTerminator_P"] = new[] { "World", "Skins", "GenestealersFX", "Marines" },
            ["990-VRTexturePackWeaponsCustomization_P"] = new[] { "World", "Skins", "Marines", "Weapons" },
            ["990-VRTexturePackWeapons_P"] = new[] { "Skins", "Weapons" },
            ["991-VRTextureFixes_P"] = new[] { "World", "Props", "Skins", "GenestealersFX", "Marines", "Weapons" },
            ["992-VRTextureUpdates_P"] = new[] { "World", "Props", "Skins", "GenestealersFX", "Marines", "Weapons" },
        };

        static string NewTexturePack(string part) => "993-VRTexture" + part + "_P";

        /// <summary>x.pak, or x.pak.disabled as the launcher switches it off; any other name (a backup, a copy) is not touched.</summary>
        static bool PakOrOff(FileInfo f, string name) =>
            f.Name.Equals(name + ".pak", StringComparison.OrdinalIgnoreCase) || f.Name.Equals(name + ".pak.disabled", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The retired texture paks a player can delete: files with a retired name, on or off, where every new pack that holds
        /// their textures is installed (on or off). Nothing else is ever listed.
        /// </summary>
        public static List<FileInfo> RemovableTextures(IEnumerable<FileInfo> installed)
        {
            var list = installed.ToList();
            bool Have(string name) => list.Any(f => PakOrOff(f, name));
            return list.Where(f =>
            {
                string name = Path.GetFileNameWithoutExtension(PakComponent.PakName(f.Name));
                return RetiredTextures.TryGetValue(name, out var parts) && PakOrOff(f, name) && parts.All(x => Have(NewTexturePack(x)));
            }).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Deletes the retired paks the player confirmed, re-checked against the folder as it is now: a file is deleted only
        /// when it is still in RemovableTextures and its name was in the prompt.
        /// </summary>
        public static int RemoveTextures(IEnumerable<FileInfo> installedNow, ICollection<string> confirmed, Log log)
        {
            int n = 0;
            foreach (var f in RemovableTextures(installedNow).Where(f => confirmed.Contains(f.Name, StringComparer.OrdinalIgnoreCase)))
            {
                Util.DeleteFile(f.FullName);
                log("Removed " + f.Name);
                n++;
            }
            log(n + " old texture pak" + (n == 1 ? "" : "s") + " removed.");
            return n;
        }

        /// <summary>
        /// For a player who still has retired texture paks: the current texture paks on Nexus they haven't installed, each
        /// with the MAIN file that carries it. Every one of those holds textures the retired paks carry, so it is their
        /// update. Empty when no retired pak is installed: a pack left out of a new set on purpose isn't an update.
        /// </summary>
        public static List<KeyValuePair<string, NexusFile>> MissingTextures(IEnumerable<FileInfo> installed, IEnumerable<NexusFile> nexus)
        {
            var have = new HashSet<string>(installed.Select(f => NexusKey(Path.GetFileNameWithoutExtension(PakComponent.PakName(f.Name)))));
            var retired = new HashSet<string>(RetiredTextures.Keys.Select(NexusKey));
            if (!have.Overlaps(retired)) return new List<KeyValuePair<string, NexusFile>>();
            return CurrentTextures(nexus)
                .Where(kv => Regex.IsMatch(kv.Key, @"^99\dvrtexture") && !retired.Contains(kv.Key) && !have.Contains(kv.Key))
                .Select(kv => kv.Value).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The newest LLoD version among the installed paks (-v7.0.4_P), or null.</summary>
        public static string InstalledLlod(IEnumerable<FileInfo> paks) =>
            paks.Select(f => Regex.Match(f.Name, @"-v(\d+(?:\.\d+)*[a-z]?)_P", RegexOptions.IgnoreCase))
                .Where(m => m.Success).Select(m => m.Groups[1].Value)
                .OrderByDescending(v => v, Comparer<string>.Create(CompareVersions)).FirstOrDefault();

        /// <summary>Compares "7.0.4" style versions number by number ("6.0b" counts as 6.0 plus a letter).</summary>
        public static int CompareVersions(string a, string b)
        {
            var x = Regex.Matches(a ?? "", @"\d+").Cast<Match>().Select(m => long.Parse(m.Value)).ToList();
            var y = Regex.Matches(b ?? "", @"\d+").Cast<Match>().Select(m => long.Parse(m.Value)).ToList();
            for (int i = 0; i < Math.Max(x.Count, y.Count); i++)
            {
                long xi = i < x.Count ? x[i] : 0, yi = i < y.Count ? y[i] : 0;
                if (xi != yi) return xi.CompareTo(yi);
            }
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    static class Setup
    {
        /// <summary>
        /// Installs the parts given (profile zip with or without the UEVR zip; the DLSS zip; the FSR zip), then puts the upscaler
        /// back as it was (off, DLSS or FSR). The profile ships r.ScreenPercentage 100, so a VR update alone would otherwise switch
        /// the render scale back.
        /// </summary>
        public static void Install(GamePaths p, Settings s, string profileZip, string uevrZip, string version, string dlssZip, string dlssKey,
            string fsrZip, string fsrKey, Log log, Action<double> progress)
        {
            var before = Dlss.Take(p);
            if (profileZip != null || uevrZip != null) VrMod.Install(p, s, profileZip, uevrZip, version, log, progress);
            if (dlssZip != null) Dlss.Install(p, s, dlssZip, dlssKey, log);
            if (fsrZip != null) Fsr.Install(p, s, fsrZip, fsrKey, log);
            Dlss.Restore(p, before, s, log);
            if (profileZip != null) TextureBudget.Reapply(p, s, log);
        }
    }

    static class Archive
    {
        public static string SevenZip()
        {
            var candidates = new List<string>();
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    try
                    {
                        using (var k = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(@"SOFTWARE\7-Zip"))
                        {
                            foreach (var name in new[] { "Path64", "Path" })
                                if (k?.GetValue(name) is string dir) candidates.Add(Path.Combine(dir, "7z.exe"));
                        }
                    }
                    catch { }
                }
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"7-Zip\7z.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"7-Zip\7z.exe"));
            candidates.Add(@"C:\Program Files\7-Zip\7z.exe");
            return candidates.FirstOrDefault(File.Exists);
        }

        public static void Extract(string archive, string destDir, Action<double> progress)
        {
            Directory.CreateDirectory(destDir);
            string sz = SevenZip();
            if (sz != null) { Extract7z(sz, archive, destDir, progress); return; }
            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                // Not System.IO.Compression: it can't read Deflate64, which Windows Explorer uses for big files.
                ZipReader.ExtractAll(archive, destDir, progress);
                return;
            }
            throw new Exception("7-Zip is needed to unpack " + Path.GetFileName(archive) +
                ". Install it from https://www.7-zip.org, or unpack the archive yourself and choose the .pak files.");
        }

        static void Extract7z(string exe, string archive, string destDir, Action<double> progress)
        {
            var psi = new ProcessStartInfo(exe, "x -y -bso0 -bsp1 \"-o" + destDir + "\" \"" + archive + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            var err = new StringBuilder();
            using (var proc = Process.Start(psi))
            {
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                proc.BeginErrorReadLine();
                var buf = new char[256];
                var tail = new StringBuilder();
                var pct = new Regex(@"(\d{1,3})%");
                int n;
                while ((n = proc.StandardOutput.Read(buf, 0, buf.Length)) > 0)
                {
                    tail.Append(buf, 0, n);
                    if (tail.Length > 512) tail.Remove(0, tail.Length - 64);
                    var m = pct.Matches(tail.ToString());
                    if (m.Count > 0) progress(int.Parse(m[m.Count - 1].Groups[1].Value) / 100.0);
                }
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                    throw new Exception("7-Zip could not unpack " + Path.GetFileName(archive) + " (exit " + proc.ExitCode + "): " + err.ToString().Trim());
            }
        }
    }

    /// <summary>
    /// Unpacks a .zip when 7-Zip isn't installed. System.IO.Compression on .NET Framework can't open Deflate64 entries (zip
    /// method 9), and Windows Explorer's "Send to > Compressed folder" writes big files that way: 992-VRTextureUpdates_P.zip
    /// (a 9.8 GB pak) is method 9, while the 0.5 GB 991 zip is plain Deflate (8). Stored (0) and Deflate entries go through
    /// DeflateStream, Deflate64 through <see cref="Inflate64"/>. Every entry is checked against its size and CRC-32.
    /// </summary>
    static class ZipReader
    {
        public sealed class Entry
        {
            public string Name; // as stored, '/' separated
            public int Method, Flags;
            public long Packed, Size, HeaderOffset;
            public uint Crc;
        }

        public static void ExtractAll(string archive, string destDir, Action<double> progress)
        {
            using (var s = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            {
                var entries = Entries(s).Where(e => !e.Name.EndsWith("/") && !e.Name.EndsWith("\\")).ToList();
                double total = Math.Max(1.0, entries.Sum(e => (double)e.Packed)), done = 0;
                foreach (var e in entries)
                {
                    string dest = Path.GetFullPath(Path.Combine(destDir, e.Name.Replace('/', '\\')));
                    if (!Util.IsUnder(dest, destDir)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    double before = done;
                    Extract(s, e, dest, archive, read => progress((before + read) / total));
                    done += e.Packed;
                    progress(done / total);
                }
            }
        }

        /// <summary>The central directory, Zip64 included (Explorer writes Zip64 for files over 4 GB).</summary>
        public static List<Entry> Entries(Stream s)
        {
            long len = s.Length;
            int tail = (int)Math.Min(len, 22 + 65535);
            var buf = new byte[tail];
            s.Position = len - tail;
            ReadFull(s, buf, tail);
            int eocd = -1;
            for (int i = tail - 22; i >= 0; i--)
                if (U32(buf, i) == 0x06054b50) { eocd = i; break; }
            if (eocd < 0) throw new InvalidDataException("not a zip file (no end of central directory)");
            long count = U16(buf, eocd + 10), cdSize = U32(buf, eocd + 12), cdOffset = U32(buf, eocd + 16);
            if (eocd >= 20 && U32(buf, eocd - 20) == 0x07064b50)
            {
                var rec = new byte[56];
                s.Position = (long)U64(buf, eocd - 20 + 8);
                ReadFull(s, rec, rec.Length);
                if (U32(rec, 0) != 0x06064b50) throw new InvalidDataException("damaged Zip64 end of central directory");
                count = (long)U64(rec, 32);
                cdSize = (long)U64(rec, 40);
                cdOffset = (long)U64(rec, 48);
            }
            if (cdSize < 0 || cdSize > int.MaxValue || cdOffset < 0 || cdOffset + cdSize > len)
                throw new InvalidDataException("damaged central directory");
            var cd = new byte[cdSize];
            s.Position = cdOffset;
            ReadFull(s, cd, cd.Length);
            var list = new List<Entry>();
            var cp437 = Encoding.GetEncoding(437);
            int p = 0;
            for (long n = 0; n < count; n++)
            {
                if (p + 46 > cd.Length || U32(cd, p) != 0x02014b50) throw new InvalidDataException("damaged central directory entry");
                var e = new Entry
                {
                    Flags = U16(cd, p + 8),
                    Method = U16(cd, p + 10),
                    Crc = U32(cd, p + 16),
                    Packed = U32(cd, p + 20),
                    Size = U32(cd, p + 24),
                    HeaderOffset = U32(cd, p + 42),
                };
                int nameLen = U16(cd, p + 28), extraLen = U16(cd, p + 30), commentLen = U16(cd, p + 32);
                if (p + 46 + nameLen + extraLen + commentLen > cd.Length) throw new InvalidDataException("damaged central directory entry");
                e.Name = ((e.Flags & 0x800) != 0 ? Encoding.UTF8 : cp437).GetString(cd, p + 46, nameLen);
                // Zip64 extra field: only the values stored as 0xFFFFFFFF are present, in this order.
                for (int x = p + 46 + nameLen, end = x + extraLen; x + 4 <= end;)
                {
                    int id = U16(cd, x), size = U16(cd, x + 2), q = x + 4;
                    if (id == 1)
                    {
                        if (e.Size == 0xFFFFFFFF && q + 8 <= x + 4 + size) { e.Size = (long)U64(cd, q); q += 8; }
                        if (e.Packed == 0xFFFFFFFF && q + 8 <= x + 4 + size) { e.Packed = (long)U64(cd, q); q += 8; }
                        if (e.HeaderOffset == 0xFFFFFFFF && q + 8 <= x + 4 + size) { e.HeaderOffset = (long)U64(cd, q); }
                    }
                    x += 4 + size;
                }
                list.Add(e);
                p += 46 + nameLen + extraLen + commentLen;
            }
            return list;
        }

        /// <summary>Writes one entry to dest. read gets the compressed bytes consumed so far.</summary>
        public static void Extract(Stream s, Entry e, string dest, string archive, Action<long> read)
        {
            string what = e.Name + " in " + Path.GetFileName(archive);
            if ((e.Flags & 1) != 0)
                throw new Exception(what + " is encrypted. Unpack the archive yourself and choose the .pak files.");
            if (e.Method != 0 && e.Method != 8 && e.Method != 9)
                throw new Exception(what + " uses compression method " + e.Method + ", which needs 7-Zip. Install it from https://www.7-zip.org, " +
                    "or unpack the archive yourself and choose the .pak files.");
            var lh = new byte[30];
            s.Position = e.HeaderOffset;
            ReadFull(s, lh, lh.Length);
            if (U32(lh, 0) != 0x04034b50) throw new InvalidDataException(what + ": damaged local header");
            s.Position = e.HeaderOffset + 30 + U16(lh, 26) + U16(lh, 28);
            var raw = new Slice(s, e.Packed);
            uint crc = 0;
            long written = 0;
            using (var file = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            {
                Action<byte[], int, int> sink = (b, o, n) =>
                {
                    crc = Crc32.Update(crc, b, o, n);
                    file.Write(b, o, n);
                    written += n;
                    read(raw.Done);
                };
                if (e.Method == 9) Inflate64.Run(raw, sink);
                else if (e.Method == 8)
                {
                    using (var d = new DeflateStream(raw, CompressionMode.Decompress, true)) Pump(d, sink);
                }
                else Pump(raw, sink);
            }
            if (written != e.Size || crc != e.Crc)
                throw new InvalidDataException(what + " is damaged (" + (written != e.Size ? "size " + written + " instead of " + e.Size : "CRC check failed") +
                    "). Download it again.");
        }

        static void Pump(Stream src, Action<byte[], int, int> sink)
        {
            var b = new byte[1 << 20];
            int n;
            while ((n = src.Read(b, 0, b.Length)) > 0) sink(b, 0, n);
        }

        static void ReadFull(Stream s, byte[] b, int n)
        {
            for (int o = 0, r; o < n; o += r)
                if ((r = s.Read(b, o, n - o)) <= 0) throw new InvalidDataException("the zip file ends early (truncated download?)");
        }

        static int U16(byte[] b, int i) => b[i] | b[i + 1] << 8;
        static uint U32(byte[] b, int i) => (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24);
        static ulong U64(byte[] b, int i) => U32(b, i) | (ulong)U32(b, i + 4) << 32;

        /// <summary>The next n bytes of a stream, read-only; Done counts the bytes handed out.</summary>
        sealed class Slice : Stream
        {
            readonly Stream s;
            long left;
            public long Done;
            public Slice(Stream s, long length) { this.s = s; left = length; }
            public override int Read(byte[] b, int o, int n)
            {
                if (left <= 0) return 0;
                int r = s.Read(b, o, (int)Math.Min(n, left));
                left -= r; Done += r;
                return r;
            }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
        }
    }

    static class Crc32
    {
        static readonly uint[] T = Table();
        static uint[] Table()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }
        public static uint Update(uint crc, byte[] b, int off, int n)
        {
            crc = ~crc;
            for (int i = off, end = off + n; i < end; i++) crc = T[(crc ^ b[i]) & 0xFF] ^ (crc >> 8);
            return ~crc;
        }
    }

    /// <summary>
    /// Deflate64 decoder (zip method 9, "enhanced deflate"). It is deflate (RFC 1951) with a 64 KB window, length code 285 =
    /// 3 + 16 extra bits (deflate: 258), and distance codes 30/31 = 32769 / 49153 + 14 extra bits.
    /// </summary>
    sealed class Inflate64
    {
        const int Window = 1 << 16, Chunk = 1 << 20;
        static readonly int[] LBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 3 };
        static readonly int[] LExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 16 };
        static readonly int[] DBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073,
                                        4097, 6145, 8193, 12289, 16385, 24577, 32769, 49153 };
        static readonly int[] DExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 14, 14 };
        static readonly byte[] ClOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

        readonly Stream input;
        readonly Action<byte[], int, int> sink;
        readonly byte[] inBuf = new byte[1 << 16];
        int inPos, inLen, pad;
        ulong bits;
        int nbits;
        // History, then new output; slid back to the last 64 KB after each Chunk. The tail room takes one longest match.
        readonly byte[] outBuf = new byte[Window + Chunk + 65538];
        int outPos, flushed;
        // Huffman lookup tables indexed by the next `max` bits: entry = symbol << 4 | code length (0 = no such code).
        readonly int[] lit = new int[1 << 15], dist = new int[1 << 15], cl = new int[1 << 7];
        readonly int[] fixedLit = new int[1 << 9], fixedDist = new int[1 << 5];
        readonly byte[] lens = new byte[288 + 32];

        Inflate64(Stream input, Action<byte[], int, int> sink) { this.input = input; this.sink = sink; }

        public static void Run(Stream input, Action<byte[], int, int> sink) => new Inflate64(input, sink).Go();

        static InvalidDataException Bad(string why) => new InvalidDataException("Deflate64 data is damaged: " + why);

        void Go()
        {
            for (int i = 0; i < 288; i++) lens[i] = (byte)(i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8);
            int fixedLitMax = Build(lens, 0, 288, fixedLit);
            for (int i = 0; i < 32; i++) lens[i] = 5;
            int fixedDistMax = Build(lens, 0, 32, fixedDist);
            bool last;
            do
            {
                last = Bits(1) == 1;
                switch (Bits(2))
                {
                    case 0: Stored(); break;
                    case 1: Codes(fixedLit, fixedLitMax, fixedDist, fixedDistMax); break;
                    case 2:
                        int litMax, distMax;
                        Dynamic(out litMax, out distMax);
                        Codes(lit, litMax, dist, distMax);
                        break;
                    default: throw Bad("invalid block type");
                }
            } while (!last);
            if (nbits < pad * 8) throw Bad("it ends early (truncated download?)");
            if (outPos > flushed) sink(outBuf, flushed, outPos - flushed);
        }

        void Need(int n)
        {
            while (nbits < n)
            {
                if (inPos == inLen)
                {
                    inPos = 0;
                    inLen = input.Read(inBuf, 0, inBuf.Length);
                    if (inLen <= 0)
                    {
                        // Past the end: zero bits so a lookup near the end can peek; Go checks none were used.
                        inLen = 0;
                        if (++pad > 8) throw Bad("it ends early (truncated download?)");
                        nbits += 8;
                        continue;
                    }
                }
                bits |= (ulong)inBuf[inPos++] << nbits;
                nbits += 8;
            }
        }

        int Bits(int n)
        {
            if (n == 0) return 0;
            Need(n);
            int v = (int)(bits & ((1UL << n) - 1));
            bits >>= n;
            nbits -= n;
            return v;
        }

        int Decode(int[] table, int max)
        {
            Need(max);
            int e = table[(int)(bits & ((1UL << max) - 1))];
            int len = e & 15;
            if (len == 0) throw Bad("invalid Huffman code");
            bits >>= len;
            nbits -= len;
            return e >> 4;
        }

        /// <summary>Fills table from canonical code lengths (RFC 1951 3.2.2); returns the longest length (the lookup width).</summary>
        static int Build(byte[] len, int off, int n, int[] table)
        {
            var count = new int[16];
            int max = 0;
            for (int i = 0; i < n; i++) { count[len[off + i]]++; if (len[off + i] > max) max = len[off + i]; }
            if (max == 0) { table[0] = table[1] = 0; return 1; } // no codes: any lookup fails
            count[0] = 0;
            int left = 1;
            for (int b = 1; b <= 15; b++) { left = (left << 1) - count[b]; if (left < 0) throw Bad("over-subscribed Huffman code"); }
            var next = new int[16];
            for (int b = 1, code = 0; b <= 15; b++) { code = (code + count[b - 1]) << 1; next[b] = code; }
            int size = 1 << max;
            Array.Clear(table, 0, size);
            for (int sym = 0; sym < n; sym++)
            {
                int l = len[off + sym];
                if (l == 0) continue;
                int c = next[l]++, r = 0;
                for (int k = 0; k < l; k++) { r = r << 1 | (c & 1); c >>= 1; } // codes are sent most significant bit first
                for (int i = r; i < size; i += 1 << l) table[i] = sym << 4 | l;
            }
            return max;
        }

        void Dynamic(out int litMax, out int distMax)
        {
            int nlit = Bits(5) + 257, ndist = Bits(5) + 1, ncl = Bits(4) + 4;
            if (nlit > 286) throw Bad("too many length codes");
            var clLens = new byte[19];
            for (int i = 0; i < ncl; i++) clLens[ClOrder[i]] = (byte)Bits(3);
            int clMax = Build(clLens, 0, 19, cl);
            for (int i = 0; i < nlit + ndist;)
            {
                int sym = Decode(cl, clMax), rep, val = 0;
                if (sym < 16) { lens[i++] = (byte)sym; continue; }
                if (sym == 16)
                {
                    if (i == 0) throw Bad("repeat with no previous length");
                    val = lens[i - 1];
                    rep = 3 + Bits(2);
                }
                else if (sym == 17) rep = 3 + Bits(3);
                else rep = 11 + Bits(7);
                if (i + rep > nlit + ndist) throw Bad("too many code lengths");
                while (rep-- > 0) lens[i++] = (byte)val;
            }
            if (lens[256] == 0) throw Bad("no end-of-block code");
            litMax = Build(lens, 0, nlit, lit);
            distMax = Build(lens, nlit, ndist, dist);
        }

        void Slide()
        {
            sink(outBuf, flushed, outPos - flushed);
            Buffer.BlockCopy(outBuf, outPos - Window, outBuf, 0, Window);
            outPos = flushed = Window;
        }

        void Stored()
        {
            Bits(nbits & 7);
            int len = Bits(16), nlen = Bits(16);
            if (len != (~nlen & 0xFFFF)) throw Bad("stored block length check failed");
            while (len-- > 0)
            {
                if (outPos >= Window + Chunk) Slide();
                outBuf[outPos++] = (byte)Bits(8);
            }
        }

        void Codes(int[] lt, int lmax, int[] dt, int dmax)
        {
            byte[] o = outBuf;
            while (true)
            {
                if (outPos >= Window + Chunk) Slide();
                int sym = Decode(lt, lmax);
                if (sym < 256) { o[outPos++] = (byte)sym; continue; }
                if (sym == 256) return;
                sym -= 257;
                if (sym >= 29) throw Bad("invalid length code");
                int len = LBase[sym] + Bits(LExtra[sym]);
                int ds = Decode(dt, dmax);
                int d = DBase[ds] + Bits(DExtra[ds]);
                if (d > outPos) throw Bad("distance too far back");
                int from = outPos - d;
                if (d >= len) Buffer.BlockCopy(o, from, o, outPos, len);
                else for (int i = 0; i < len; i++) o[outPos + i] = o[from + i];
                outPos += len;
            }
        }
    }

    /// <summary>
    /// A set of .pak files a component owns in one Paks folder. Disabled = renamed to *.pak.disabled (the engine only mounts
    /// *.pak); any other suffix after .pak (.old, NOTUSED, ...) also counts as a disabled pak of the component.
    /// </summary>
    sealed class PakComponent
    {
        public readonly string Name;
        public readonly string PickHint;
        readonly Func<GamePaths, string> folder;
        readonly Regex owns;
        readonly Func<GamePaths, LlodOverlay> overlay;

        const string Off = ".disabled";
        const string Pending = ".installing";

        public PakComponent(string name, string pickHint, Func<GamePaths, string> folder, Regex owns, Func<GamePaths, LlodOverlay> overlay = null)
        {
            Name = name; PickHint = pickHint; this.folder = folder; this.owns = owns; this.overlay = overlay;
        }

        public string Folder(GamePaths p) => folder(p);
        public LlodOverlay Overlay(GamePaths p) => overlay?.Invoke(p);

        public static string PakName(string fileName)
        {
            int i = fileName.LastIndexOf(".pak", StringComparison.OrdinalIgnoreCase);
            return i < 0 ? fileName : fileName.Substring(0, i + 4);
        }

        public static bool IsEnabled(FileInfo f) => f.Name.EndsWith(".pak", StringComparison.OrdinalIgnoreCase);

        bool Owns(string fileName)
        {
            if (fileName.EndsWith(Pending, StringComparison.OrdinalIgnoreCase)) return false;
            string pak = PakName(fileName);
            return pak.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) && owns.IsMatch(pak);
        }

        public List<FileInfo> Files(GamePaths p)
        {
            var dir = new DirectoryInfo(Folder(p));
            if (!dir.Exists) return new List<FileInfo>();
            return dir.GetFiles().Where(f => Owns(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Name without .pak/_P and without a trailing -vX.Y.Z, so a new version replaces the old one of the same part.</summary>
        public static string Stem(string fileName)
        {
            string s = Path.GetFileNameWithoutExtension(PakName(fileName));
            s = Regex.Replace(s, "_P$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"-v\d+(\.\d+)*[a-z]?$", "", RegexOptions.IgnoreCase);
            return s.ToLowerInvariant();
        }

        public string Describe(GamePaths p)
        {
            var files = Files(p);
            if (files.Count == 0) return "Not installed";
            var versions = files.Select(f => Regex.Match(f.Name, @"-v(\d+(?:\.\d+)*[a-z]?)_P", RegexOptions.IgnoreCase))
                                .Where(m => m.Success).Select(m => "v" + m.Groups[1].Value).Distinct().ToList();
            int on = files.Count(IsEnabled);
            string state = on == files.Count ? "enabled" : on == 0 ? "disabled" : on + " of " + files.Count + " enabled";
            int extra = Overlay(p)?.Count ?? 0;
            return "Installed: " + files.Count + " pak" + (files.Count == 1 ? "" : "s") + ", " + Util.Size(files.Sum(f => f.Length)) +
                   (versions.Count > 0 ? ", " + string.Join(" + ", versions) : "") +
                   (extra > 0 ? " + " + extra + " game files" : "") + " (" + state + ")";
        }

        /// <summary>which: limits the change to these pak names (x.pak); null = all of them, plus the overlay if any.</summary>
        public void SetEnabled(GamePaths p, bool on, Log log, ICollection<string> which = null)
        {
            int changed = 0;
            foreach (var f in Files(p))
            {
                if (IsEnabled(f) == on) continue;
                if (which != null && !which.Contains(PakName(f.Name), StringComparer.OrdinalIgnoreCase)) continue;
                string target = on ? Path.Combine(f.DirectoryName, PakName(f.Name)) : f.FullName + Off;
                if (File.Exists(target)) { log("Skipped " + f.Name + ": " + Path.GetFileName(target) + " already exists"); continue; }
                File.Move(f.FullName, target);
                changed++;
            }
            string what = which != null && which.Count == 1 ? which.First() : Name;
            log(what + (on ? " enabled" : " disabled") + " (" + changed + " pak" + (changed == 1 ? "" : "s") + " renamed).");

            var ov = which == null ? Overlay(p) : null;
            if (ov == null) return;
            if (ov.Count == 0) ov.Adopt(log);
            if (on) ov.Apply(log); else ov.Remove(log);
        }

        /// <summary>
        /// Install and Update replace only the paks the chosen files supersede (same part name, Stem); every other pak of the
        /// component stays where it is. Install leaves the result switched on; Update keeps the disabled state.
        /// New paks land as *.installing first, so a failure leaves the old version in place.
        /// With an overlay, the non-pak files under each archive's SpaceHulkGame folder go to the overlay as well.
        /// </summary>
        public void Install(GamePaths p, IList<string> chosen, bool update, Log log, Action<double> progress)
        {
            string dest = Folder(p);
            Directory.CreateDirectory(dest);
            string staging = Util.Long(Path.Combine(p.Staging, Regex.Replace(Name, @"\W", "")));
            var placed = new List<string>(); // *.installing files
            var placedNames = new List<string>();
            var ov = Overlay(p);
            ov?.ClearStage();
            try
            {
                for (int i = 0; i < chosen.Count; i++)
                {
                    string src = chosen[i];
                    double lo = i / (double)chosen.Count, span = 1.0 / chosen.Count;
                    var found = new List<string>();
                    bool move;
                    Util.DeleteDir(staging);
                    if (src.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(src);
                        move = false;
                    }
                    else
                    {
                        log("Unpacking " + Path.GetFileName(src) + " ...");
                        Archive.Extract(src, staging, f => progress(lo + span * 0.8 * f));
                        found.AddRange(Directory.GetFiles(staging, "*.pak", SearchOption.AllDirectories));
                        move = true; // staging is in the game folder: same volume, instant
                        if (ov != null)
                        {
                            int n = ov.StageFrom(staging);
                            if (n > 0) log("Found " + n + " game files (exe, UE4SS, splash ...) in " + Path.GetFileName(src));
                        }
                    }
                    if (found.Count == 0) log("No .pak files in " + Path.GetFileName(src));

                    foreach (var pak in found)
                    {
                        string name = Path.GetFileName(pak);
                        if (!Owns(name)) { log("Skipped " + name + " (not part of " + Name + ")"); continue; }
                        string target = Path.Combine(dest, name + Pending);
                        var twin = placedNames.FirstOrDefault(x => Stem(x) == Stem(name));
                        if (twin != null)
                            throw new Exception("Both " + twin + " and " + name + " were chosen; choose only one version.");
                        Util.DeleteFile(target);
                        if (move) File.Move(pak, target);
                        else
                        {
                            log("Copying " + name + " ...");
                            Util.CopyFile(pak, target, f => progress(lo + span * 0.8 + span * 0.2 * f));
                        }
                        placed.Add(target);
                        placedNames.Add(name);
                    }
                    Util.DeleteDir(staging);
                    progress(lo + span);
                }
                if (placed.Count == 0) throw new Exception("No " + Name + " .pak files were found in the chosen files.");

                var existing = Files(p);
                bool keepDisabled = update && existing.Count > 0 && existing.All(f => !IsEnabled(f));
                var newStems = new HashSet<string>(placedNames.Select(Stem));
                // Never remove a pak that isn't being replaced: installing one file must not delete the rest of the set.
                foreach (var f in existing.Where(f => newStems.Contains(Stem(f.Name))))
                {
                    Util.DeleteFile(f.FullName);
                    log("Removed " + f.Name);
                }
                foreach (var x in placed)
                {
                    string final = x.Substring(0, x.Length - Pending.Length) + (keepDisabled ? Off : "");
                    File.Move(x, final);
                    log("Installed " + Path.GetFileName(final));
                }
                placed.Clear();
                ov?.Commit(!keepDisabled, log);
                if (keepDisabled) log(Name + " stays disabled.");
            }
            finally
            {
                foreach (var x in placed) try { Util.DeleteFile(x); } catch { }
                try { ov?.ClearStage(); } catch { }
                try { Util.DeleteDir(staging); if (Directory.Exists(p.Staging) && !Directory.EnumerateFileSystemEntries(p.Staging).Any()) Directory.Delete(p.Staging); } catch { }
            }
        }
    }

    /// <summary>
    /// Last Light of Dawn is installed by copying its SpaceHulkGame folder over the game's: besides the paks it replaces the
    /// game exe, the splash image and two movies, and adds UE4SS (dwmapi.dll + ue4ss\). This keeps LLoD's copies and the
    /// vanilla originals (in %LOCALAPPDATA%\SpaceHulkDeathwingVR\llod) so the whole set can be switched without a Steam verify.
    /// overlay.txt lists each file relative to the game folder, "R|" for files that replace a game file, "A|" for added ones.
    /// </summary>
    sealed class LlodOverlay
    {
        /// <summary>SHA-1 of the Steam files LLoD replaces (Enhanced Edition, Steam verify on 2026-10-11).</summary>
        public static readonly IDictionary<string, string> SteamVanilla = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"SpaceHulkGame\Binaries\Win64\SpaceHulkGame-Win64-Shipping.exe"] = "232c92c2606d1298cff9dc8da7ffd318acef8eb6",
            [@"SpaceHulkGame\Content\Movies\SplashScreen.mp4"] = "046899de54f360e9b77c0e32e7b8f3debaf7a6cd",
            [@"SpaceHulkGame\Content\Movies\V_LoadingScreen_Video_MP4_HandBraked.mp4"] = "a9c7d44cd6a517800877b53433b096a748057760",
            [@"SpaceHulkGame\Content\Splash\Splash.bmp"] = "03e556d93c63089509fa28398687289393faf81a",
        };

        const string Ue4ssDll = @"SpaceHulkGame\Binaries\Win64\dwmapi.dll";
        const string Ue4ssDir = @"SpaceHulkGame\Binaries\Win64\ue4ss\";

        readonly GamePaths p;
        readonly IDictionary<string, string> vanilla;

        public LlodOverlay(GamePaths p, IDictionary<string, string> vanillaHashes = null)
        {
            this.p = p;
            vanilla = vanillaHashes ?? SteamVanilla;
        }

        string Root => Path.Combine(p.Data, "llod");
        string ListPath => Path.Combine(Root, "overlay.txt");
        string ModDir => Path.Combine(Root, "mod");
        string VanillaDir => Path.Combine(Root, "vanilla");
        string StageDir => Path.Combine(Root, "mod.new");
        string Game(string rel) => Path.Combine(p.Game, rel);

        public int Count => Load().Count;

        /// <summary>rel -> true if it replaces a game file, false if LLoD adds it.</summary>
        Dictionary<string, bool> Load()
        {
            var list = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(ListPath))
                foreach (var line in File.ReadAllLines(ListPath))
                    if (line.Length > 2 && line[1] == '|') list[line.Substring(2)] = line[0] == 'R';
            return list;
        }

        void Save(Dictionary<string, bool> list)
        {
            Directory.CreateDirectory(Root);
            File.WriteAllLines(ListPath, list.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => (k.Value ? "R|" : "A|") + k.Key));
        }

        static bool IsUe4ss(string rel) =>
            rel.Equals(Ue4ssDll, StringComparison.OrdinalIgnoreCase) || rel.StartsWith(Ue4ssDir, StringComparison.OrdinalIgnoreCase);

        /// <summary>Is the game's copy of rel the vanilla file? Known files by hash; others: anything that isn't LLoD's copy.</summary>
        bool IsVanilla(string rel)
        {
            string target = Game(rel);
            if (!File.Exists(target)) return false;
            if (vanilla.TryGetValue(rel, out var hash)) return Util.Sha1File(target) == hash;
            string mod = Path.Combine(ModDir, rel);
            return File.Exists(mod) && !Util.SameFile(target, mod);
        }

        public void ClearStage() => Util.DeleteDir(StageDir);

        /// <summary>Takes the non-pak files under every SpaceHulkGame folder in an unpacked archive. Returns how many.</summary>
        public int StageFrom(string unpacked)
        {
            int n = 0;
            var roots = Directory.GetDirectories(unpacked, "*", SearchOption.AllDirectories)
                                 .Where(d => Path.GetFileName(d).Equals("SpaceHulkGame", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var root in roots.Where(d => !roots.Any(o => o != d && Util.IsUnder(d, o))))
            {
                foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    string rel = "SpaceHulkGame" + file.Substring(root.Length);
                    if (rel.StartsWith(@"SpaceHulkGame\Content\Paks\", StringComparison.OrdinalIgnoreCase)) continue;
                    string dest = Path.Combine(StageDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.SetAttributes(file, FileAttributes.Normal);
                    if (File.Exists(dest)) Util.ClearReadOnly(dest);
                    File.Copy(file, dest, true);
                    n++;
                }
            }
            return n;
        }

        /// <summary>Moves the staged files into LLoD's store, then puts the set in the game (enable) or takes it out.</summary>
        /// Files already stored stay: an archive without them (Part 2 alone, say) adds to the set, it never takes from it.
        public void Commit(bool enable, Log log)
        {
            var list = Load();
            var staged = Directory.Exists(StageDir)
                ? Directory.GetFiles(StageDir, "*", SearchOption.AllDirectories).Select(f => f.Substring(StageDir.Length + 1)).ToList()
                : new List<string>();
            foreach (var rel in staged)
            {
                if (!list.ContainsKey(rel))
                    list[rel] = vanilla.ContainsKey(rel) || (!IsUe4ss(rel) && File.Exists(Game(rel)));
                Util.CopyOver(Path.Combine(StageDir, rel), Path.Combine(ModDir, rel));
            }
            Save(list);
            ClearStage();
            if (staged.Count > 0) log("Stored " + staged.Count + " Last Light of Dawn game files in " + ModDir);
            if (enable) Apply(log); else Remove(log);
        }

        // "Skip Startup Videos" keeps SplashScreen.mp4 renamed: these work on it in place.
        public void Adopt(Log log) => SkipIntro.Around(p, () => AdoptFiles(log));
        public void Apply(Log log) => SkipIntro.Around(p, () => ApplyFiles(log));
        public void Remove(Log log) => SkipIntro.Around(p, () => RemoveFiles(log));

        /// <summary>LLoD installed by hand: take over UE4SS and every known game file that isn't vanilla.</summary>
        void AdoptFiles(Log log)
        {
            var list = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var candidates = new List<string>();
            if (File.Exists(Game(Ue4ssDll))) candidates.Add(Ue4ssDll);
            if (Directory.Exists(Game(Ue4ssDir)))
                candidates.AddRange(Directory.GetFiles(Game(Ue4ssDir), "*", SearchOption.AllDirectories).Select(f => f.Substring(p.Game.Length + 1)));
            foreach (var rel in candidates) list[rel] = false;
            foreach (var rel in vanilla.Keys)
                if (File.Exists(Game(rel)) && !IsVanilla(rel)) list[rel] = true;
            if (list.Count == 0) return;
            foreach (var rel in list.Keys) Util.CopyOver(Game(rel), Path.Combine(ModDir, rel));
            Save(list);
            log("Took over " + list.Count + " Last Light of Dawn game files that were installed by hand (UE4SS, exe, splash ...).");
        }

        void ApplyFiles(Log log)
        {
            int captured = 0, applied = 0;
            foreach (var kv in Load())
            {
                string rel = kv.Key, mod = Path.Combine(ModDir, rel), keep = Path.Combine(VanillaDir, rel);
                if (kv.Value && !File.Exists(keep) && IsVanilla(rel)) { Util.CopyOver(Game(rel), keep); captured++; }
                if (File.Exists(mod)) { Util.CopyOver(mod, Game(rel)); applied++; }
            }
            if (captured > 0) log("Saved " + captured + " vanilla game file(s) to " + VanillaDir);
            log("Last Light of Dawn game files in place (" + applied + ").");
        }

        void RemoveFiles(Log log)
        {
            int missing = 0, restored = 0, removed = 0;
            foreach (var kv in Load())
            {
                switch (RemoveOne(kv.Key, kv.Value))
                {
                    case 1: restored++; break;
                    case 2: removed++; break;
                    case -1: missing++; break;
                }
            }
            log("Vanilla game files restored: " + restored + ", Last Light of Dawn files removed: " + removed + ".");
            if (missing > 0)
                log(missing + " file(s) have no saved vanilla copy and were left as they are. Verify the game files in Steam once " +
                    "while Last Light of Dawn is off; the next time it is turned on, the launcher saves the vanilla files.");
        }

        /// <summary>1 restored, 2 deleted, -1 vanilla copy missing, 0 nothing to do.</summary>
        int RemoveOne(string rel, bool replaces)
        {
            string target = Game(rel), keep = Path.Combine(VanillaDir, rel);
            if (replaces)
            {
                if (File.Exists(keep)) { Util.CopyOver(keep, target); return 1; }
                return File.Exists(target) && !IsVanilla(rel) ? -1 : 0;
            }
            if (!File.Exists(target)) return 0;
            Util.DeleteFile(target);
            for (var dir = Path.GetDirectoryName(target); Util.IsUnder(dir, Path.Combine(p.Game, "SpaceHulkGame")); dir = Path.GetDirectoryName(dir))
            {
                if (Directory.EnumerateFileSystemEntries(dir).Any()) break;
                Directory.Delete(dir);
            }
            return 2;
        }
    }

    /// <summary>
    /// UEVR's injector keeps its OpenXR / OpenVR choice in a .NET user.config at
    /// %LOCALAPPDATA%\praydog\UEVRInjector_Path_[hash]\[file version]\user.config, and writes that choice into the profile's
    /// Frontend_RequestedRuntime on every injection. [hash] is how System.Configuration names the folder: base32 of the SHA-1
    /// of the upper-cased exe path, written as a BinaryWriter string.
    /// </summary>
    static class InjectorSettings
    {
        public static string Folder(GamePaths p) => Path.Combine(p.Local, "praydog", "UEVRInjector_Path_" + Hash(p.Injector));

        public static string Hash(string exePath)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms, new UTF8Encoding(false)))
            using (var sha = SHA1.Create())
            {
                w.Write(Path.GetFullPath(exePath).ToLowerInvariant().ToUpperInvariant());
                w.Flush();
                return Base32(sha.ComputeHash(ms.ToArray()));
            }
        }

        static string Base32(byte[] buf)
        {
            const string chars = "abcdefghijklmnopqrstuvwxyz012345";
            var sb = new StringBuilder();
            int i = 0;
            do
            {
                byte b0 = i < buf.Length ? buf[i++] : (byte)0, b1 = i < buf.Length ? buf[i++] : (byte)0, b2 = i < buf.Length ? buf[i++] : (byte)0,
                     b3 = i < buf.Length ? buf[i++] : (byte)0, b4 = i < buf.Length ? buf[i++] : (byte)0;
                sb.Append(chars[b0 & 0x1F]).Append(chars[b1 & 0x1F]).Append(chars[b2 & 0x1F]).Append(chars[b3 & 0x1F]).Append(chars[b4 & 0x1F]);
                sb.Append(chars[((b0 & 0xE0) >> 5) | ((b3 & 0x60) >> 2)]);
                sb.Append(chars[((b1 & 0xE0) >> 5) | ((b4 & 0x60) >> 2)]);
                int c = b2 >> 5;
                if ((b3 & 0x80) != 0) c |= 0x08;
                if ((b4 & 0x80) != 0) c |= 0x10;
                sb.Append(chars[c]);
            } while (i < buf.Length);
            return sb.ToString();
        }

        /// <summary>Selects OpenXR in every user.config of this injector (creates one if it has never run), keeping its other settings.</summary>
        public static void UseOpenXr(GamePaths p, Log log)
        {
            string dir = Folder(p);
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "user.config", SearchOption.AllDirectories).ToList() : new List<string>();
            if (files.Count == 0)
                files.Add(Path.Combine(dir, FileVersionInfo.GetVersionInfo(p.Injector).FileVersion ?? "1.0.0.0", "user.config"));
            foreach (var file in files)
            {
                XDocument doc;
                try { doc = File.Exists(file) ? XDocument.Load(file) : Template(); } catch { doc = Template(); }
                var section = doc.Root?.Element("userSettings")?.Element("UEVR.MainWindowSettings");
                if (section == null) { doc = Template(); section = doc.Root.Element("userSettings").Element("UEVR.MainWindowSettings"); }
                SetValue(section, "OpenXRRadio", "True");
                SetValue(section, "OpenVRRadio", "False");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                doc.Save(file);
            }
            log("UEVR injector set to OpenXR (" + dir + ").");
        }

        static void SetValue(XElement section, string name, string value)
        {
            var setting = section.Elements("setting").FirstOrDefault(e => (string)e.Attribute("name") == name);
            if (setting == null)
                section.Add(setting = new XElement("setting", new XAttribute("name", name), new XAttribute("serializeAs", "String"), new XElement("value")));
            setting.SetElementValue("value", value);
        }

        static XDocument Template()
        {
            const string asm = "System.Configuration.ConfigurationManager, Version=6.0.0.0, Culture=neutral, PublicKeyToken=cc7b13ffcd2ddd51";
            return new XDocument(new XDeclaration("1.0", "utf-8", null),
                new XElement("configuration",
                    new XElement("configSections",
                        new XElement("sectionGroup", new XAttribute("name", "userSettings"), new XAttribute("type", "System.Configuration.UserSettingsGroup, " + asm),
                            new XElement("section", new XAttribute("name", "UEVR.MainWindowSettings"), new XAttribute("type", "System.Configuration.ClientSettingsSection, " + asm),
                                new XAttribute("allowExeDefinition", "MachineToLocalUser"), new XAttribute("requirePermission", "false")))),
                    new XElement("userSettings", new XElement("UEVR.MainWindowSettings"))));
        }
    }

    /// <summary>
    /// Flatscreen's start (user 2026-12-04, "Black until ours"; flatscreen\PLAN.md "Start screen in flat"). A flatscreen game gets
    /// UEVR 8 s after its window (FlatMode.Inject), after the title screen is up, so the title came up stock and only later ours.
    /// With Skip Startup Videos on, a flatscreen game therefore plays a silent black video in the startup video's place:
    /// BPW_SplashVideo holds black (its 30 s safety timer at most) while UEVR loads, and MainMenuTweaks ends it with the video's
    /// own skip once the title's hooks are in, so the title is ours from its first frame, as in VR. The video's sound is a
    /// separate cue (SpawnSound2D once the video opens), silenced by a pak that is in ~mods only for that game. The marker in
    /// the profile's data folder tells the script the black video is in place. Both files are the launcher's own (embedded,
    /// flatscreen\splash) and are recognised by their bytes, so nothing here deletes a file it did not put there.
    /// </summary>
    static class FlatSplash
    {
        public const string Video = "FlatSplash.mp4", Pak = "994-ZZFlatQuietSplash_P.pak", Marker = "zz_flat_splash.txt";

        static readonly Lazy<byte[]> video = new Lazy<byte[]>(() => Resource(Video)), pak = new Lazy<byte[]>(() => Resource(Pak));
        internal static byte[] VideoBytes => video.Value;
        internal static byte[] PakBytes => pak.Value;

        static byte[] Resource(string name)
        {
            using (var s = typeof(FlatSplash).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) throw new Exception("This launcher build is missing its " + name + ".");
                using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
            }
        }

        internal static string PakPath(GamePaths p) => Path.Combine(p.Mods, Pak);
        internal static string MarkerPath(GamePaths p) => Path.Combine(p.Profile, "data", Marker);

        /// <summary>The file holds exactly these bytes (a file that cannot be read is not ours).</summary>
        static bool Holds(string path, byte[] bytes)
        {
            try
            {
                var f = new FileInfo(path);
                return f.Exists && f.Length == bytes.Length && File.ReadAllBytes(path).SequenceEqual(bytes);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>The file is flatscreen's black video.</summary>
        public static bool IsVideo(string path) => Holds(path, VideoBytes);

        /// <summary>
        /// FlatMode.Enter: with Skip Startup Videos on (SkipIntro.Reapply has run), the black video in the movie's place, the quiet
        /// pak in ~mods and the marker. Nothing when the switch is off (the real video plays), or when a file that is not ours is
        /// in either place. True if it is in place.
        /// </summary>
        public static bool Apply(GamePaths p, Log log)
        {
            if (!SkipIntro.On(p)) return false;
            string live = SkipIntro.Live(p), quiet = PakPath(p);
            if ((File.Exists(live) && !IsVideo(live)) || (File.Exists(quiet) && !Holds(quiet, PakBytes)))
            {
                log("Flatscreen: the startup video stays skipped (" + (File.Exists(live) && !IsVideo(live) ? live : quiet) +
                    " is not the launcher's); the stock title screen shows until the scripts are in.");
                return false;
            }
            Directory.CreateDirectory(p.Mods);
            File.WriteAllBytes(quiet, PakBytes);
            File.WriteAllBytes(live, VideoBytes);
            Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath(p)));
            File.WriteAllText(MarkerPath(p), "black\r\n");
            log("Flatscreen: a silent black video in the startup video's place (" + live + ", sound off by " + quiet +
                ") until the scripts end it; " + MarkerPath(p) + " says \"black\".");
            return true;
        }

        /// <summary>FlatMode.Leave: the black video, the quiet pak and the marker gone; each file only if it is ours. Returns how
        /// many of the two were there.</summary>
        public static int Remove(GamePaths p)
        {
            int n = 0;
            foreach (var (path, bytes) in new[] { (SkipIntro.Live(p), VideoBytes), (PakPath(p), PakBytes) })
            {
                if (!Holds(path, bytes)) continue;
                Util.DeleteFile(path);
                n++;
            }
            Util.DeleteFile(MarkerPath(p));
            return n;
        }
    }

    /// <summary>
    /// Flatscreen mode (Launcher.LaunchFlat). The resting state on disk is always VR. A flatscreen game changes three things
    /// for as long as it runs, and Leave puts them back: the watcher when the game exits, and before every launch, VR install
    /// and pak toggle, and when the launcher starts.
    /// - The VR-only paks in ~mods are renamed to *.pak.vronly (paks mount when the game starts).
    /// - The profile's data\zz_mode.txt says "flat": scripts\libs\zzmode.lua tells the VR-only scripts to stand down.
    /// - The game's display settings are flatscreen's own (DisplaySettings).
    /// - The VR-only lines of the profile's user_script.txt are commented out (FlatCvars, 2026-12-04).
    /// - The VR-only profile files (VrOnlyProfileFiles) are renamed to *.vronly too (2026-12-04).
    /// - With Skip Startup Videos on, a black video holds the start until the scripts are in (FlatSplash, 2026-12-04).
    /// - UEVR's settings that the flatscreen UEVR leaves out of the profile's config.txt are put back (FlatConfig, 2026-12-05).
    /// flatscreen.txt in the launcher's data folder lists the renamed paks from just before they are renamed until they are back.
    /// </summary>
    static class FlatMode
    {
        public const string Suffix = ".vronly";

        /// <summary>
        /// Profile files that change the game for VR and that UEVR applies in either mode, relative to the profile folder.
        /// uobjecthook\7284122074804062800_props.json = UEVR's saved property override on Player Controller > MyHUD: CrossairScale 0
        /// (half of the VR reticle cut; UIPeek, VR-only, does the rest) and ReticleTextureScale held at 1.09. UEVR writes it every
        /// engine tick with or without a headset (UObjectHook::update_persistent_states, from on_pre_engine_tick), and reads the
        /// folder when it loads, so a flatscreen game must start without it. User 2026-12-04: "flatscreen should have all stock HUD
        /// elements, unmodified by our code".
        /// </summary>
        public static readonly string[] VrOnlyProfileFiles = { @"uobjecthook\7284122074804062800_props.json" };

        /// <summary>The VR-only profile files renamed to *.vronly; returns how many.</summary>
        static int ParkProfileFiles(GamePaths p)
        {
            int n = 0;
            foreach (var rel in VrOnlyProfileFiles)
            {
                string on = Path.Combine(p.Profile, rel);
                if (!File.Exists(on)) continue;
                Util.DeleteFile(on + Suffix);
                File.Move(on, on + Suffix);
                n++;
            }
            return n;
        }

        /// <summary>The renamed VR-only profile files back under their own names; one already back (an install) wins. Returns how many.</summary>
        static int RestoreProfileFiles(GamePaths p)
        {
            int n = 0;
            foreach (var rel in VrOnlyProfileFiles)
            {
                string on = Path.Combine(p.Profile, rel), parked = on + Suffix;
                if (!File.Exists(parked)) continue;
                if (File.Exists(on)) Util.DeleteFile(parked);
                else { File.Move(parked, on); n++; }
            }
            return n;
        }
        public const string Flat = "flat", Vr = "vr";
        /// <summary>How long the game window presents before UEVR is loaded (see Inject).</summary>
        public static int SettleSeconds = 8;

        /// <summary>Release paks that replace game files for VR reasons (flatscreen\PLAN.md "Paks"; user decisions 2026-12-03).</summary>
        public static readonly string[] VrOnlyPaks =
        {
            "450-VR_CustomizationScreenFix_P.pak", "950-ZZWristSweep_P.pak", "951-ZZElbowBend_P.pak", "953-ZZHeavyFlamerCanister_P.pak",
            "957-ZZRedemptionMags_P.pak", "958-ZZPsygateNoCircle_P.pak", "961-ZZTutoHoloFloor_P.pak", "962-ZZHoodHide_P.pak",
            "963-ZZNoFade_P.pak", "964-ZZPauseNoDim_P.pak", "967-ZZNarthDrill_P.pak", "971-ZZReloadTint_P.pak", "972-ZZSashHide_P.pak",
            "974-ZZHeavyFlamerBay_P.pak", "976-ZZWristCap_P.pak", "977-ZZClawBlades_P.pak", "979-ZZElbowFlex_P.pak",
            "980-ZZClawBladesAssault_P.pak",
        };

        /// <summary>The backend and what it loads from its own folder. Never the VR runtime loaders: without them UEVR starts no VR.</summary>
        static readonly string[] UevrFiles = { "UEVRBackend.dll", "LuaVR.dll", "PDAFWPlugin.dll" };
        static readonly string[] Runtimes = { "openxr_loader.dll", "openvr_api.dll" };

        /// <summary>The scripts' mode switch; a VR release without it has no flatscreen support.</summary>
        public static string ModeLib(GamePaths p) => Path.Combine(p.Scripts, "libs", "zzmode.lua");
        public static bool Supported(GamePaths p) => File.Exists(ModeLib(p));
        public static string ModePath(GamePaths p) => Path.Combine(p.Profile, "data", "zz_mode.txt");
        static string StatePath(GamePaths p) => Path.Combine(p.Data, "flatscreen.txt");
        /// <summary>A flatscreen game is set up or running (or ended without its watcher).</summary>
        public static bool Active(GamePaths p) => File.Exists(StatePath(p));

        public static void WriteMode(GamePaths p, string mode)
        {
            if (!Directory.Exists(p.Profile)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(ModePath(p)));
            File.WriteAllText(ModePath(p), mode + "\r\n");
        }

        public static string ReadMode(GamePaths p)
        {
            try { return File.Exists(ModePath(p)) ? File.ReadAllText(ModePath(p)).Trim().ToLowerInvariant() : null; }
            catch (Exception) { return null; }
        }

        /// <summary>Copies UEVR's backend files from the VR install's UEVR folder to UEVR-flat when they differ; returns the backend.</summary>
        public static string PrepareUevr(GamePaths p, Log log)
        {
            int copied = 0;
            foreach (var name in UevrFiles)
            {
                string src = Path.Combine(p.Uevr, name), dest = Path.Combine(p.UevrFlat, name);
                if (!File.Exists(src)) throw new Exception(src + " is missing. Update under Space Hulk Deathwing VR first.");
                if (File.Exists(dest) && Util.SameFile(src, dest)) continue;
                Util.CopyOver(src, dest);
                copied++;
            }
            if (copied > 0) log("UEVR for flatscreen: " + copied + " file(s) copied to " + p.UevrFlat);
            return Path.Combine(p.UevrFlat, UevrFiles[0]);
        }

        /// <summary>Before a flatscreen game starts (not while one runs): VR-only paks renamed, zz_mode "flat", flatscreen's display settings.</summary>
        public static void Enter(GamePaths p, Log log)
        {
            if (Active(p)) Leave(p, log);
            var park = Directory.Exists(p.Mods) ? VrOnlyPaks.Where(n => File.Exists(Path.Combine(p.Mods, n))).ToList() : new List<string>();
            Directory.CreateDirectory(p.Data);
            File.WriteAllLines(StatePath(p), park); // first: a launcher stopped part-way still gets everything back
            int files = 0;
            try
            {
                DisplaySettings.Switch(p, Vr, Flat, log);
                try { FlatKeys.Apply(p, log); }
                catch (Exception ex) { log("Flatscreen default keys not set: " + ex.Message); }
                FlatCvars.Apply(p, log);
                foreach (var n in park)
                {
                    string on = Path.Combine(p.Mods, n);
                    Util.DeleteFile(on + Suffix);
                    File.Move(on, on + Suffix);
                }
                files = ParkProfileFiles(p);
                FlatConfig.Save(p);
                FlatSplash.Apply(p, log);
                WriteMode(p, Flat);
            }
            catch
            {
                Leave(p, log);
                throw;
            }
            log("Flatscreen: " + park.Count + " VR-only pak(s) renamed to *.pak" + Suffix + " in " + p.Mods + "; " + files + " VR-only profile file(s) renamed to *"
                + Suffix + "; " + ModePath(p) + " says \"flat\".");
        }

        /// <summary>
        /// Puts the VR state back after a flatscreen game: the renamed paks, zz_mode, VR's display settings. Nothing while the game
        /// runs (its paks are open, and it writes its settings when it exits): false then. A pak that is back under its own name
        /// (an install, a Steam verify) wins over the renamed copy.
        /// </summary>
        public static bool Leave(GamePaths p, Log log)
        {
            if (Util.GameRunning()) return false;
            bool active = Active(p);
            var names = new List<string>(VrOnlyPaks);
            if (active)
                names.AddRange(File.ReadAllLines(StatePath(p)).Select(l => l.Trim())
                    .Where(l => l.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) && l.IndexOfAny(Path.GetInvalidFileNameChars()) < 0));
            int back = 0;
            foreach (var n in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string on = Path.Combine(p.Mods, n), parked = on + Suffix;
                if (!File.Exists(parked)) continue;
                if (File.Exists(on)) Util.DeleteFile(parked);
                else { File.Move(parked, on); back++; }
            }
            int cvars = FlatCvars.Restore(p);
            int files = RestoreProfileFiles(p);
            int config = FlatConfig.Restore(p, log);
            int splash = FlatSplash.Remove(p);
            bool wasFlat = ReadMode(p) == Flat;
            // Any sign of a flatscreen game (its record may be gone): the display settings on disk are flatscreen's.
            bool session = active || back > 0 || cvars > 0 || files > 0 || config > 0 || splash > 0 || wasFlat;
            if (session) DisplaySettings.Switch(p, Flat, Vr);
            if (wasFlat) WriteMode(p, Vr);
            if (active) File.Delete(StatePath(p));
            if (session)
                log("VR state restored after a flatscreen game: " + back + " VR-only pak(s) renamed back in " + p.Mods + "; " + cvars +
                    " VR-only line(s) of " + p.UserScript + " back on; " + files + " VR-only profile file(s) back; " + config +
                    " UEVR setting(s) back in config.txt; " + splash +
                    " black-start file(s) removed; " + ModePath(p) + " says \"vr\".");
            return true;
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAllocEx(IntPtr h, IntPtr addr, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool VirtualFreeEx(IntPtr h, IntPtr addr, UIntPtr size, uint type);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr h, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr written);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateRemoteThread(IntPtr h, IntPtr attr, UIntPtr stack, IntPtr start, IntPtr param, uint flags, out uint tid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr mod, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetExitCodeThread(IntPtr h, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);

        static List<string> Modules(Process game)
        {
            game.Refresh();
            try { return game.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).ToList(); }
            catch (Exception) { return new List<string>(); }
        }

        /// <summary>
        /// Loads UEVR's backend into the game (LoadLibraryW on a thread in it), as flatscreen\inject\FlatInject.cs does. Waits until
        /// the window has presented for SettleSeconds first: UEVR hooking DXGI during the Steam overlay's first presents strips the
        /// overlay's hooks, and the first resolution change is then faked (memory uevr-strips-steam-overlay-dxgi-hooks, 2026-12-03).
        /// </summary>
        public static void Inject(Process game, string dll, Log log)
        {
            double up = 0;
            try { up = (DateTime.Now - game.StartTime).TotalSeconds; } catch (Exception) { }
            if (up < SettleSeconds + 5)
            {
                log("Letting the game run for " + SettleSeconds + " s before loading UEVR ...");
                Thread.Sleep(SettleSeconds * 1000);
            }
            if (game.HasExited) throw new Exception("The game exited before UEVR was loaded.");
            var loaded = Modules(game);
            var runtime = loaded.Where(m => Runtimes.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
            if (runtime.Count > 0) throw new Exception("A VR runtime (" + string.Join(", ", runtime) + ") is already loaded in the game, so UEVR was not loaded for flatscreen.");
            if (loaded.Contains(UevrFiles[0], StringComparer.OrdinalIgnoreCase)) { log("UEVR is already loaded in the game."); return; }

            const uint ALL = 0x1F0FFF, COMMIT_RESERVE = 0x3000, RW = 0x04, RELEASE = 0x8000;
            string failed = "UEVR could not be loaded into the game, so it runs without the mod's scripts: ";
            IntPtr h = OpenProcess(ALL, false, game.Id);
            if (h == IntPtr.Zero) throw new Exception(failed + "OpenProcess error " + Marshal.GetLastWin32Error() + ".");
            try
            {
                byte[] path = Encoding.Unicode.GetBytes(dll + "\0");
                IntPtr mem = VirtualAllocEx(h, IntPtr.Zero, (UIntPtr)path.Length, COMMIT_RESERVE, RW);
                if (mem == IntPtr.Zero) throw new Exception(failed + "VirtualAllocEx error " + Marshal.GetLastWin32Error() + ".");
                try
                {
                    if (!WriteProcessMemory(h, mem, path, (UIntPtr)path.Length, out _)) throw new Exception(failed + "WriteProcessMemory error " + Marshal.GetLastWin32Error() + ".");
                    // kernel32 sits at the same address in every process of a session
                    IntPtr load = GetProcAddress(GetModuleHandleW("kernel32.dll"), "LoadLibraryW");
                    IntPtr t = CreateRemoteThread(h, IntPtr.Zero, UIntPtr.Zero, load, mem, 0, out _);
                    if (t == IntPtr.Zero) throw new Exception(failed + "CreateRemoteThread error " + Marshal.GetLastWin32Error() + ".");
                    uint result;
                    try
                    {
                        if (WaitForSingleObject(t, 30000) != 0) throw new Exception(failed + "the loader thread did not finish within 30 s.");
                        GetExitCodeThread(t, out result);
                    }
                    finally { CloseHandle(t); }
                    if (result == 0) throw new Exception(failed + dll + " did not load.");
                }
                finally { VirtualFreeEx(h, mem, UIntPtr.Zero, RELEASE); }
            }
            finally { CloseHandle(h); }
            log("UEVR loaded for flatscreen (" + dll + ").");
        }
    }

    /// <summary>
    /// UEVR's profile config.txt across a flatscreen game (2026-12-05). UEVR saves config.txt with the settings of the parts that
    /// run, so the flatscreen UEVR (no VR runtime) wrote it without the OpenXR_* lines (found 2026-12-05: OpenXR_ResolutionScale
    /// and 7 more gone after the 12-04 flatscreen games), and a player's own value for one of them would be back at UEVR's default
    /// in VR. Enter keeps a copy (config-vr.txt in the launcher's data folder); Leave adds back each setting the copy has and
    /// config.txt lacks, with the copy's value, and changes nothing else (a setting the flatscreen game changed keeps its new
    /// value). Then the copy goes.
    /// </summary>
    static class FlatConfig
    {
        public static string Live(GamePaths p) => Path.Combine(p.Profile, "config.txt");
        public static string Copy(GamePaths p) => Path.Combine(p.Data, "config-vr.txt");
        static string Key(string line) { int i = line.IndexOf('='); return i > 0 ? line.Substring(0, i).Trim() : null; }

        public static void Save(GamePaths p)
        {
            if (!File.Exists(Live(p))) return;
            Directory.CreateDirectory(p.Data);
            File.Copy(Live(p), Copy(p), true);
        }

        /// <summary>Returns how many settings were added back.</summary>
        public static int Restore(GamePaths p, Log log)
        {
            string copy = Copy(p), live = Live(p);
            if (!File.Exists(copy)) return 0;
            var saved = File.ReadAllLines(copy).Where(l => Key(l) != null).ToList();
            int n = 0;
            if (!File.Exists(live))
            {
                if (Directory.Exists(p.Profile)) { File.Copy(copy, live); n = saved.Count; }
            }
            else
            {
                string text = File.ReadAllText(live);
                var have = new HashSet<string>(text.Split('\n').Select(l => Key(l.TrimEnd('\r'))).Where(k => k != null), StringComparer.Ordinal);
                var missing = saved.Where(l => !have.Contains(Key(l))).ToList();
                if (missing.Count > 0)
                {
                    string nl = text.Contains("\r\n") || text.IndexOf('\n') < 0 ? "\r\n" : "\n";
                    var sb = new StringBuilder(text);
                    if (text.Length > 0 && !text.EndsWith("\n")) sb.Append(nl);
                    foreach (var l in missing) sb.Append(l).Append(nl);
                    File.WriteAllText(live, sb.ToString());
                    n = missing.Count;
                    log("UEVR settings the flatscreen game left out of " + live + " put back: " + string.Join(", ", missing.Select(Key)) + ".");
                }
            }
            Util.DeleteFile(copy);
            return n;
        }
    }

    /// <summary>
    /// The game's display settings (GameUserSettings.ini, [/Script/SpaceHulkGame.SHUserSettings]), kept per mode: a flatscreen
    /// game's fullscreen choice must not carry into VR (found 2026-12-03: VR came up stretched 32:9), nor VR's into flatscreen.
    /// Switch keeps what the game last wrote as the old mode's values and writes the new mode's. The first flatscreen game gets
    /// borderless fullscreen at the main monitor's resolution. Only these keys are touched; the rest of the file stays as it is.
    /// </summary>
    static class DisplaySettings
    {
        const string Section = "[/Script/SpaceHulkGame.SHUserSettings]";
        public static readonly string[] Keys =
        {
            "FullscreenMode", "PreferredFullscreenMode", "ResolutionSizeX", "ResolutionSizeY",
            "LastUserConfirmedResolutionSizeX", "LastUserConfirmedResolutionSizeY",
        };

        public static string SavedPath(GamePaths p, string mode) => Path.Combine(p.Data, "display-" + mode + ".txt");

        /// <summary>Not while the game runs: it writes the file when it exits.</summary>
        public static void Switch(GamePaths p, string from, string to, Log log = null)
        {
            string ini = p.GameUserSettingsIni;
            if (!File.Exists(ini)) return; // the game has not run yet; it writes its own defaults
            var current = Read(ini);
            if (current.Count > 0)
            {
                Directory.CreateDirectory(p.Data);
                File.WriteAllLines(SavedPath(p, from), Keys.Where(current.ContainsKey).Select(k => k + "=" + current[k]));
            }
            var next = Load(SavedPath(p, to)) ?? (to == FlatMode.Flat ? FlatDefault() : null);
            if (next != null && to == FlatMode.Flat)
            {
                var desk = Desktop();
                string why = FitBoot(current, next, desk[0], desk[1]);
                if (why != null) log?.Invoke(why);
            }
            if (next != null && next.Count > 0) Write(ini, next);
        }

        /// <summary>The primary monitor's size in pixels, as the game's startup reads it (tests swap it).</summary>
        internal static Func<int[]> Desktop = () => new[] { GetSystemMetrics(0), GetSystemMetrics(1) }; // SM_CXSCREEN, SM_CYSCREEN

        /// <summary>
        /// UE 4.14's startup (UGameEngine::ConditionallyOverrideSettings, before the window exists) keeps a Windowed size only when
        /// it is smaller than the desktop both ways. Any other size becomes the largest "convenient" window below the desktop, and
        /// on a 32:9 desktop none fits, so 1280x720. The graphics menu's Apply skips that check, so the full size came back only
        /// after an Apply (user, 2026-12-04: 5120x1440 windowed on a 5120x1440 desktop). Such a window covers the whole monitor
        /// anyway: it starts borderless (EWindowMode 1, which the check sizes to the desktop) instead. A smaller window stays windowed.
        /// Flatscreen only (VR's window is ZZ_UIRes.lua's). Returns the log line when it changed the mode, else null.
        /// </summary>
        internal static string FitBoot(Dictionary<string, string> current, Dictionary<string, string> next, int deskW, int deskH)
        {
            if (deskW <= 0 || deskH <= 0) return null;
            string Get(string k) => next.TryGetValue(k, out string v) ? v : current.TryGetValue(k, out v) ? v : null;
            if (!int.TryParse(Get("FullscreenMode"), out int mode) || mode != 2) return null;
            int.TryParse(Get("ResolutionSizeX"), out int x);
            int.TryParse(Get("ResolutionSizeY"), out int y);
            if (x > 0 && x < deskW && y > 0 && y < deskH) return null;
            next["FullscreenMode"] = "1";
            return "Flatscreen: the saved window (windowed, " + x + "x" + y + ") is not smaller than the " + deskW + "x" + deskH +
                " desktop, which the game's startup shrinks until an Apply in the graphics menu; it starts borderless at " + deskW + "x" + deskH + " instead.";
        }

        static bool Valid(string key, string value) =>
            Keys.Contains(key, StringComparer.OrdinalIgnoreCase) && Regex.IsMatch(value, @"^-?\d{1,6}$");

        static Dictionary<string, string> Parse(IEnumerable<string> lines)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines)
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                if (Valid(k, v)) d[Keys.First(x => x.Equals(k, StringComparison.OrdinalIgnoreCase))] = v;
            }
            return d;
        }

        static Dictionary<string, string> Load(string file)
        {
            try { return File.Exists(file) ? Parse(File.ReadAllLines(file)) : null; }
            catch (Exception) { return null; }
        }

        internal static string ReadText(string ini, out Encoding enc)
        {
            using (var r = new StreamReader(ini, new UTF8Encoding(false), true))
            {
                string text = r.ReadToEnd();
                enc = r.CurrentEncoding;
                return text;
            }
        }

        internal static List<string> Lines(string text) => text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();

        /// <summary>The section's lines: from the one after its header to the next header (end exclusive); start -1 when absent.</summary>
        static void Find(List<string> lines, out int start, out int end)
        {
            start = lines.FindIndex(l => l.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
            end = start;
            if (start < 0) return;
            end = start + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith("[")) end++;
        }

        public static Dictionary<string, string> Read(string ini)
        {
            var lines = Lines(ReadText(ini, out _));
            Find(lines, out int start, out int end);
            return start < 0 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : Parse(lines.Skip(start + 1).Take(end - start - 1));
        }

        public static void Write(string ini, Dictionary<string, string> values)
        {
            string text = ReadText(ini, out Encoding enc);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            bool endsWithNl = text.EndsWith("\n");
            var lines = Lines(text);
            if (endsWithNl) lines.RemoveAt(lines.Count - 1);
            Find(lines, out int start, out int end);
            if (start < 0)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                lines.Add(Section);
                start = lines.Count - 1;
                end = lines.Count;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = start + 1; i < end; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = lines[i].Substring(0, eq).Trim();
                if (!values.TryGetValue(k, out string v) || !Valid(k, v)) continue;
                lines[i] = lines[i].Substring(0, eq + 1) + v;
                seen.Add(k);
            }
            int at = end;
            while (at > start + 1 && lines[at - 1].Trim().Length == 0) at--; // before the blank line that ends the section
            lines.InsertRange(at, values.Where(kv => !seen.Contains(kv.Key) && Valid(kv.Key, kv.Value)).Select(kv => kv.Key + "=" + kv.Value));
            string result = string.Join(nl, lines) + (endsWithNl ? nl : "");
            if (result != text) File.WriteAllText(ini, result, enc);
        }

        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

        /// <summary>Borderless fullscreen (UE4 EWindowMode 1) at the main monitor's resolution.</summary>
        static Dictionary<string, string> FlatDefault()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["FullscreenMode"] = "1", ["PreferredFullscreenMode"] = "1" };
            var desk = Desktop();
            int w = desk[0], h = desk[1];
            if (w > 0 && h > 0)
            {
                d["ResolutionSizeX"] = d["LastUserConfirmedResolutionSizeX"] = w.ToString();
                d["ResolutionSizeY"] = d["LastUserConfirmedResolutionSizeY"] = h.ToString();
            }
            return d;
        }
    }

    /// <summary>
    /// Flatscreen's own default keys where they differ from the game's (user, 2026-12-04): the Command Wheel (FastOrder) on
    /// Left Alt instead of Space, which is Tread and the intro skip in flatscreen (scripts\libs\zzkeys.lua). Written when a
    /// flatscreen game is set up, ONCE per default: a key the player picks in the game's controls menu afterwards stays. Not
    /// when the new key is already bound to another action. Keyboard keys play no part in VR, so the change is not undone for VR.
    /// Two copies: the game's Input.ini (Saved\Config\WindowsNoEditor), and the game's own options save
    /// (Saved\SaveGames\PersistentUserSave.sav), whose ActionMappings the game applies at startup over Input.ini (user, 12-04:
    /// "the game shows Spacebar bound to Quick Order, and pressing spacebar does indeed bring up the Quick Order wheel" after
    /// the Input.ini move alone). Each is done once on its own (Input.ini: "FastOrder" in flat-keys.txt; the save:
    /// "save:FastOrder"), and only once the game has written its bindings there; until then, at the next flatscreen launch.
    /// </summary>
    static class FlatKeys
    {
        const string Section = "[/Script/Engine.InputSettings]";
        const string SaveMark = "save:";
        /// <summary>Action, the game's default key, flatscreen's default key, and the action's name in the log.</summary>
        public static readonly string[][] Defaults = { new[] { "FastOrder", "SpaceBar", "LeftAlt", "Command Wheel" } };

        public static string DonePath(GamePaths p) => Path.Combine(p.Data, "flat-keys.txt");

        static readonly Regex Mapping = new Regex(@"^\s*ActionMappings=\(ActionName=""([^""]+)"",Key=([^,)]+)");
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public static void Apply(GamePaths p, Log log)
        {
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(DonePath(p))) done.UnionWith(File.ReadAllLines(DonePath(p)).Select(l => l.Trim()).Where(l => l.Length > 0));
            int before = done.Count;
            ApplyIni(p, log, done);
            ApplySave(p, log, done);
            if (done.Count == before) return;
            Directory.CreateDirectory(p.Data);
            File.WriteAllLines(DonePath(p), done.OrderBy(a => a, StringComparer.OrdinalIgnoreCase));
        }

        static void ApplyIni(GamePaths p, Log log, HashSet<string> done)
        {
            var todo = Defaults.Where(d => !done.Contains(d[0])).ToList();
            string ini = p.InputIni;
            if (todo.Count == 0 || !File.Exists(ini)) return;

            string text = DisplaySettings.ReadText(ini, out Encoding enc);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            bool endsWithNl = text.EndsWith("\n");
            var lines = DisplaySettings.Lines(text);
            if (endsWithNl) lines.RemoveAt(lines.Count - 1);
            int start = lines.FindIndex(l => l.Trim().Equals(Section, StringComparison.OrdinalIgnoreCase));
            if (start < 0) return;
            int end = start + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith("[")) end++;
            var maps = Enumerable.Range(start + 1, end - start - 1)
                .Select(i => new { i, m = Mapping.Match(lines[i]) }).Where(x => x.m.Success)
                .Select(x => new { x.i, Action = x.m.Groups[1].Value, Key = x.m.Groups[2].Value.Trim() }).ToList();

            foreach (var d in todo)
            {
                string action = d[0], from = d[1], to = d[2], name = d[3];
                var own = maps.Where(m => Same(m.Action, action)).ToList();
                if (own.Count == 0) continue; // the game has not written its bindings yet: at the next launch
                var other = maps.FirstOrDefault(m => !Same(m.Action, action) && Same(m.Key, to));
                var line = own.FirstOrDefault(m => Same(m.Key, from));
                if (other != null)
                    log("Flatscreen default keys: " + name + " left as it is; " + to + " is already bound to " + other.Action + ".");
                else if (line != null && !own.Any(m => Same(m.Key, to)))
                {
                    lines[line.i] = Regex.Replace(lines[line.i], @"Key=" + Regex.Escape(line.Key) + @"(?=[,)])", "Key=" + to);
                    log("Flatscreen default keys: " + name + " (" + action + ") moved from " + from + " to " + to + " in " + ini + ".");
                }
                done.Add(action); // set, kept or chosen by the player: never again
            }

            string result = string.Join(nl, lines) + (endsWithNl ? nl : "");
            if (result != text) File.WriteAllText(ini, result, enc);
        }

        static void ApplySave(GamePaths p, Log log, HashSet<string> done)
        {
            var todo = Defaults.Where(d => !done.Contains(SaveMark + d[0])).ToList();
            string path = p.UserSave;
            if (todo.Count == 0 || !File.Exists(path)) return;
            byte[] data = File.ReadAllBytes(path), result = data;
            try
            {
                foreach (var d in todo)
                {
                    string action = d[0], from = d[1], to = d[2], name = d[3];
                    var maps = UeSave.ActionMappings(result);
                    if (maps == null) return; // no bindings in it yet: at the next launch
                    var own = maps.Where(m => Same(m.Action, action)).ToList();
                    if (own.Count == 0) continue;
                    var other = maps.FirstOrDefault(m => !Same(m.Action, action) && Same(m.Key, to));
                    var line = own.FirstOrDefault(m => Same(m.Key, from));
                    if (other != null)
                        log("Flatscreen default keys: " + name + " left as it is in the game's save; " + to + " is already bound to " + other.Action + ".");
                    else if (line != null && !own.Any(m => Same(m.Key, to)))
                    {
                        result = UeSave.SetKey(result, line, to);
                        var check = UeSave.ActionMappings(result);
                        if (check == null || check.Count != maps.Count || !check.Any(m => Same(m.Action, action) && Same(m.Key, to)) ||
                            check.Any(m => Same(m.Action, action) && Same(m.Key, from)))
                            throw new InvalidDataException("the changed save did not read back as expected");
                        log("Flatscreen default keys: " + name + " (" + action + ") moved from " + from + " to " + to + " in " + path + ".");
                    }
                    done.Add(SaveMark + action);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException)
            {
                log("Flatscreen default keys: " + path + " not changed (" + ex.Message + "); tried again at the next flatscreen launch.");
                foreach (var d in todo) done.Remove(SaveMark + d[0]);
                return;
            }
            if (ReferenceEquals(result, data)) return;
            string bak = path + ".pre-flatkeys.bak";
            if (!File.Exists(bak)) File.Copy(path, bak);
            string tmp = path + ".flatkeys.tmp";
            File.WriteAllBytes(tmp, result);
            File.Copy(tmp, path, true);
            File.Delete(tmp);
        }
    }

    /// <summary>
    /// Just enough of Unreal 4.14's SaveGame format (GVAS) to read and change a key binding in the game's options save
    /// (PersistentUserSave.sav, class SHPersistentPlayer). After the header, a list of property tags (name, type, size, array
    /// index, the type's own header, a property-guid flag) each followed by its value, ended by "None". ActionMappings is an
    /// array of InputActionKeyMapping structs: { ActionName (NameProperty), Key (struct Key { KeyName (NameProperty) }),
    /// bShift, bCtrl, bAlt, bCmd }; the game keeps it in UserSettings (struct SHSaveUserSettings), so it is looked for at the
    /// top level and inside the game's own structs (struct names "SH...", saved as tagged properties too). A key's name is an
    /// FString of its own length, so changing it changes the size of every tag around it: KeyName, Key, the array's struct
    /// header, the array, and each enclosing struct. Anything unexpected throws InvalidDataException.
    /// </summary>
    static class UeSave
    {
        public sealed class Binding
        {
            public string Action, Key;
            internal int ArraySizeAt, InnerSizeAt, KeySizeAt, KeyNameSizeAt, KeyValueAt, KeyValueLen;
            internal int[] OuterSizeAt;
        }

        sealed class Tag { public string Name, Type, Inner, Struct; public int SizeAt, Size, ValueAt; }

        sealed class Reader
        {
            readonly byte[] d;
            public int Pos;
            public Reader(byte[] data, int pos) { d = data; Pos = pos; }
            void Need(int n) { if (n < 0 || Pos > d.Length - n) throw new InvalidDataException("the save ends early (at byte " + Pos + ")"); }
            public void Skip(int n) { Need(n); Pos += n; }
            public int Int() { Need(4); int v = BitConverter.ToInt32(d, Pos); Pos += 4; return v; }
            public byte Byte() { Need(1); return d[Pos++]; }
            public string Str()
            {
                int len = Int();
                if (len == 0) return "";
                if (len > 0) { Need(len); string s = Encoding.ASCII.GetString(d, Pos, len - 1); Pos += len; return s; }
                int n = checked(-len * 2);
                Need(n);
                string u = Encoding.Unicode.GetString(d, Pos, n - 2);
                Pos += n;
                return u;
            }
            /// <summary>The next property tag, its value left unread (Pos at it); null at "None".</summary>
            public Tag Tag()
            {
                var t = new Tag { Name = Str() };
                if (t.Name == "None") return null;
                t.Type = Str();
                t.SizeAt = Pos;
                t.Size = Int();
                Int(); // array index
                switch (t.Type)
                {
                    case "StructProperty": t.Struct = Str(); Skip(16); break;
                    case "BoolProperty": Skip(1); break;
                    case "ByteProperty": Str(); break;
                    case "ArrayProperty": case "SetProperty": t.Inner = Str(); break;
                    case "MapProperty": Str(); Str(); break;
                }
                if (Byte() != 0) Skip(16); // property guid
                t.ValueAt = Pos;
                Need(t.Size);
                return t;
            }
        }

        static int PropertiesAt(byte[] d)
        {
            if (d.Length < 4 || d[0] != 'G' || d[1] != 'V' || d[2] != 'A' || d[3] != 'S') throw new InvalidDataException("not an Unreal save (no GVAS)");
            var r = new Reader(d, 4);
            r.Int(); r.Int();          // save game version, package version
            r.Skip(2 + 2 + 2 + 4);     // engine version: major, minor, patch, changelist
            r.Str();                   // engine branch
            int format = r.Int();
            if (format != 3) throw new InvalidDataException("custom version format " + format + ", not 3 (Unreal 4.14)");
            r.Skip(checked(r.Int() * 20)); // custom versions: guid + version each
            r.Str();                   // the save game class
            return r.Pos;
        }

        /// <summary>The save's ActionMappings, in order; null if it has none.</summary>
        public static List<Binding> ActionMappings(byte[] d) => Find(d, PropertiesAt(d), d.Length, new List<int>());

        static List<Binding> Find(byte[] d, int pos, int end, List<int> outer)
        {
            var r = new Reader(d, pos);
            Tag t;
            while (r.Pos < end && (t = r.Tag()) != null)
            {
                int next = t.ValueAt + t.Size;
                if (next > end) throw new InvalidDataException(t.Name + " runs past its struct");
                if (t.Name == "ActionMappings" && t.Type == "ArrayProperty" && t.Inner == "StructProperty") return Bindings(d, t, outer.ToArray());
                if (t.Type == "StructProperty" && t.Struct != null && t.Struct.StartsWith("SH", StringComparison.Ordinal))
                {
                    outer.Add(t.SizeAt);
                    var found = Find(d, t.ValueAt, next, outer);
                    if (found != null) return found;
                    outer.RemoveAt(outer.Count - 1);
                }
                r.Pos = next;
            }
            return null;
        }

        static List<Binding> Bindings(byte[] d, Tag array, int[] outer)
        {
            var r = new Reader(d, array.ValueAt);
            int count = r.Int();
            var inner = r.Tag();
            if (inner == null || inner.Type != "StructProperty" || inner.ValueAt + inner.Size != array.ValueAt + array.Size)
                throw new InvalidDataException("ActionMappings' struct header does not match the array");
            var list = new List<Binding>();
            for (int i = 0; i < count; i++)
            {
                var b = new Binding { ArraySizeAt = array.SizeAt, InnerSizeAt = inner.SizeAt, OuterSizeAt = outer, KeyValueAt = -1 };
                Tag e;
                while ((e = r.Tag()) != null)
                {
                    int next = e.ValueAt + e.Size;
                    if (e.Name == "ActionName" && e.Type == "NameProperty") { r.Pos = e.ValueAt; b.Action = r.Str(); }
                    else if (e.Name == "Key" && e.Type == "StructProperty")
                    {
                        b.KeySizeAt = e.SizeAt;
                        r.Pos = e.ValueAt;
                        Tag k;
                        while ((k = r.Tag()) != null)
                        {
                            if (k.Name == "KeyName" && k.Type == "NameProperty")
                            {
                                b.KeyNameSizeAt = k.SizeAt;
                                b.KeyValueAt = k.ValueAt;
                                r.Pos = k.ValueAt;
                                b.Key = r.Str();
                                b.KeyValueLen = r.Pos - k.ValueAt;
                                if (b.KeyValueLen != k.Size) throw new InvalidDataException("a KeyName's size does not match its name");
                            }
                            r.Pos = k.ValueAt + k.Size;
                        }
                        if (r.Pos != next) throw new InvalidDataException("a Key's size does not match its contents");
                    }
                    r.Pos = next;
                }
                if (b.Action == null || b.KeyValueAt < 0) throw new InvalidDataException("binding " + i + " has no action or key name");
                list.Add(b);
            }
            if (r.Pos != array.ValueAt + array.Size) throw new InvalidDataException("ActionMappings' size does not match its bindings");
            return list;
        }

        /// <summary>The save with b's key renamed to key (ASCII), every size around it moved by the difference.</summary>
        public static byte[] SetKey(byte[] d, Binding b, string key)
        {
            if (key.Length == 0 || key.Any(c => c < 0x21 || c > 0x7e)) throw new InvalidDataException("not a key name: " + key);
            var value = new byte[4 + key.Length + 1];
            BitConverter.GetBytes(key.Length + 1).CopyTo(value, 0);
            Encoding.ASCII.GetBytes(key).CopyTo(value, 4);
            int delta = value.Length - b.KeyValueLen;
            var o = new byte[d.Length + delta];
            Buffer.BlockCopy(d, 0, o, 0, b.KeyValueAt);
            Buffer.BlockCopy(value, 0, o, b.KeyValueAt, value.Length);
            Buffer.BlockCopy(d, b.KeyValueAt + b.KeyValueLen, o, b.KeyValueAt + value.Length, d.Length - b.KeyValueAt - b.KeyValueLen);
            foreach (int at in b.OuterSizeAt.Concat(new[] { b.ArraySizeAt, b.InnerSizeAt, b.KeySizeAt, b.KeyNameSizeAt })) // all before the value: not moved
                BitConverter.GetBytes(checked(BitConverter.ToInt32(o, at) + delta)).CopyTo(o, at);
            return o;
        }
    }

    /// <summary>
    /// The VR profile's user_script.txt lines that flatscreen leaves out (user, 2026-12-04: "I want flatscreen to retain all of
    /// its default visual effects- nearly everything that was turned off was done so because it didn't work in VR"). UEVR runs
    /// user_script.txt in a flatscreen game too, at console priority, so every cvar set there for VR's sake (an effect off for
    /// stereo or comfort, a quality cut for VR's frame rate, an override of Last Light of Dawn's config for VR) would hold in
    /// flatscreen. For a flatscreen game those lines are commented out with Mark, and Restore takes the mark off again (Leave).
    /// A cvar with no line keeps the game's own value: its config, scalability tier and settings menu. Lines the player has
    /// commented out themselves carry no mark and are never touched.
    /// </summary>
    static class FlatCvars
    {
        public const string Mark = ";flatscreen-off; ";
        public static readonly string[] VrOnly =
        {
            // effects off for VR
            "r.DepthOfFieldQuality", "r.MotionBlurQuality", "r.SceneColorFringeQuality", "r.Tonemapper.GrainQuantization", "ShowFlag.Grain",
            "r.Tonemapper.Sharpen",
            // Last Light of Dawn's values overridden for VR (exposure, fog, reflections, translucency sort, draw distance)
            "r.EyeAdaptationQuality", "r.Fog", "r.SSR.Cone", "r.SSR.MaxRoughness", "r.TranslucentSortPolicy", "r.ViewDistanceScale",
            // VR flicker and VR frame-rate cuts
            "r.HZBOcclusion", "r.SceneColorFormat", "r.Shadow.RadiusThreshold", "r.ParticleLightQuality", "r.MaterialQualityLevel",
        };
        static readonly HashSet<string> Names = new HashSet<string>(VrOnly, StringComparer.OrdinalIgnoreCase);
        static readonly Regex Cvar = new Regex(@"^\s*([A-Za-z][\w.]*)(\s|$)");

        static bool Edit(GamePaths p, Func<string, string> change, out int n)
        {
            n = 0;
            string path = p.UserScript;
            if (!File.Exists(path)) return false;
            string text = DisplaySettings.ReadText(path, out Encoding enc);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = DisplaySettings.Lines(text);
            for (int i = 0; i < lines.Count; i++)
            {
                string c = change(lines[i]);
                if (c != null && c != lines[i]) { lines[i] = c; n++; }
            }
            if (n == 0) return false;
            File.WriteAllText(path, string.Join(nl, lines), enc);
            return true;
        }

        /// <summary>Before a flatscreen game: each VR-only cvar line commented out with Mark.</summary>
        public static int Apply(GamePaths p, Log log)
        {
            Edit(p, l =>
            {
                var m = Cvar.Match(l);
                return m.Success && Names.Contains(m.Groups[1].Value) ? Mark + l : null;
            }, out int n);
            if (n > 0) log("Flatscreen: " + n + " VR-only line(s) of " + p.UserScript + " commented out; the game's own settings apply to those cvars.");
            return n;
        }

        /// <summary>After a flatscreen game: every marked line as it was.</summary>
        public static int Restore(GamePaths p)
        {
            Edit(p, l => l.StartsWith(Mark, StringComparison.Ordinal) ? l.Substring(Mark.Length) : null, out int n);
            return n;
        }
    }

    static class Launcher
    {
        public static void LaunchVr(GamePaths p, Settings s, Log log)
        {
            if (!File.Exists(p.Injector)) throw new Exception("UEVR is not installed. Click Install under Space Hulk Deathwing VR first.");
            // Report only: scripts changed after an update are the player's to keep.
            var scripts = ScriptCheck.Check(p, s);
            if (!scripts.Clean)
                log("Scripts that differ from the VR release (" + scripts + ") are left as they are; Update under Space Hulk Deathwing VR puts the release's back.");
            // OpenXR by default: set once, so a later switch to OpenVR in the injector window sticks.
            if (!s.InjectorOpenXrSet)
            {
                InjectorSettings.UseOpenXr(p, log);
                s.InjectorOpenXrSet = true;
                s.Save();
            }
            if (!Util.GameRunning())
            {
                FlatMode.Leave(p, log); // after a flatscreen game whose watcher did not run
                FlatMode.WriteMode(p, FlatMode.Vr);
                SkipIntro.Reapply(p, log);
                foreach (var t in PakToggle.Shown) t.WriteState(p);
                StartGame(p, log);
            }
            else if (FlatMode.Active(p)) throw new Exception("A flatscreen game is running. Close it first.");
            else log("The game is already running.");

            var game = WaitForWindow(log);

            if (Process.GetProcessesByName(Config.InjectorProcess).Length > 0)
            {
                log("A UEVR injector is already running; inject from that one.");
                return;
            }
            log("Starting UEVR (" + p.Injector + ") ...");
            var injector = Process.Start(new ProcessStartInfo(p.Injector, "--attach=" + Config.GameProcess + ".exe")
            {
                UseShellExecute = false,
                WorkingDirectory = p.Uevr,
            });

            // A windowless copy of the launcher waits for the game to exit and closes this injector, even if the launcher is closed first.
            StartWatcher(CloseInjectorArg + " " + game.Id + " " + injector.Id);
        }

        /// <summary>
        /// Flatscreen: the game on the monitor with the mod's non-VR changes (FlatMode). The VR-only paks are renamed and
        /// data\zz_mode.txt says "flat" before the game starts; once its window has been presenting for a while, UEVR's backend
        /// is loaded from UEVR-flat (no VR runtime there, so UEVR starts no VR) and the VR-only scripts stand down. A watcher
        /// puts the VR state back when the game exits.
        /// </summary>
        public static void LaunchFlat(GamePaths p, Settings s, Log log)
        {
            if (!File.Exists(p.Injector)) throw new Exception("UEVR is not installed. Click Install under Space Hulk Deathwing VR first.");
            if (!FlatMode.Supported(p))
                throw new Exception("The installed VR release has no flatscreen support (" + FlatMode.ModeLib(p) + " is missing). Update under Space Hulk Deathwing VR first.");
            if (Util.GameRunning()) throw new Exception("The game is already running. Close it first: a flatscreen game has to start without the VR-only paks.");
            if (!Environment.Is64BitProcess) throw new Exception("The launcher is running as a 32-bit process; a flatscreen launch needs 64-bit Windows.");
            var scripts = ScriptCheck.Check(p, s);
            if (!scripts.Clean)
                log("Scripts that differ from the VR release (" + scripts + ") are left as they are; Update under Space Hulk Deathwing VR puts the release's back.");
            string backend = FlatMode.PrepareUevr(p, log);
            SkipIntro.Reapply(p, log);
            foreach (var t in PakToggle.Shown) t.WriteState(p);

            FlatMode.Enter(p, log);
            Process game;
            try
            {
                StartGame(p, log);
                game = WaitForWindow(log);
            }
            catch
            {
                // No window: put VR back now, or (a game that started anyway) when it exits.
                var started = Process.GetProcessesByName(Config.GameProcess).FirstOrDefault();
                if (started == null) FlatMode.Leave(p, log);
                else StartWatcher(FlatRestoreArg + " " + started.Id + " \"" + p.Game + "\"");
                throw;
            }
            // Started before the injection, so the VR state comes back when this game ends even if the injection fails.
            StartWatcher(FlatRestoreArg + " " + game.Id + " \"" + p.Game + "\"");
            FlatMode.Inject(game, backend, log);
        }

        static void StartGame(GamePaths p, Log log)
        {
            var steamapps = Directory.GetParent(p.Game)?.Parent;
            if (steamapps != null && File.Exists(Path.Combine(steamapps.FullName, "appmanifest_" + Config.SteamAppId + ".acf")))
            {
                log("Starting the game through Steam ...");
                Process.Start(new ProcessStartInfo("steam://rungameid/" + Config.SteamAppId) { UseShellExecute = true });
            }
            else
            {
                string exe = File.Exists(p.LauncherExe) ? p.LauncherExe : p.ShippingExe;
                log("Starting " + exe + " ...");
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
            }
        }

        static Process WaitForWindow(Log log)
        {
            log("Waiting for the game window ...");
            var deadline = DateTime.UtcNow.AddMinutes(3);
            while (true)
            {
                var game = Process.GetProcessesByName(Config.GameProcess).FirstOrDefault();
                if (game != null && game.MainWindowHandle != IntPtr.Zero) return game;
                if (DateTime.UtcNow > deadline) throw new Exception("The game did not open a window within 3 minutes.");
                Thread.Sleep(1000);
            }
        }

        /// <summary>A windowless copy of the launcher's own exe with these arguments (Program.Main); it outlives the launcher.</summary>
        static void StartWatcher(string args)
        {
            string self = Process.GetCurrentProcess().MainModule.FileName;
            Process.Start(new ProcessStartInfo(self, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(self),
            });
        }

        public const string CloseInjectorArg = "--close-injector-after";
        public const string FlatRestoreArg = "--flat-restore-after";

        /// <summary>Waits for the flatscreen game to end (as CloseInjectorAfterGame does), then puts the VR state back. What it did
        /// goes to flatscreen.log in the launcher's data folder: this process has no window.</summary>
        public static void FlatRestoreAfterGame(int gamePid, string gameDir)
        {
            var p = GamePaths.ForUser(gameDir);
            try { WaitForGame(Process.GetProcessById(gamePid)); }
            catch (ArgumentException) { } // the game has already exited
            Log log = line =>
            {
                try { Directory.CreateDirectory(p.Data); File.AppendAllText(Path.Combine(p.Data, "flatscreen.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + "\r\n"); }
                catch { }
            };
            // The pak files stay open until the process is fully gone; a virus scanner may hold one a moment longer.
            for (int i = 0; i < 10; i++)
            {
                try { if (FlatMode.Leave(p, log)) return; }
                catch (IOException ex) { log("retrying: " + ex.Message); }
                catch (UnauthorizedAccessException ex) { log("retrying: " + ex.Message); }
                Thread.Sleep(2000);
            }
            log("Could not put the VR state back; the launcher does it when it starts, and before every launch.");
        }

        /// <summary>Waits for the game process to end (ending it if it hangs after its exit crash), then closes the UEVR
        /// injector window (and ends it if it does not close).</summary>
        public static void CloseInjectorAfterGame(int gamePid, int injectorPid)
        {
            Process injector = null;
            try { injector = Process.GetProcessById(injectorPid); }
            catch (ArgumentException) { } // already gone
            if (injector != null && !injector.ProcessName.Equals(Config.InjectorProcess, StringComparison.OrdinalIgnoreCase)) injector = null;
            try { WaitForGame(Process.GetProcessById(gamePid)); }
            catch (ArgumentException) { } // the game has already exited
            if (injector == null || injector.HasExited) return;
            injector.CloseMainWindow();
            if (!injector.WaitForExit(5000)) injector.Kill();
        }

        /// <summary>
        /// Under UEVR the game crashes on every exit. After its error box it can hang instead of ending, until Steam is
        /// shut down. Once the game has written a crash report for this process and no dialog of it is open any more,
        /// it has nothing left to do, so it is ended. Not while exitfix.dll is still writing its dump of a fatal error
        /// that came after the report (a render-thread crash is reported first, then raised again on the game thread).
        /// </summary>
        static void WaitForGame(Process game)
        {
            var logs = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"SpaceHulkEnhanced\Saved\Logs"));
            DateTime started = game.StartTime.ToUniversalTime();
            DateTime crashSeen = DateTime.MinValue, quietSince = DateTime.MinValue;
            int polls = 0;
            while (!game.WaitForExit(500))
            {
                if (crashSeen == DateTime.MinValue)
                {
                    if (++polls % 4 == 0 && CrashReportFor(logs, game.Id, started)) crashSeen = DateTime.UtcNow;
                    continue;
                }
                if (HasDialog(game.Id)) { quietSince = DateTime.MinValue; continue; }
                // A full-memory dump is ~20 GB; give up on one that never finishes.
                if (DateTime.UtcNow - crashSeen < TimeSpan.FromMinutes(10) && ExitFixDumping(logs, game.Id, started)) { quietSince = DateTime.MinValue; continue; }
                if (quietSince == DateTime.MinValue) quietSince = DateTime.UtcNow;
                // A few seconds for the crash dump to finish and for a normal exit to happen first.
                if (DateTime.UtcNow - crashSeen < TimeSpan.FromSeconds(5) || DateTime.UtcNow - quietSince < TimeSpan.FromSeconds(3)) continue;
                try { game.Kill(); } catch (Exception) { }
                game.WaitForExit(10000);
                return;
            }
        }

        /// <summary>True when a UE4 crash report (UE4CC-*\CrashContext.runtime-xml) newer than the game's start names this process.</summary>
        static bool CrashReportFor(DirectoryInfo logs, int pid, DateTime startedUtc)
        {
            try
            {
                foreach (var dir in logs.EnumerateDirectories("UE4CC-*"))
                {
                    if (dir.LastWriteTimeUtc < startedUtc) continue;
                    string ctx = Path.Combine(dir.FullName, "CrashContext.runtime-xml");
                    if (File.Exists(ctx) && File.ReadAllText(ctx).Contains("<ProcessId>" + pid + "</ProcessId>")) return true;
                }
            }
            catch (Exception) { } // the folder is missing or a report is still being written: look again next time
            return false;
        }

        /// <summary>True while exitfix.dll is writing a dump for this process: its ExitFix-fatal-*-&lt;pid&gt;.txt has the
        /// "writing a ... dump" line but not yet the line it adds when the dump is done or has failed.</summary>
        static bool ExitFixDumping(DirectoryInfo logs, int pid, DateTime startedUtc)
        {
            try
            {
                foreach (var file in logs.EnumerateFiles("ExitFix-fatal-*-" + pid + ".txt"))
                {
                    if (file.LastWriteTimeUtc < startedUtc) continue;
                    string text;
                    // exitfix keeps the file open for writing until the dump is done
                    using (var s = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(s)) text = r.ReadToEnd();
                    if (text.Contains("\nwriting a ") && !text.Contains("\ndump written") && !text.Contains("\ndump failed")
                        && !text.Contains("\nno dump")) return true;
                }
            }
            catch (Exception) { } // the folder is missing: nothing to wait for
            return false;
        }

        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);

        /// <summary>True while the process shows a dialog window (#32770), such as its crash message box.</summary>
        static bool HasDialog(int pid)
        {
            bool found = false;
            var name = new StringBuilder(64);
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint owner);
                if (owner != pid || !IsWindowVisible(h)) return true;
                name.Length = 0;
                GetClassName(h, name, name.Capacity);
                found = name.ToString() == "#32770";
                return !found;
            }, IntPtr.Zero);
            return found;
        }
    }
}
