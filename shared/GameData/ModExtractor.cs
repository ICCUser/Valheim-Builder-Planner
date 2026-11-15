using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace ValheimPlanner.GameData;

public sealed record ModInfo(int Version, string Id, string Name, string Bundle, long Size, DateTime TimeUtc, int Pieces, int Shapes, int Skipped, string? Problem);

/// <summary>
/// Reads the building pieces of one mod bundle found on the player's computer (read-only, the mod's code is never run)
/// and writes them in the same format as the game's own pieces. It knows no mod in particular: a piece is any prefab
/// carrying Valheim's Piece and WearNTear components, which every piece mod needs for the game itself.
/// Costs and crafting stations are usually set by the mod's code, so they are not available here.
/// </summary>
public static class ModExtractor
{
    public const int FormatVersion = 1;
    const string InfoFile = "extract_info.json";

    public static ModInfo Run(ModCandidate mod, string outDir)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        var am = new AssetsManager();
        try
        {
            var bun = am.LoadBundleFile(mod.Bundle.Path, true);
            var pieces = new List<PieceData>();
            var meshOut = new List<(string, List<MeshExtract.Surface>)>();
            var seen = new HashSet<string>();
            int skipped = 0;
            string unity = "";

            var names = ModNames.Load(mod.NameDirs);
            var dirs = bun.file.BlockAndDirInfo.DirectoryInfos;
            for (int fi = 0; fi < dirs.Count; fi++)
            {
                if ((dirs[fi].Flags & 4) == 0) continue;            // not a serialized assets file (.resS, .resource)
                AssetsFileInstance afi;
                try { afi = am.LoadAssetsFileFromBundle(bun, fi, false); }
                catch (Exception) { skipped++; continue; }
                var f = afi.file;
                unity = f.Metadata.UnityVersion;

                var kindByScript = new Dictionary<ushort, string>();
                foreach (var a in f.GetAssetsOfType(AssetClassID.MonoBehaviour))
                {
                    try
                    {
                        ushort si = a.GetScriptIndex(f);
                        if (kindByScript.TryGetValue(si, out var known) && known != "Piece") continue;
                        var mb = am.GetBaseField(afi, a);
                        if (known == null) kindByScript[si] = known = PieceReader.KindOf(mb);
                        if (known != "Piece") continue;

                        var rootGo = am.GetExtAsset(afi, mb["m_GameObject"]).baseField;
                        if (rootGo == null || !IsRoot(am, afi, rootGo)) continue;
                        var pd = PieceReader.Read(am, afi, rootGo);
                        if (pd == null || pd.Stability == null || pd.Prefab.Length == 0) continue;
                        if (!seen.Add(pd.Prefab)) { skipped++; continue; }

                        pd.Mod = mod.Name;
                        pd.CostUnknown = true;
                        pd.Enabled = true;
                        pd.Resources.Clear();
                        pd.Station = null;
                        pd.Names = NamesFor(pd, names);
                        pieces.Add(pd);
                        try { meshOut.Add((pd.Prefab, MeshExtract.Extract(am, afi, bun, rootGo))); }
                        catch (Exception) { meshOut.Add((pd.Prefab, new List<MeshExtract.Surface>())); }
                    }
                    catch (Exception) { skipped++; }
                }
            }

            Directory.CreateDirectory(outDir);
            foreach (var stale in new[] { "pieces.json", "meshes.bin" }) File.Delete(Path.Combine(outDir, stale));
            if (pieces.Count > 0)
            {
                var output = new
                {
                    Source = new { Mod = mod.Name, Unity = unity, Extracted = DateTime.UtcNow.ToString("u") },
                    CoordinateSystem = "Unity: left-handed, +Y up, +Z forward, metres, relative to piece origin",
                    Categories = Array.Empty<object>(),
                    Pieces = pieces,
                };
                File.WriteAllText(Path.Combine(outDir, "pieces.json"), JsonSerializer.Serialize(output, PieceReader.Json));
                MeshExtract.Write(Path.Combine(outDir, "meshes.bin"), meshOut);
            }
            var info = new ModInfo(FormatVersion, mod.Id, mod.Name, mod.Bundle.Path, mod.Bundle.Size, mod.Bundle.TimeUtc,
                pieces.Count, meshOut.Count(m => m.Item2.Count > 0), skipped, null);
            WriteInfo(outDir, info);
            return info;
        }
        finally
        {
            am.UnloadAll(true);
            GC.Collect();
        }
    }

    /// <summary>Remembers that a bundle could not be read, so it is not tried again until it changes.</summary>
    public static ModInfo WriteProblem(ModCandidate mod, string outDir, string problem)
    {
        var info = new ModInfo(FormatVersion, mod.Id, mod.Name, mod.Bundle.Path, mod.Bundle.Size, mod.Bundle.TimeUtc, 0, 0, 0, problem);
        try { Directory.CreateDirectory(outDir); WriteInfo(outDir, info); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return info;
    }

    static void WriteInfo(string outDir, ModInfo info) => File.WriteAllText(Path.Combine(outDir, InfoFile), JsonSerializer.Serialize(info));

    public static ModInfo? ReadInfo(string outDir)
    {
        try
        {
            string p = Path.Combine(outDir, InfoFile);
            return File.Exists(p) ? JsonSerializer.Deserialize<ModInfo>(File.ReadAllText(p)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static bool IsCurrent(ModInfo info, ModBundle b) =>
        info.Version == FormatVersion && info.Size == b.Size && info.TimeUtc == b.TimeUtc;

    static bool IsRoot(AssetsManager am, AssetsFileInstance afi, AssetTypeValueField go)
    {
        foreach (var c in go["m_Component"]["Array"].Children)
        {
            var ext = am.GetExtAsset(afi, c["component"]);
            if (ext.info?.TypeId is 4 or 224) return ext.baseField["m_Father"]["m_PathID"].AsLong == 0;
        }
        return false;
    }

    static Dictionary<string, string> NamesFor(PieceData pd, Dictionary<string, Dictionary<string, string>> names)
    {
        if (pd.Name.StartsWith('$') && names.TryGetValue(pd.Name[1..], out var row) && row.Count > 0)
        {
            var d = new Dictionary<string, string>(row);
            d.TryAdd("English", ModNames.Pretty(pd.Prefab));
            return d;
        }
        string plain = pd.Name.Length > 0 && !pd.Name.StartsWith('$') ? pd.Name : ModNames.Pretty(pd.Prefab);
        return new Dictionary<string, string> { ["English"] = plain };
    }
}
