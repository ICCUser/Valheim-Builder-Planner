using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace ValheimPlanner.GameData;

/// <summary>
/// Reads the player's own Valheim install (read-only) and writes, into a local folder:
///   pieces.json  — every Hammer piece: names in all game languages, cost, station, stability material, snap points, colliders
///   meshes.bin   — piece shapes (geometry only, no textures)
///   extract_info.json — which install/version the data came from
/// Nothing from the game ships with the planner: this runs on each player's machine.
/// Coordinates are Unity's (left-handed, Y up, metres), relative to the piece origin.
/// </summary>
public static class GameExtractor
{
    public const int FormatVersion = 1;

    public sealed record Info(int Version, string GamePath, string Bundle, long BundleSize, DateTime BundleTime, string Unity, DateTime Extracted, int Pieces, int Shapes);

    // ---------------------------------------------------------------- locating the game
    /// <summary>Valheim folders found through Steam (registry + library folders), best first.</summary>
    public static List<string> FindInstalls()
    {
        var steamRoots = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var (hive, key, value) in new[]
            {
                (Microsoft.Win32.Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
            })
            {
                try { if (hive.OpenSubKey(key)?.GetValue(value) is string s) steamRoots.Add(s.Replace('/', '\\')); }
                catch (Exception) { /* no access: try the next one */ }
            }
            steamRoots.Add(@"C:\Program Files (x86)\Steam");
        }
        else
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            steamRoots.Add(Path.Combine(home, ".steam", "steam"));
            steamRoots.Add(Path.Combine(home, ".local", "share", "Steam"));
        }

        var libraries = new List<string>();
        foreach (var root in steamRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            libraries.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            foreach (var line in File.ReadAllLines(vdf))
            {
                var t = line.Trim();
                if (!t.StartsWith("\"path\"")) continue;
                var parts = t.Split('"');
                if (parts.Length >= 4) libraries.Add(parts[3].Replace(@"\\", @"\"));
            }
        }
        return libraries.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(l => Path.Combine(l, "steamapps", "common", "Valheim"))
            .Where(IsValheimFolder).ToList();
    }

    public static bool IsValheimFolder(string? dir) =>
        !string.IsNullOrEmpty(dir) && Directory.Exists(Path.Combine(dir, "valheim_Data", "StreamingAssets", "SoftRef", "Bundles"));

    /// <summary>The bundle holding Assets/GameElements/Pieces, found through the game's own manifest.</summary>
    public static string FindPieceBundle(string game)
    {
        var softRef = Path.Combine(game, "valheim_Data", "StreamingAssets", "SoftRef");
        var counts = new Dictionary<string, int>();
        string? bundle = null;
        foreach (var line in File.ReadLines(Path.Combine(softRef, "manifest_extended")))
        {
            var t = line.Trim();
            if (t.StartsWith("bundle: ")) bundle = t[8..];
            else if (bundle != null && t.StartsWith("path in bundle: Assets/GameElements/Pieces/") && t.EndsWith(".prefab"))
                counts[bundle] = counts.GetValueOrDefault(bundle) + 1;
        }
        if (counts.Count == 0) throw new InvalidOperationException("No building pieces found in the game manifest");
        return Path.Combine(softRef, "Bundles", counts.OrderByDescending(kv => kv.Value).First().Key);
    }

    public static Info? ReadInfo(string outDir)
    {
        var p = Path.Combine(outDir, "extract_info.json");
        if (!File.Exists(p) || !File.Exists(Path.Combine(outDir, "pieces.json"))) return null;
        try { return JsonSerializer.Deserialize<Info>(File.ReadAllText(p)); }
        catch (Exception) { return null; }
    }

    /// <summary>True when the data on disk no longer matches the installed game (game update, other folder).</summary>
    public static bool IsOutdated(Info info)
    {
        if (info.Version != FormatVersion || !IsValheimFolder(info.GamePath) || !File.Exists(info.Bundle)) return true;
        var fi = new FileInfo(info.Bundle);
        return fi.Length != info.BundleSize || fi.LastWriteTimeUtc != info.BundleTime;
    }

    // ---------------------------------------------------------------- extraction
    /// <param name="progress">(fraction 0..1, step key) — step keys are English UI texts.</param>
    public static Info Run(string game, string outDir, Action<float, string>? progress = null)
    {
        void P(float f, string s) => progress?.Invoke(f, s);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

        P(0.02f, "Opening game files…");
        string bundlePath = FindPieceBundle(game);
        var am = new AssetsManager();
        try
        {
            var bun = am.LoadBundleFile(bundlePath, true);
            var afi = am.LoadAssetsFileFromBundle(bun, 0, false);
            var f = afi.file;

            P(0.25f, "Finding the hammer pieces…");
            var scriptKind = new Dictionary<ushort, string>();
            AssetTypeValueField? hammerTable = null;
            AssetTypeValueField GoOf(AssetTypeValueField comp) => am.GetExtAsset(afi, comp["m_GameObject"]).baseField;
            foreach (var a in f.GetAssetsOfType(AssetClassID.MonoBehaviour))
            {
                var si = a.GetScriptIndex(f);
                if (!scriptKind.ContainsKey(si)) scriptKind[si] = PieceReader.KindOf(am.GetBaseField(afi, a));
                if (scriptKind[si] == "PieceTable")
                {
                    var bf = am.GetBaseField(afi, a);
                    if (GoOf(bf)["m_Name"].AsString == "_HammerPieceTable") hammerTable = bf;
                }
            }
            if (hammerTable == null) throw new InvalidOperationException("Hammer piece table not found");

            var categoryLabels = hammerTable["m_categoryLabels"]["Array"].Children.Select(c => c.AsString).ToList();
            var categoryIds = hammerTable["m_categories"]["Array"].Children.Select(c => c.AsInt).ToList();

            var pieces = new List<PieceData>();
            var meshOut = new List<(string, List<MeshExtract.Surface>)>();
            var refs = hammerTable["m_pieces"]["Array"].Children;
            for (int pi = 0; pi < refs.Count; pi++)
            {
                if (pi % 8 == 0) P(0.30f + 0.55f * pi / refs.Count, "Reading pieces and shapes…");
                var rootGo = am.GetExtAsset(afi, refs[pi]).baseField;
                if (rootGo == null) continue;
                var pd = PieceReader.Read(am, afi, rootGo);
                if (pd == null) continue;
                pieces.Add(pd);
                try { meshOut.Add((pd.Prefab, MeshExtract.Extract(am, afi, bun, rootGo))); }
                catch (Exception) { meshOut.Add((pd.Prefab, new List<MeshExtract.Surface>())); }
            }

            P(0.87f, "Reading names in every language…");
            var loc = LoadLocalization(am, Path.Combine(game, "valheim_Data", "resources.assets"));
            Dictionary<string, string>? All(string? token)
            {
                if (token == null || !token.StartsWith('$') || !loc.TryGetValue(token[1..], out var row)) return null;
                var d = row.Where(kv => !string.IsNullOrWhiteSpace(kv.Value) && kv.Key != "").ToDictionary(kv => kv.Key, kv => kv.Value.Trim());
                return d.Count > 0 ? d : null;
            }
            foreach (var p in pieces)
            {
                p.Names = All(p.Name);
                p.StationNames = All(p.Station);
                foreach (var r in p.Resources) r.Names = All(r.Token);
            }

            P(0.94f, "Saving…");
            var output = new
            {
                Source = new { Game = "Valheim", Unity = f.Metadata.UnityVersion, Extracted = DateTime.UtcNow.ToString("u") },
                CoordinateSystem = "Unity: left-handed, +Y up, +Z forward, metres, relative to piece origin",
                Categories = categoryIds.Zip(categoryLabels, (id, label) => new { Id = id, Label = label, Names = All(label) }),
                Pieces = pieces,
            };
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "pieces.json"), JsonSerializer.Serialize(output, PieceReader.Json));
            MeshExtract.Write(Path.Combine(outDir, "meshes.bin"), meshOut);

            var bi = new FileInfo(bundlePath);
            var info = new Info(FormatVersion, game, bundlePath, bi.Length, bi.LastWriteTimeUtc, f.Metadata.UnityVersion, DateTime.UtcNow,
                pieces.Count, meshOut.Count(m => m.Item2.Count > 0));
            File.WriteAllText(Path.Combine(outDir, "extract_info.json"), JsonSerializer.Serialize(info));
            P(1f, "Done");
            return info;
        }
        finally
        {
            am.UnloadAll(true);
            GC.Collect();
        }
    }


    static Dictionary<string, Dictionary<string, string>> LoadLocalization(AssetsManager am, string resourcesPath)
    {
        var res = new Dictionary<string, Dictionary<string, string>>();
        var ra = am.LoadAssetsFile(resourcesPath, false);
        foreach (var ta in ra.file.GetAssetsOfType(AssetClassID.TextAsset))
        {
            // resources.assets has no type tree; TextAsset layout is: string m_Name (4-aligned), string m_Script.
            var r = ra.file.Reader; r.Position = ta.GetAbsoluteByteOffset(ra.file);
            int nlen = r.ReadInt32(); r.Position += (nlen + 3) & ~3;
            int slen = r.ReadInt32();
            if (slen <= 0 || slen > ta.ByteSize) continue;
            var text = System.Text.Encoding.UTF8.GetString(r.ReadBytes(slen));
            if (!text.Contains("\"piece_woodwall")) continue;
            var rows = ParseCsv(text);
            var header = rows[0];
            foreach (var row in rows.Skip(1))
            {
                if (row.Count == 0 || row[0] == "") continue;
                var d = new Dictionary<string, string>();
                for (int i = 1; i < Math.Min(row.Count, header.Count); i++) d[header[i]] = row[i];
                res[row[0]] = d;
            }
        }
        return res;
    }

    static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var cell = new System.Text.StringBuilder();
        bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q) { if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else q = false; } else cell.Append(c); }
            else if (c == '"') q = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new(); }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

}
