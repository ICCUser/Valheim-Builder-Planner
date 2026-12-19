// Developer tool: runs the same reading the planner does, from the command line.
//   Extractor [ValheimFolder] [OutputFolder]      the game's pieces (as on first launch)
//   Extractor meshcheck <bundle> <meshName>        decode one mesh of a bundle and compare it with its bounding box
// Defaults: the Valheim install found through Steam, and the planner's user-data folder.
using System.Numerics;
using AssetsTools.NET.Extra;
using ValheimPlanner.GameData;

if (args.Length > 0 && args[0] == "meshcheck") return MeshCheck(args[1], args[2]);
if (args.Length > 0 && args[0] == "mods")
{
    // Extractor mods [ValheimFolder | pluginsDir;pluginsDir…]   lists the mod bundles found
    var found = args.Length > 1 && !GameExtractor.IsValheimFolder(args[1])
        ? ModScanner.Find(args[1].Split(';').Select(d => (Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(d)))) ?? d, Path.GetFullPath(d))))
        : ModScanner.Find(args.Length > 1 ? args[1] : GameExtractor.FindInstalls().FirstOrDefault());
    foreach (var c in found) Console.WriteLine($"{c.Id} | {c.Name} | {string.Join(", ", c.Sources)} | {c.Bundle.Size}");
    Console.WriteLine($"{found.Count} bundle(s)");
    return 0;
}
if (args.Length > 0 && args[0] == "mod")
{
    // Extractor mod <bundlePath> <outDir>   reads one mod bundle
    var cand = ModScanner.Candidate(Path.GetFullPath(args[1]), null, "file");
    var swm = System.Diagnostics.Stopwatch.StartNew();
    try
    {
        var mi = ModExtractor.Run(cand, args[2]);
        Console.WriteLine($"{mi.Name}: {mi.Pieces} pieces, {mi.Shapes} shapes, {mi.Skipped} skipped, {swm.Elapsed.TotalSeconds:0.0} s");
        return 0;
    }
    catch (Exception e) { Console.Error.WriteLine($"{cand.Name}: cannot read ({e.GetType().Name}: {e.Message})"); return 3; }
}

string? game = args.Length > 0 ? args[0] : GameExtractor.FindInstalls().FirstOrDefault();
if (game == null || !GameExtractor.IsValheimFolder(game)) { Console.Error.WriteLine("Valheim install not found"); return 1; }
string outDir = args.Length > 1 ? args[1]
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ValheimBuilderPlanner");

Console.WriteLine($"Valheim: {game}\nOutput:  {outDir}");
var sw = System.Diagnostics.Stopwatch.StartNew();
var info = GameExtractor.Run(game, outDir, (f, step) => Console.WriteLine($"  {f,4:P0}  {step}"));
Console.WriteLine($"{info.Pieces} pieces, {info.Shapes} shapes, Unity {info.Unity}, in {sw.Elapsed.TotalSeconds:0} s");
return 0;

static int MeshCheck(string bundle, string meshName)
{
    var am = new AssetsManager();
    var bun = am.LoadBundleFile(bundle, true);
    var afi = am.LoadAssetsFileFromBundle(bun, 0, false);
    foreach (var a in afi.file.GetAssetsOfType(AssetClassID.Mesh))
    {
        var m = am.GetBaseField(afi, a);
        if (m["m_Name"].AsString != meshName) continue;
        MeshExtract.Decode(m, bun, out var pos, out var nrm, out var idx);
        var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
        foreach (var p in pos) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        var c = m["m_LocalAABB"]["m_Center"]; var e = m["m_LocalAABB"]["m_Extent"];
        var bc = new Vector3(c["x"].AsFloat, c["y"].AsFloat, c["z"].AsFloat); var be = new Vector3(e["x"].AsFloat, e["y"].AsFloat, e["z"].AsFloat);
        bool ok = pos.Length > 0 && Vector3.Distance(min, bc - be) < 0.01f && Vector3.Distance(max, bc + be) < 0.01f
            && idx.Length % 3 == 0 && idx.All(i => i >= 0 && i < pos.Length);
        Console.WriteLine($"{meshName}: compression {m["m_MeshCompression"].AsInt} vertices {pos.Length} triangles {idx.Length / 3} normals {(nrm == null ? "none" : "yes")} bounds {min} {max} {(ok ? "AABB OK" : "AABB MISMATCH")}");
        return ok ? 0 : 2;
    }
    Console.Error.WriteLine("mesh not found");
    return 1;
}
