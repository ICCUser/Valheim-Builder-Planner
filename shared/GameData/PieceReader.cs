using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace ValheimPlanner.GameData;

/// <summary>
/// Reads one building piece (a prefab with Valheim's Piece component) from an asset file: the game's own bundle or a mod's.
/// It only relies on the fields of the game's Piece and WearNTear components, so it works for any bundle that holds pieces.
/// </summary>
public static class PieceReader
{
    public const uint SnapTag = 20000;          // GameObject tag "snappoint"
    static readonly string[] MaterialNames = { "Wood", "Stone", "Iron", "HardWood", "Marble", "Ashstone", "Ancient", "Ice", "Timberwood" };

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>"Piece", "WearNTear", "PieceTable" or "" from the fields of a MonoBehaviour.</summary>
    public static string KindOf(AssetTypeValueField mb)
    {
        var n = mb.Children.Select(x => x.FieldName).ToHashSet();
        return n.Contains("m_craftingStation") && n.Contains("m_resources") && n.Contains("m_category") ? "Piece"
            : n.Contains("m_materialType") && n.Contains("m_supports") ? "WearNTear"
            : n.Contains("m_pieces") && n.Contains("m_categories") ? "PieceTable" : "";
    }

    public static PieceData? Read(AssetsManager am, AssetsFileInstance afi, AssetTypeValueField rootGo)
    {
        List<AssetExternal> Components(AssetTypeValueField go) =>
            go["m_Component"]["Array"].Children.Select(c => am.GetExtAsset(afi, c["component"])).ToList();
        AssetTypeValueField GoOf(AssetTypeValueField comp) => am.GetExtAsset(afi, comp["m_GameObject"]).baseField;
        static Vector3 V3(AssetTypeValueField v) => new(v["x"].AsFloat, v["y"].AsFloat, v["z"].AsFloat);
        static Quaternion Q(AssetTypeValueField v) => new(v["x"].AsFloat, v["y"].AsFloat, v["z"].AsFloat, v["w"].AsFloat);
        static float R(float x) => MathF.Round(x, 4) + 0f;
        static float[] A(Vector3 v) => new[] { R(v.X), R(v.Y), R(v.Z) };
        static float[] AQ(Quaternion q) => new[] { R(q.X), R(q.Y), R(q.Z), R(q.W) };

        AssetTypeValueField? piece = null, wnt = null;
        foreach (var c in Components(rootGo).Where(c => c.info?.TypeId == 114 && c.baseField != null))
        {
            var k = KindOf(c.baseField);
            if (k == "Piece") piece = c.baseField; else if (k == "WearNTear") wnt = c.baseField;
        }
        if (piece == null) return null;

        var pd = new PieceData
        {
            Prefab = rootGo["m_Name"].AsString,
            Name = piece["m_name"].AsString,
            Category = piece["m_category"].AsInt,
            Enabled = piece["m_enabled"].AsBool,
            GroundPiece = piece["m_groundPiece"].AsBool,
            GroundOnly = piece["m_groundOnly"].AsBool,
            CanRotate = piece["m_canRotate"].AsBool,
            Comfort = piece["m_comfort"].AsInt,
        };
        pd.Station = am.GetExtAsset(afi, piece["m_craftingStation"]).baseField?["m_name"].AsString;
        foreach (var r in piece["m_resources"]["Array"].Children)
        {
            var item = am.GetExtAsset(afi, r["m_resItem"]).baseField;
            pd.Resources.Add(new ResourceData(item != null ? GoOf(item)["m_Name"].AsString : "?", r["m_amount"].AsInt, r["m_recover"].AsBool)
            { Token = item?["m_itemData"]["m_shared"]["m_name"].AsString ?? "" });
        }
        if (wnt != null)
        {
            int mt = wnt["m_materialType"].AsInt;
            pd.Stability = new StabilityData(mt < MaterialNames.Length ? MaterialNames[mt] : mt.ToString(CultureInfo.InvariantCulture),
                wnt["m_supports"].AsBool, A(V3(wnt["m_comOffset"])), R(wnt["m_health"].AsFloat), wnt["m_forceCorrectCOMCalculation"].AsBool);
        }

        // Walk hierarchy below the root; the root's own transform is replaced by the placement transform.
        void Walk(AssetTypeValueField go, Matrix4x4 parent, Quaternion parentRot, Vector3 parentScale, bool isRoot, bool parentActive)
        {
            bool active = parentActive && go["m_IsActive"].AsBool;
            var cs = Components(go);
            var tr = cs.First(c => c.info!.TypeId is 4 or 224).baseField;
            Matrix4x4 world; Quaternion rot; Vector3 scale;
            if (isRoot) { world = Matrix4x4.Identity; rot = Quaternion.Identity; scale = Vector3.One; }
            else
            {
                var lp = V3(tr["m_LocalPosition"]); var lq = Q(tr["m_LocalRotation"]); var ls = V3(tr["m_LocalScale"]);
                world = Matrix4x4.CreateScale(ls) * Matrix4x4.CreateFromQuaternion(lq) * Matrix4x4.CreateTranslation(lp) * parent;
                rot = parentRot * lq; scale = parentScale * ls;
            }
            if (!isRoot && go["m_Tag"].AsUInt == SnapTag)
                pd.SnapPoints.Add(new SnapData(go["m_Name"].AsString, A(Vector3.Transform(Vector3.Zero, world))));

            foreach (var c in cs)
            {
                var b = c.baseField; int t = c.info!.TypeId;
                if (t is not (65 or 64 or 135 or 136) || b["m_IsTrigger"].AsBool) continue;
                ColliderData cd;
                if (t == 65)
                    cd = new ColliderData("box", A(Vector3.Transform(V3(b["m_Center"]), world)), A(V3(b["m_Size"]) * scale), AQ(rot));
                else if (t == 64)
                {
                    var mesh = am.GetExtAsset(afi, b["m_Mesh"]).baseField;
                    if (mesh == null) continue;
                    var aabb = mesh["m_LocalAABB"];
                    cd = new ColliderData("mesh", A(Vector3.Transform(V3(aabb["m_Center"]), world)), A(V3(aabb["m_Extent"]) * 2 * scale), AQ(rot));
                }
                else if (t == 135)
                {
                    float rad = b["m_Radius"].AsFloat * MathF.Max(scale.X, MathF.Max(scale.Y, scale.Z));
                    cd = new ColliderData("sphere", A(Vector3.Transform(V3(b["m_Center"]), world)), new[] { R(rad * 2), R(rad * 2), R(rad * 2) }, AQ(rot));
                }
                else
                {
                    int dir = b["m_Direction"].AsInt; float rad = b["m_Radius"].AsFloat, h = b["m_Height"].AsFloat;
                    var size = new Vector3(rad * 2, rad * 2, rad * 2); if (dir == 0) size.X = h; else if (dir == 1) size.Y = h; else size.Z = h;
                    cd = new ColliderData("capsule", A(Vector3.Transform(V3(b["m_Center"]), world)), A(size * scale), AQ(rot));
                }
                cd.Active = active && b["m_Enabled"].AsBool;
                pd.Colliders.Add(cd);
            }
            foreach (var ch in tr["m_Children"]["Array"].Children)
            {
                var ct = am.GetExtAsset(afi, ch).baseField;
                Walk(am.GetExtAsset(afi, ct["m_GameObject"]).baseField, world, rot, scale, false, active);
            }
        }
        Walk(rootGo, Matrix4x4.Identity, Quaternion.Identity, Vector3.One, true, true);
        return pd;
    }

}

