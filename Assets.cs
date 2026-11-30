using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Cryptids;

public static class Assets
{
    static Mesh _mesh;
    static Material[] _mats;
    static readonly Dictionary<string, Texture2D> Textures = new();
    public static Dictionary<string, float> Factors = new();

    public static byte[] Bytes(string name)
    {
        using var s = typeof(Assets).Assembly.GetManifestResourceStream("Cryptids." + name);
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    public static Texture2D Tex(string file, bool linear)
    {
        if (Textures.TryGetValue(file, out var t) && t) return t;
        t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = "Cryptids_" + file };
        ImageConversion.LoadImage(t, Bytes(file), false);
        t.Compress(true);
        t.Apply(false, true);
        Object.DontDestroyOnLoad(t);
        return Textures[file] = t;
    }

    public static Mesh Mesh()
    {
        if (_mesh) return _mesh;
        using var r = new BinaryReader(new MemoryStream(Bytes("slender.bin")));
        r.ReadBytes(8);
        var n = r.ReadInt32();
        Vector3 V() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        var v = new Vector3[n];
        for (var i = 0; i < n; i++) v[i] = V();
        var nn = new Vector3[n];
        for (var i = 0; i < n; i++) nn[i] = V();
        var uv = new Vector2[n];
        for (var i = 0; i < n; i++) uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
        var bw = new BoneWeight[n];
        for (var i = 0; i < n; i++)
        {
            int a = r.ReadInt32(), b = r.ReadInt32(), c = r.ReadInt32(), d = r.ReadInt32();
            bw[i] = new BoneWeight { boneIndex0 = a, boneIndex1 = b, boneIndex2 = c, boneIndex3 = d, weight0 = r.ReadSingle(), weight1 = r.ReadSingle(), weight2 = r.ReadSingle(), weight3 = r.ReadSingle() };
        }
        var subs = new int[r.ReadInt32()][];
        for (var s = 0; s < subs.Length; s++)
        {
            subs[s] = new int[r.ReadInt32()];
            for (var i = 0; i < subs[s].Length; i++) subs[s][i] = r.ReadInt32();
        }
        var bind = new Matrix4x4[r.ReadInt32()];
        for (var i = 0; i < bind.Length; i++)
        {
            var m = new Matrix4x4();
            m.m00 = r.ReadSingle(); m.m01 = r.ReadSingle(); m.m02 = r.ReadSingle(); m.m03 = r.ReadSingle();
            m.m10 = r.ReadSingle(); m.m11 = r.ReadSingle(); m.m12 = r.ReadSingle(); m.m13 = r.ReadSingle();
            m.m20 = r.ReadSingle(); m.m21 = r.ReadSingle(); m.m22 = r.ReadSingle(); m.m23 = r.ReadSingle();
            m.m30 = r.ReadSingle(); m.m31 = r.ReadSingle(); m.m32 = r.ReadSingle(); m.m33 = r.ReadSingle();
            bind[i] = m;
        }
        Factors = new Dictionary<string, float>();
        var nf = r.ReadInt32();
        for (var i = 0; i < nf; i++)
        {
            var name = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
            Factors[name] = r.ReadSingle();
        }
        var mesh = new Mesh { name = "SlenderMan" };
        mesh.vertices = v;
        mesh.normals = nn;
        mesh.uv = uv;
        mesh.boneWeights = bw;
        mesh.bindposes = bind;
        mesh.subMeshCount = subs.Length;
        for (var s = 0; s < subs.Length; s++) mesh.SetTriangles(subs[s], s);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        Object.DontDestroyOnLoad(mesh);
        return _mesh = mesh;
    }

    public static Material[] Materials(Material skin, Material cloth)
    {
        if (_mats != null && _mats.All(m => m)) return _mats;
        Material Mk(Material src, string part)
        {
            var m = new Material(src) { name = "Slender_" + part };
            m.SetTexture("_BaseColorMap", Tex(part + "_base.jpg", false));
            m.SetTexture("_MaskMap", Tex(part + "_mask.png", true));
            m.SetTexture("_NormalMap", Tex(part + "_normal.jpg", true));
            m.SetColor("_BaseColor", Color.white);
            Object.DontDestroyOnLoad(m);
            return m;
        }
        return _mats = new[] { Mk(cloth, "clothing"), Mk(skin, "skin") };
    }

    // Darker and redder the more he has been hurt.
    public static void Bleed(float k)
    {
        if (_mats == null) return;
        // Past 1 the pale skin is gone under blood.
        var c = k <= 1 ? Color.Lerp(Color.white, new Color(0.5f, 0.28f, 0.28f), Mathf.Clamp01(k)) : Color.Lerp(new Color(0.5f, 0.28f, 0.28f), new Color(0.4f, 0.06f, 0.05f), Mathf.Clamp01(k - 1));
        foreach (var m in _mats) if (m) m.SetColor("_BaseColor", c);
    }
}
