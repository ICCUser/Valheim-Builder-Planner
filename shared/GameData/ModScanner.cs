using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ValheimPlanner.GameData;

public sealed record ModBundle(string Path, long Size, DateTime TimeUtc);

/// <summary>One asset bundle found in a mods folder. <see cref="NameDirs"/> are the folders searched for the mod's translations.</summary>
public sealed record ModCandidate(string Id, string Name, List<string> Sources, ModBundle Bundle, List<string> NameDirs);

/// <summary>
/// Finds the Unity asset bundles of the mods installed on this computer. It only lists files and reads the first bytes
/// of each one: nothing is opened further, nothing is executed, and no particular mod is known to this code.
/// </summary>
public static class ModScanner
{
    const long MinSize = 1024;

    /// <summary>The BepInEx plugin folders that exist: the game's own, then every r2modman / Thunderstore Mod Manager profile.</summary>
    public static List<(string Label, string PluginsDir)> PluginDirs(string? gameDir)
    {
        var res = new List<(string, string)>();
        void Add(string label, string dir) { if (Directory.Exists(dir)) res.Add((label, dir)); }
        if (!string.IsNullOrEmpty(gameDir)) Add("Valheim", Path.Combine(gameDir, "BepInEx", "plugins"));
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var (manager, root) in new[]
        {
            ("r2modman", Path.Combine(appData, "r2modmanPlus-local", "Valheim", "profiles")),
            ("Thunderstore", Path.Combine(appData, "Thunderstore Mod Manager", "DataFolder", "Valheim", "profiles")),
        })
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var profile in Directory.GetDirectories(root))
                    Add($"{manager}: {Path.GetFileName(profile)}", Path.Combine(profile, "BepInEx", "plugins"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return res;
    }

    /// <summary>True when the file starts with the Unity asset bundle signature.</summary>
    public static bool IsUnityBundle(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[7];
            return f.Read(head) == 7 && head.SequenceEqual("UnityFS"u8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static List<ModCandidate> Find(string? gameDir) => Find(PluginDirs(gameDir));

    public static List<ModCandidate> Find(IEnumerable<(string Label, string PluginsDir)> dirs)
    {
        var byKey = new Dictionary<string, ModCandidate>(StringComparer.OrdinalIgnoreCase);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        foreach (var (label, plugins) in dirs)
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(plugins, "*", opts).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files)
            {
                FileInfo fi;
                try { fi = new FileInfo(file); if (fi.Length < MinSize) continue; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                string ext = fi.Extension.ToLowerInvariant();
                if (ext is ".dll" or ".pdb" or ".json" or ".txt" or ".md" or ".png" or ".jpg" or ".cfg" or ".yml" or ".xml") continue;
                if (!IsUnityBundle(file)) continue;

                // The same mod installed in several places (game folder, profiles) is one mod.
                string key = fi.Name + "|" + fi.Length;
                if (byKey.TryGetValue(key, out var known)) { if (!known.Sources.Contains(label)) known.Sources.Add(label); continue; }
                byKey[key] = Candidate(file, plugins, label);
            }
        }
        // Different versions of one mod across profiles: read the newest, list every place it was found.
        return byKey.Values.GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var best = g.OrderByDescending(c => c.Bundle.TimeUtc).ThenByDescending(c => c.Bundle.Size).First();
            foreach (var s in g.SelectMany(c => c.Sources)) if (!best.Sources.Contains(s)) best.Sources.Add(s);
            return best;
        }).ToList();
    }

    /// <summary>Describes one bundle. <paramref name="pluginsDir"/> may be null for a bundle given directly.</summary>
    public static ModCandidate Candidate(string bundlePath, string? pluginsDir, string label)
    {
        var fi = new FileInfo(bundlePath);
        string bundleDir = fi.DirectoryName!;
        string? name = null, manifestDir = null;

        // Thunderstore packages carry a manifest.json with the mod's name, at or above the bundle.
        string? dir = bundleDir;
        for (int up = 0; up < 3 && dir != null && name == null; up++, dir = Path.GetDirectoryName(dir))
        {
            string mf = Path.Combine(dir, "manifest.json");
            if (!File.Exists(mf)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(mf));
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("name", out var n)
                    && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString()))
                { name = n.GetString()!.Trim(); manifestDir = dir; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        if (name == null && pluginsDir != null)
        {
            string rel = Path.GetRelativePath(pluginsDir, bundlePath);
            string first = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            if (first != fi.Name && first != "..")
            {
                // Mod managers name the folder "Author-ModName".
                int dash = first.IndexOf('-');
                name = dash > 0 && dash < first.Length - 1 ? first[(dash + 1)..] : first;
            }
        }
        name ??= fi.Name;

        var nameDirs = new List<string> { manifestDir ?? bundleDir };
        if (pluginsDir != null && Path.GetDirectoryName(pluginsDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { } bepInEx)
            nameDirs.Add(Path.Combine(bepInEx, "config"));
        if (manifestDir != null) nameDirs.Add(Path.Combine(manifestDir, "config"));

        return new ModCandidate(SafeId(name + "_" + fi.Name), name, new List<string> { label },
            new ModBundle(fi.FullName, fi.Length, fi.LastWriteTimeUtc), nameDirs.Distinct().ToList());
    }

    static string SafeId(string s)
    {
        var chars = s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray();
        string id = new string(chars).Trim('.', '_');
        return id.Length == 0 ? "mod" : id.Length > 80 ? id[..80] : id;
    }
}