public sealed class PieceData
    {
        public string Prefab { get; set; } = "";
        public string Name { get; set; } = "";
        public Dictionary<string, string>? Names { get; set; }
        public Dictionary<string, string>? StationNames { get; set; }
        public int Category { get; set; }
        public bool Enabled { get; set; }
        [JsonIgnore] public string? Station { get; set; }
        public List<ResourceData> Resources { get; } = new();
        public StabilityData? Stability { get; set; }
        public List<SnapData> SnapPoints { get; } = new();
        public List<ColliderData> Colliders { get; } = new();
        public bool GroundPiece { get; set; }
        public bool GroundOnly { get; set; }
        public bool CanRotate { get; set; }
        public int Comfort { get; set; }
        /// <summary>Display name of the mod the piece comes from (null for the game's own pieces).</summary>
        public string? Mod { get; set; }
        public bool? CostUnknown { get; set; }
    }
public sealed record ResourceData(string Item, int Amount, bool Recover)
    {
        [JsonIgnore] public string Token { get; set; } = "";
        public Dictionary<string, string>? Names { get; set; }
    }
public sealed record StabilityData(string Material, bool Supports, float[] ComOffset, float Health, bool ForceCorrectCom);
public sealed record SnapData(string Name, float[] Pos);
public sealed record ColliderData(string Shape, float[] Center, float[] Size, float[] Rotation)
    {
        public bool Active { get; set; }
    }
