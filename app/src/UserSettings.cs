using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace ValheimPlanner;

/// <summary>Small key/value store in user://settings.json. Each writer only touches its own key.</summary>
public static class UserSettings
{
    const string FilePath = "user://settings.json";

    static Dictionary<string, JsonElement> ReadAll()
    {
        try
        {
            if (FileAccess.FileExists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(FileAccess.GetFileAsString(FilePath)) ?? new();
        }
        catch (Exception) { /* corrupt settings: start again */ }
        return new();
    }

    public static JsonElement? Get(string key) => ReadAll().TryGetValue(key, out var v) ? v : null;

    public static void Set(string key, object value)
    {
        var all = ReadAll();
        all[key] = JsonSerializer.SerializeToElement(value);
        using var f = FileAccess.Open(FilePath, FileAccess.ModeFlags.Write);
        f?.StoreString(JsonSerializer.Serialize(all));
    }
}
