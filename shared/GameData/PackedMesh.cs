using System;
using System.Numerics;
using AssetsTools.NET;

namespace ValheimPlanner.GameData;

/// <summary>
/// Unity "mesh compression": positions, normals and triangles are bit-packed in m_CompressedMesh
/// instead of the regular vertex and index buffers. Many mods ship their meshes this way.
/// </summary>
public static class PackedMesh
{
    /// <summary>Vertex count of a mesh, whether it is stored plainly or bit-packed.</summary>
    public static int VertexCount(AssetTypeValueField mesh)
    {
        int vc = (int)mesh["m_VertexData"]["m_VertexCount"].AsUInt;
        if (vc > 0) return vc;
        var cm = mesh["m_CompressedMesh"];
        return cm.IsDummy ? 0 : (int)(cm["m_Vertices"]["m_NumItems"].AsUInt / 3);
    }

    public static bool TryDecode(AssetTypeValueField mesh, out Vector3[] positions, out Vector3[]? normals, out int[] triangles)
    {
        positions = Array.Empty<Vector3>(); normals = null; triangles = Array.Empty<int>();
        var cm = mesh["m_CompressedMesh"];
        if (cm.IsDummy) return false;
        var v = Floats(cm["m_Vertices"]);
        if (v.Length < 3) return false;
        int vc = v.Length / 3;
        positions = new Vector3[vc];
        for (int i = 0; i < vc; i++) positions[i] = new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]);

        var n = Floats(cm["m_Normals"]);
        if (n.Length >= vc * 2)
        {
            var signs = Ints(cm["m_NormalSigns"]);
            normals = new Vector3[vc];
            for (int i = 0; i < vc; i++)
            {
                float x = n[i * 2], y = n[i * 2 + 1];
                float zz = 1f - x * x - y * y;
                float z = zz > 0 ? MathF.Sqrt(zz) : 0f;
                if (i < signs.Length && signs[i] == 0) z = -z;
                normals[i] = new Vector3(x, y, z);
            }
        }

        var t = Ints(cm["m_Triangles"]);
        triangles = new int[t.Length];
        for (int i = 0; i < t.Length; i++) triangles[i] = (int)t[i];
        return true;
    }

    static float[] Floats(AssetTypeValueField pv)
    {
        if (pv.IsDummy) return Array.Empty<float>();
        int bits = pv["m_BitSize"].AsByte;
        var raw = Unpack(pv["m_Data"]["Array"].AsByteArray, (int)pv["m_NumItems"].AsUInt, bits);
        float range = pv["m_Range"].AsFloat, start = pv["m_Start"].AsFloat;
        float scale = bits == 0 ? 0f : (float)(1.0 / ((1UL << bits) - 1));
        var res = new float[raw.Length];
        for (int i = 0; i < raw.Length; i++) res[i] = raw[i] * scale * range + start;
        return res;
    }

    static uint[] Ints(AssetTypeValueField pv) =>
        pv.IsDummy ? Array.Empty<uint>() : Unpack(pv["m_Data"]["Array"].AsByteArray, (int)pv["m_NumItems"].AsUInt, pv["m_BitSize"].AsByte);

    /// <summary>Values of <paramref name="bitSize"/> bits each, packed least significant bit first.</summary>
    static uint[] Unpack(byte[] data, int count, int bitSize)
    {
        if (bitSize == 0) return new uint[count];               // every value equals the start value
        if (bitSize < 0 || bitSize > 32 || (long)count * bitSize > (long)data.Length * 8) return Array.Empty<uint>();
        var res = new uint[count];
        int index = 0, bitPos = 0;
        for (int i = 0; i < count; i++)
        {
            ulong value = 0; int got = 0;
            while (got < bitSize)
            {
                value |= (ulong)(data[index] >> bitPos) << got;
                int take = Math.Min(bitSize - got, 8 - bitPos);
                bitPos += take; got += take;
                if (bitPos == 8) { index++; bitPos = 0; }
            }
            res[i] = (uint)(value & ((1UL << bitSize) - 1));
        }
        return res;
    }
}
