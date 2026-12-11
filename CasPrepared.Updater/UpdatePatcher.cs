using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using Mono.Cecil;

namespace CasPrepared.Updater
{
    /// <summary>
    /// Runs before any plugin is loaded, so the plugin DLL is not locked yet. Copies an update that
    /// CasPrepared downloaded in game (BepInEx/cache/CasPreparedUpdate/&lt;package&gt;) over the plugin folder,
    /// then deletes the staged files. Does nothing when no update is staged. Patches no assembly.
    /// </summary>
    public static class UpdatePatcher
    {
        // BepInEx only loads a patcher class that has these two members.
        public static IEnumerable<string> TargetDLLs { get; } = new string[0];

        public static void Patch(AssemblyDefinition assembly)
        {
        }

        private static readonly ManualLogSource Log = Logger.CreateLogSource("CasPrepared.Updater");

        public static void Initialize()
        {
            // the previous patcher, moved aside by the mod because it was locked while the game ran
            try
            {
                var old = Path.Combine(Path.Combine(Paths.PatcherPluginPath, "CasPrepared"), "CasPrepared.Updater.dll.old");
                if (File.Exists(old)) File.Delete(old);
            }
            catch (Exception e)
            {
                Log.LogWarning("Could not delete the old updater patcher: " + e.Message);
            }

            var root = Path.Combine(Paths.CachePath, "CasPreparedUpdate");
            if (!Directory.Exists(root)) return;
            foreach (var staged in Directory.GetDirectories(root))
            {
                try
                {
                    Install(staged);
                }
                catch (Exception e)
                {
                    Log.LogError($"Update in {staged} could not be installed: {e.Message}");
                }
                finally
                {
                    TryDelete(staged);
                }
            }
            TryDelete(root);
        }

        private static void Install(string staged)
        {
            var info = ReadInfo(Path.Combine(staged, "update.txt"));
            info.TryGetValue("target", out var target);
            info.TryGetValue("version", out var version);
            var files = Path.Combine(staged, "files");
            if (string.IsNullOrEmpty(target) || !Directory.Exists(files))
                throw new InvalidDataException("incomplete staged update");

            // only ever write into BepInEx/plugins or a folder under it
            // (the plugins folder itself when the DLL was dropped there without a subfolder)
            var full = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var plugins = Path.GetFullPath(Paths.PluginPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!full.Equals(plugins, StringComparison.OrdinalIgnoreCase) &&
                !full.StartsWith(plugins + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("target is outside BepInEx/plugins: " + full);

            Directory.CreateDirectory(full);
            int count = Copy(files, full);
            Log.LogMessage($"Installed CasPrepared {version}: {count} file(s) in {full}.");
        }

        private static int Copy(string from, string to)
        {
            int count = 0;
            foreach (var dir in Directory.GetDirectories(from))
            {
                var sub = Path.Combine(to, Path.GetFileName(dir));
                Directory.CreateDirectory(sub);
                count += Copy(dir, sub);
            }
            foreach (var file in Directory.GetFiles(from))
            {
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
                count++;
            }
            return count;
        }

        private static Dictionary<string, string> ReadInfo(string path)
        {
            var info = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return info;
            foreach (var line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) info[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return info;
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (Exception e)
            {
                Log.LogWarning($"Could not delete {dir}: {e.Message}");
            }
        }
    }
}
