using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using ValheimPlanner.GameData;

namespace ValheimPlanner;

public sealed class ModEntry
{
    public string Id = "", Name = "";
    public List<string> Sources = new();
    public int Pieces, Shapes, Skipped;
    public string? Problem;
    public bool Hidden;
}

/// <summary>
/// Piece mods installed on this computer. At launch the mod folders are listed (fast); mods already read load from
/// the local cache, new or changed ones are read on a background thread and join the catalog when ready.
/// Every mod is handled on its own: one that cannot be read is reported and never affects the rest.
/// No mod at all means none of this does anything: the planner stays plain vanilla.
/// </summary>
public sealed class ModLibrary
{
    readonly string _cacheRoot;
    readonly string? _gameDir;
    readonly ConcurrentQueue<(ModCandidate Mod, ModInfo Info)> _done = new();
    readonly HashSet<string> _hidden = new();
    PieceCatalog _cat = null!;
    Action? _changed;
    volatile bool _running;
    volatile string? _current;

    public List<ModEntry> Entries { get; } = new();
    public bool Busy => _running || !_done.IsEmpty;
    /// <summary>Name of the mod being read right now, if any.</summary>
    public string? CurrentName => _current;

    public ModLibrary(string dataDir, string? gameDir)
    {
        _cacheRoot = Path.Combine(dataDir, "mods");
        _gameDir = gameDir;
        try
        {
            if (UserSettings.Get("hiddenMods") is { ValueKind: JsonValueKind.Array } arr)
                foreach (var e in arr.EnumerateArray()) if (e.GetString() is { } s) _hidden.Add(s);
        }
        catch (Exception) { }
    }

    /// <summary>Folders given by the developer for tests (VBP_MOD_DIRS, ';'-separated) instead of the real mod folders.</summary>
    public static string? TestDirs => System.Environment.GetEnvironmentVariable("VBP_MOD_DIRS") is { Length: > 0 } s ? s : null;

    public void Start(PieceCatalog cat, Action changed)
    {
        _cat = cat; _changed = changed;
        List<ModCandidate> found;
        try
        {
            found = TestDirs is { } t
                ? ModScanner.Find(t.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(d => (Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(d)))) ?? "test", Path.GetFullPath(d))))
                : ModScanner.Find(_gameDir);
        }
        catch (Exception e) { GD.PushWarning($"Mods: scan failed ({e.Message})"); return; }
        if (found.Count == 0) { CleanCache(found); return; }

        var pending = new List<ModCandidate>();
        foreach (var c in found)
        {
            var info = ModExtractor.ReadInfo(Path.Combine(_cacheRoot, c.Id));
            if (info != null && ModExtractor.IsCurrent(info, c.Bundle)) { Merge(c, info); if (info.Pieces > 0) GD.Print($"Mod {c.Name}: cache"); }
            else pending.Add(c);
        }
        CleanCache(found);
        if (pending.Count == 0) return;

        _running = true;
        Task.Run(() =>
        {
            try
            {
                foreach (var c in pending)
                {
                    _current = c.Name;
                    string dir = Path.Combine(_cacheRoot, c.Id);
                    ModInfo info;
                    try { info = ModExtractor.Run(c, dir); }
                    catch (Exception e) { info = ModExtractor.WriteProblem(c, dir, e.Message); }
                    _done.Enqueue((c, info));
                }
            }
            finally { _current = null; _running = false; }
        });
    }

    /// <summary>Call from the main thread (every frame): adds the mods that finished reading.</summary>
    public void Pump()
    {
        bool any = false;
        while (_done.TryDequeue(out var d)) { Merge(d.Mod, d.Info); any = true; }
        if (any) _changed?.Invoke();
    }

    void Merge(ModCandidate c, ModInfo info)
    {
        if (info.Problem == null && info.Pieces == 0) return;      // a bundle without pieces (textures, sounds…): not a piece mod
        var entry = new ModEntry { Id = c.Id, Name = c.Name, Sources = c.Sources, Problem = info.Problem, Skipped = info.Skipped, Shapes = info.Shapes, Hidden = _hidden.Contains(c.Name) };
        if (info.Problem == null)
        {
            try
            {
                string dir = Path.Combine(_cacheRoot, c.Id);
                int before = _cat.Pieces.Count;
                entry.Skipped += _cat.AddMod(File.ReadAllText(Path.Combine(dir, "pieces.json")), c.Name);
                entry.Pieces = _cat.Pieces.Count - before;
                MeshLibrary.AddFile(Path.Combine(dir, "meshes.bin"));
            }
            catch (Exception e)
            {
                entry.Problem = e.Message;
                // Damaged cache: forget it so the mod is read again at next launch.
                try { File.Delete(Path.Combine(_cacheRoot, c.Id, "extract_info.json")); } catch (Exception) { }
            }
        }
        if (entry.Problem != null) GD.PushWarning($"Mod {c.Name}: {entry.Problem}");
        Entries.Add(entry);
    }

    /// <summary>Removes the cached data of mods that are no longer installed.</summary>
    void CleanCache(List<ModCandidate> found)
    {
        if (TestDirs != null || !Directory.Exists(_cacheRoot)) return;
        try
        {
            var keep = found.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in Directory.GetDirectories(_cacheRoot))
                if (!keep.Contains(Path.GetFileName(dir))) Directory.Delete(dir, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public bool IsHidden(PieceDef def) => def.Mod != null && _hidden.Contains(def.Mod);

    public void SetHidden(ModEntry entry, bool hidden)
    {
        foreach (var e in Entries.Where(e => e.Name == entry.Name)) e.Hidden = hidden;
        if (hidden) _hidden.Add(entry.Name); else _hidden.Remove(entry.Name);
        UserSettings.Set("hiddenMods", _hidden.OrderBy(s => s).ToArray());
    }
}
