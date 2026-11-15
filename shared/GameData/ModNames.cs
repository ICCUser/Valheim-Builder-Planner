using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ValheimPlanner.GameData;

/// <summary>Names of modded pieces: the mod's own translation files when it has some, else a readable form of the prefab name.</summary>
public static class ModNames
{
    /// <summary>
    /// token (without '$') → language folder name (the game's language names: "English", "French"…) → text.
    /// Reads every Translations/&lt;Language&gt;/*.json below the given folders (the layout used by Jotunn-based mods).
    /// </summary>
    public static Dictionary<string, Dictionary<string, string>> Load(IEnumerable<string> dirs)
    {
        var res = new Dictionary<string, Dictionary<string, string>>();
        var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            List<string> roots;
            try { roots = Directory.EnumerateDirectories(dir, "Translations", opts).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (Path.GetFileName(dir).Equals("Translations", StringComparison.OrdinalIgnoreCase)) roots.Add(dir);
            foreach (var root in roots)
            {
                string[] langs;
                try { langs = Directory.GetDirectories(root); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var langDir in langs)
                {
                    string lang = Path.GetFileName(langDir);
                    string[] files;
                    try { files = Directory.GetFiles(langDir, "*.json"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                    foreach (var file in files)
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                            if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                            foreach (var kv in doc.RootElement.EnumerateObject())
                            {
                                if (kv.Value.ValueKind != JsonValueKind.String) continue;
                                string token = kv.Name.TrimStart('$');
                                string text = kv.Value.GetString()!.Trim();
                                if (token.Length == 0 || text.Length == 0) continue;
                                if (!res.TryGetValue(token, out var row)) res[token] = row = new Dictionary<string, string>();
                                row.TryAdd(lang, text);
                            }
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
                    }
                }
            }
        }
        return res;
    }

    /// <summary>Readable English name from a prefab name: "mm_corewood_planks_4x4" → "Corewood planks 4x4".</summary>
    public static string Pretty(string prefab)
    {
        string s = prefab.Trim();
        if (s.StartsWith("piece_", StringComparison.OrdinalIgnoreCase)) s = s[6..];
        int us = s.IndexOf('_');
        if (us is 2 or 3 && us < s.Length - 1) s = s[(us + 1)..];      // author prefix such as "mm_"
        s = s.Replace('_', ' ').Trim();
        return s.Length == 0 ? prefab : char.ToUpperInvariant(s[0]) + s[1..];
    }
}
