using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using BepInEx;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace CasPrepared
{
    /// <summary>
    /// In-game update check and install, the way Casualties: Together does it:
    ///   1. ask GitHub for the newest release of this build (tags v* = multiplayer, S-* = standalone);
    ///   2. download its zip, check the SHA-256 GitHub reports, unpack it to BepInEx/cache/CasPreparedUpdate;
    ///   3. write the embedded preloader patcher (CasPrepared.Updater.dll) to BepInEx/patchers/CasPrepared;
    ///   4. on the next start the patcher copies the files over the plugin folder before plugins load.
    /// Installs managed by a mod manager (r2modman, Thunderstore Mod Manager, Gale) are only told
    /// to update there: the manager would put its own copy back.
    /// Only anonymous public GitHub API calls; nothing about the player is sent.
    /// </summary>
    internal static class Updater
    {
        public enum State { Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

        private const string Repo = "Turianel/Casualties-Prepared";
        private const string ReleasesUrl = "https://api.github.com/repos/" + Repo + "/releases?per_page=30";
        private const string ReleasesPage = "https://github.com/" + Repo + "/releases";
        private const string UserAgent = "CasPrepared-Updater";
        private const string PatcherResource = "CasPrepared.Updater.dll";
#if STANDALONE
        private const string TagPrefix = "S-";
        private const string Package = "CasPreparedStandalone";
#else
        private const string TagPrefix = "v";
        private const string Package = "CasPrepared";
#endif

        public static State Current { get; private set; } = State.Idle;
        public static string LatestVersion { get; private set; }
        public static string Message { get; private set; }
        public static float Progress => _request != null && Current == State.Downloading ? _request.downloadProgress : 0f;

        private static UnityWebRequest _request;
        private static string _assetUrl;
        private static string _assetDigest;
        private static bool _installAfterCheck;
        private static bool _autoChecked;
        private static float _autoCheckAt = -1f;
        /// <summary>The player closed the main menu notice ("Later").</summary>
        public static bool Dismissed { get; set; }

        private static Version InstalledVersion => Version.Parse(Plugin.ModVersion);

        private static string PluginFolder => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

        private static string StagingFolder => Path.Combine(Path.Combine(Paths.CachePath, "CasPreparedUpdate"), Package);

        /// <summary>The plugin folder belongs to a mod manager profile.</summary>
        public static bool ManagedByModManager
        {
            get
            {
                var path = (PluginFolder ?? string.Empty).Replace('\\', '/');
                return path.IndexOf("r2modman", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       path.IndexOf("Thunderstore Mod Manager", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       path.IndexOf("/gale/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       path.IndexOf("-CasualtiesPrepared", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        // ---- public actions ----

        public static void Check(bool thenInstall = false)
        {
            if (Current == State.Checking || Current == State.Downloading) return;
            _installAfterCheck = thenInstall;
            Dismissed = false;
            Begin(UnityWebRequest.Get(ReleasesUrl), State.Checking, Text.UpdateChecking);
        }

        public static void Install()
        {
            if (Current == State.Checking || Current == State.Downloading || Current == State.Ready) return;
            if (ManagedByModManager)
            {
                Set(State.Failed, Text.UpdateModManager);
                return;
            }
            if (Current != State.Available || string.IsNullOrEmpty(_assetUrl))
            {
                Check(thenInstall: true);
                return;
            }
            Begin(UnityWebRequest.Get(_assetUrl), State.Downloading, Text.F(Text.UpdateDownloading, LatestVersion));
        }

        /// <summary>Every frame: automatic check a few seconds after start, request polling.</summary>
        public static void Tick()
        {
            if (!_autoChecked)
            {
                if (_autoCheckAt < 0f) _autoCheckAt = Time.realtimeSinceStartup + 5f;
                if (Time.realtimeSinceStartup >= _autoCheckAt)
                {
                    _autoChecked = true;
                    if (ModConfig.CheckForUpdates.Value) Check();
                }
            }
            if (_request == null || !_request.isDone) return;

            var request = _request;
            _request = null;
            try
            {
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Set(State.Failed, Text.F(Text.UpdateNoGitHub, request.error));
                    return;
                }
                if (Current == State.Checking) OnReleases(request.downloadHandler.text);
                else if (Current == State.Downloading) OnDownloaded(request.downloadHandler.data);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Update failed: " + e);
                Set(State.Failed, Text.F(Text.UpdateFailed, e.Message));
            }
            finally
            {
                request.Dispose();
            }
        }

        // ---- steps ----

        private static void Begin(UnityWebRequest request, State state, string message)
        {
            request.SetRequestHeader("User-Agent", UserAgent);
            request.SetRequestHeader("Accept", "application/vnd.github+json");
            request.timeout = 30;
            _request = request;
            Set(state, message);
            request.SendWebRequest();
        }

        private static void OnReleases(string text)
        {
            Version best = null;
            JObject bestRelease = null;
            foreach (var release in JArray.Parse(text).OfType<JObject>())
            {
                if (release.Value<bool?>("draft") == true || release.Value<bool?>("prerelease") == true) continue;
                var tag = release.Value<string>("tag_name") ?? string.Empty;
                if (!tag.StartsWith(TagPrefix, StringComparison.Ordinal)) continue;
                if (!Version.TryParse(tag.Substring(TagPrefix.Length), out var version)) continue;
                if (best != null && version <= best) continue;
                best = version;
                bestRelease = release;
            }

            if (best == null || best <= InstalledVersion)
            {
                Set(State.UpToDate, Text.F(Text.UpdateUpToDate, Plugin.ModVersion));
                return;
            }

            LatestVersion = best.ToString();
            // "<Package>.zip" since 1.3.1 (a fixed name for direct links), "<Package>-<version>.zip" before
            var assets = (bestRelease["assets"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();
            JObject Find(string name) =>
                assets.FirstOrDefault(a => string.Equals(a.Value<string>("name"), name, StringComparison.OrdinalIgnoreCase));
            var asset = Find($"{Package}.zip") ?? Find($"{Package}-{LatestVersion}.zip");
            _assetUrl = asset?.Value<string>("browser_download_url");
            _assetDigest = asset?.Value<string>("digest");
            if (_assetUrl == null)
            {
                Set(State.Failed, Text.F(Text.UpdateMissing, LatestVersion, ReleasesPage));
                return;
            }

            Set(State.Available, ManagedByModManager
                ? Text.F(Text.UpdateOutModManager, LatestVersion)
                : Text.F(Text.UpdateOut, LatestVersion, Plugin.ModVersion));
            Plugin.Logger.LogInfo($"Update available: {LatestVersion} ({_assetUrl}).");
            if (_installAfterCheck && !ManagedByModManager) Install();
        }

        private static void OnDownloaded(byte[] zip)
        {
            if (zip == null || zip.Length == 0) throw new InvalidDataException("empty download");
            if (!string.IsNullOrEmpty(_assetDigest) && _assetDigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                string actual;
                using (var sha = SHA256.Create())
                    actual = string.Concat(sha.ComputeHash(zip).Select(b => b.ToString("x2")));
                if (!string.Equals(actual, _assetDigest.Substring(7), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("the download does not match its SHA-256, nothing was installed");
            }

            var staging = StagingFolder;
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            var files = Path.Combine(staging, "files");
            Directory.CreateDirectory(files);

            int count = 0;
            var prefix = Package + "/";
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || name.EndsWith("/")) continue;
                    var relative = name.Substring(prefix.Length);
                    if (relative.Length == 0 || relative.Contains("..")) continue;
                    var path = Path.Combine(files, relative.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var input = entry.Open())
                    using (var output = File.Create(path))
                        input.CopyTo(output);
                    count++;
                }
            }
            if (count == 0) throw new InvalidDataException($"no {Package} files in the download");

            File.WriteAllLines(Path.Combine(staging, "update.txt"), new[]
            {
                "version=" + LatestVersion,
                "target=" + PluginFolder
            });
            WritePatcher();

            Set(State.Ready, Text.F(Text.UpdateReady, LatestVersion));
            Plugin.Logger.LogInfo($"Update {LatestVersion} staged in {staging} ({count} file(s)); installed on the next start.");
        }

        /// <summary>Writes the embedded preloader patcher next to the other patchers (replaced when it changed).</summary>
        private static void WritePatcher()
        {
            byte[] data;
            using (var stream = typeof(Updater).Assembly.GetManifestResourceStream(PatcherResource))
            {
                if (stream == null) throw new InvalidDataException("the updater patcher is missing from the mod");
                using (var buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    data = buffer.ToArray();
                }
            }
            var folder = Path.Combine(Paths.PatcherPluginPath, "CasPrepared");
            var path = Path.Combine(folder, PatcherResource);
            bool exists = File.Exists(path);
            if (exists && File.ReadAllBytes(path).SequenceEqual(data)) return;
            Directory.CreateDirectory(folder);
            if (!exists)
            {
                File.WriteAllBytes(path, data);
                return;
            }
            // BepInEx loaded the old patcher at startup and Windows keeps a loaded DLL locked for writing
            // (IOException 1224). A loaded file can still be renamed: move it aside, write the new one in its
            // place; the patcher deletes the ".old" file on the next start.
            try
            {
                var old = path + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(path, old);
                File.WriteAllBytes(path, data);
            }
            catch (Exception e)
            {
                // the patcher already on disk installs staged updates too: keep it, the update is not lost
                Plugin.Logger.LogWarning("Could not refresh the updater patcher, the installed one is used: " + e.Message);
                if (!File.Exists(path) && File.Exists(path + ".old")) File.Move(path + ".old", path);
            }
        }

        private static void Set(State state, string message)
        {
            Current = state;
            Message = message;
            if (state != State.Checking && state != State.Downloading) ConsoleScript.instance?.LogToConsole("[CasPrepared] " + message);
        }

        // ---- main menu notice ----

        /// <summary>Small notice in the bottom right corner outside a run.</summary>
        public static void DrawNotice()
        {
            if (Dismissed || WorldGeneration.world != null) return;
            if (Current != State.Available && Current != State.Downloading && Current != State.Ready && Current != State.Failed) return;
            if (Current == State.Failed && LatestVersion == null) return; // a failed automatic check stays quiet

            PixelSkin.Ensure();
            var prevSkin = GUI.skin;
            GUI.skin = PixelSkin.Skin;
            try
            {
                float u = PixelSkin.Unit;
                float w = Mathf.Min(25.3f * u, Screen.width - 2f * u);
                float h = 5.6f * u;
                var rect = new Rect(Screen.width - w - u, Screen.height - h - u, w, h);
                GUI.Box(rect, GUIContent.none, PixelSkin.Window);
                GUILayout.BeginArea(new Rect(rect.x + u * 0.6f, rect.y + u * 0.4f, rect.width - u * 1.2f, rect.height - u * 0.8f));
                PixelSkin.FitLabel(Text.UpdateTitle, PixelSkin.Accent, GUILayout.ExpandWidth(true));
                GUILayout.Label(Current == State.Downloading ? Text.F(Text.UpdateProgress, LatestVersion, Mathf.RoundToInt(Progress * 100f)) : Message,
                    RuleEditor.Wrap(Current == State.Failed ? PixelSkin.Danger : PixelSkin.Small), GUILayout.ExpandHeight(true));
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (Current == State.Available && !ManagedByModManager &&
                    PixelSkin.FitButton(Text.UpdateButton, PixelSkin.SmallButton, GUILayout.Width(u * 6f), GUILayout.Height(u * 1.5f)))
                    Install();
                if (Current != State.Downloading &&
                    PixelSkin.FitButton(Current == State.Available ? Text.UpdateLater : Text.UpdateOk, PixelSkin.SmallButton, GUILayout.Width(u * 5f), GUILayout.Height(u * 1.5f)))
                    Dismissed = true;
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
            }
            finally
            {
                GUI.skin = prevSkin;
            }
        }
    }
}
