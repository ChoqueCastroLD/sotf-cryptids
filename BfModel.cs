using SonsSdk;
using Sons.Items.Core;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Cryptids;

// The Bigfoot model: its own skinned mesh and skeleton, and its own clips played by a small sampler
// (no Animator: the clips are baked per frame into local bone poses, blended on change).
// Model: "Bigfoot" (https://skfb.ly/pDDtp) by Game-animal ripper, CC BY-NC 4.0.
public class BfModel
{
    public class Clip
    {
        public string Name;
        public int Frames;
        public float Fps;
        public Vector3[] P;
        public Quaternion[] Q;
        public float Length => Frames / Fps;
    }

    class Data
    {
        public Mesh Mesh;
        public string[] Names;
        public int[] Parent;
        public Vector3[] RestP;
        public Quaternion[] RestQ;
        public Dictionary<string, Clip> Clips = new();
        // Per submesh: skin (0), eyes (1) or fur (2); the body region it covers; fur caked with mud.
        public int[] Kind, Region;
        public bool[] Mud;
    }

    static Data _d;
    public static Func<string, byte[]> Read;

    static Data Load()
    {
        if (_d != null && _d.Mesh) return _d;
        using var gz = new GZipStream(new MemoryStream(Read("bigfoot.bin")), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        ms.Position = 0;
        using var r = new BinaryReader(ms);
        r.ReadBytes(8);
        Vector3 V() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        string S() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
        var n = r.ReadInt32();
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
        var d0 = new Data();
        var nb = r.ReadInt32();
        d0.Names = new string[nb];
        d0.Parent = new int[nb];
        d0.RestP = new Vector3[nb];
        d0.RestQ = new Quaternion[nb];
        var bind = new Matrix4x4[nb];
        for (var i = 0; i < nb; i++)
        {
            d0.Names[i] = S();
            d0.Parent[i] = r.ReadInt32();
            d0.RestP[i] = V();
            d0.RestQ[i] = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            var m = new Matrix4x4();
            m.m00 = r.ReadSingle(); m.m01 = r.ReadSingle(); m.m02 = r.ReadSingle(); m.m03 = r.ReadSingle();
            m.m10 = r.ReadSingle(); m.m11 = r.ReadSingle(); m.m12 = r.ReadSingle(); m.m13 = r.ReadSingle();
            m.m20 = r.ReadSingle(); m.m21 = r.ReadSingle(); m.m22 = r.ReadSingle(); m.m23 = r.ReadSingle();
            m.m30 = r.ReadSingle(); m.m31 = r.ReadSingle(); m.m32 = r.ReadSingle(); m.m33 = r.ReadSingle();
            bind[i] = m;
        }
        var nc = r.ReadInt32();
        for (var c = 0; c < nc; c++)
        {
            var clip = new Clip { Name = S(), Frames = r.ReadInt32(), Fps = r.ReadSingle() };
            clip.P = new Vector3[clip.Frames * nb];
            clip.Q = new Quaternion[clip.Frames * nb];
            for (var i = 0; i < clip.P.Length; i++)
            {
                clip.P[i] = V();
                clip.Q[i] = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            d0.Clips[clip.Name] = clip;
        }
        var mesh = new Mesh { name = "Bigfoot", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = v;
        mesh.normals = nn;
        mesh.uv = uv;
        mesh.boneWeights = bw;
        mesh.bindposes = bind;
        subs = Split(v, subs, d0);
        mesh.subMeshCount = subs.Length;
        for (var s = 0; s < subs.Length; s++) mesh.SetTriangles(subs[s], s);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        Object.DontDestroyOnLoad(mesh);
        d0.Mesh = mesh;
        return _d = d0;
    }

    public const int Regions = 8;

    // Skin and fur are cut into body regions (so each can bleed on its own), and the fur below the knees
    // into its own pieces (caked with mud). The eyes stay submesh 1.
    static int[][] Split(Vector3[] v, int[][] subs, Data d)
    {
        float lo = v.Min(x => x.y), hi = v.Max(x => x.y);
        Vector3 C(int[] t, int i) => (v[t[i]] + v[t[i + 1]] + v[t[i + 2]]) / 3;
        // The regions: k-means over the skin and fur triangles, seeded the same on every machine.
        var pts = new List<Vector3>();
        foreach (var sm in new[] { 0, 2 }) for (var i = 0; i < subs[sm].Length; i += 3) pts.Add(C(subs[sm], i));
        var cen = Enumerable.Range(0, Regions).Select(k => pts[(int)((k + 0.5f) / Regions * pts.Count)]).ToArray();
        int Near(Vector3 p)
        {
            var best = 0; var bd = float.MaxValue;
            for (var k = 0; k < Regions; k++) { var dd = (p - cen[k]).sqrMagnitude; if (dd < bd) { bd = dd; best = k; } }
            return best;
        }
        for (var it = 0; it < 8; it++)
        {
            var sum = new Vector3[Regions]; var n = new int[Regions];
            foreach (var p in pts) { var k = Near(p); sum[k] += p; n[k]++; }
            for (var k = 0; k < Regions; k++) if (n[k] > 0) cen[k] = sum[k] / n[k];
        }
        var parts = new Dictionary<(int kind, int region, bool mud), List<int>>();
        foreach (var sm in new[] { 0, 2 })
            for (var i = 0; i < subs[sm].Length; i += 3)
            {
                var c = C(subs[sm], i);
                var key = (sm, Near(c), sm == 2 && (c.y - lo) / (hi - lo) < 0.27f);
                if (!parts.TryGetValue(key, out var l)) parts[key] = l = new List<int>();
                l.Add(subs[sm][i]); l.Add(subs[sm][i + 1]); l.Add(subs[sm][i + 2]);
            }
        var keys = parts.Keys.OrderBy(k => k.kind).ThenBy(k => k.region).ThenBy(k => k.mud).ToList();
        // Eyes at 1, as before.
        var order = new List<(int kind, int region, bool mud)> { keys[0], (1, -1, false) };
        order.AddRange(keys.Skip(1));
        d.Kind = order.Select(k => k.kind).ToArray();
        d.Region = order.Select(k => k.region).ToArray();
        d.Mud = order.Select(k => k.mud).ToArray();
        return order.Select(k => k.kind == 1 ? subs[1] : parts[k].ToArray()).ToArray();
    }

    static readonly Dictionary<string, Texture2D> Texs = new();
    static Texture2D Tex(string file)
    {
        if (Texs.TryGetValue(file, out var t) && t) return t;
        t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Bigfoot_" + file };
        ImageConversion.LoadImage(t, Read(file), false);
        t.wrapMode = TextureWrapMode.Clamp;
        t.Apply(true, true);
        Object.DontDestroyOnLoad(t);
        return Texs[file] = t;
    }

    static Material[] _mats;
    // Skin by blood level; fur by mud and blood level.
    static Texture2D[] _skinTex;
    static Texture2D[,] _furTex;

    // Wounds: each heavy loss of health opens one more. They fall on the regions in a fixed order, two per region,
    // so a dying Bigfoot is soaked. Same order on every machine.
    public const int Wounds = Regions * 2;
    static readonly int[] WoundOrder = { 3, 6, 1, 4, 7, 0, 5, 2 };
    static int _wounds;
    public static int WoundCount => _wounds;

    public static void Bleed(int wounds)
    {
        wounds = Mathf.Clamp(wounds, 0, Wounds);
        if (wounds == _wounds) return;
        _wounds = wounds;
        if (_mats != null && _mats.All(m => m) && _d != null) Dress();
    }

    static int Level(int region)
    {
        if (region < 0) return 0;
        var slot = Array.IndexOf(WoundOrder, region);
        return (_wounds > slot ? 1 : 0) + (_wounds > slot + Regions ? 1 : 0);
    }

    static void Dress()
    {
        for (var i = 0; i < _mats.Length; i++)
        {
            var kind = _d.Kind[i];
            if (kind == 1) continue;
            var lv = Level(_d.Region[i]);
            var m = _mats[i];
            m.SetTexture("_BaseColorMap", kind == 0 ? _skinTex[lv] : _furTex[_d.Mud[i] ? 1 : 0, lv]);
            // Fresh blood is wet.
            var wet = lv == 0 ? 0.08f : lv == 1 ? 0.3f : 0.45f;
            foreach (var n in new[] { "_Smoothness", "Smoothness" }) if (m.HasProperty(n)) m.SetFloat(n, wet);
            if (m.HasProperty("_SmoothnessRemapMax")) m.SetFloat("_SmoothnessRemapMax", Mathf.Max(0.1f, wet));
        }
    }

    // Skin, fur and eyes: one material per part of the mesh, all made from the three bases.
    public static Material[] Materials(Material skin, Material fur, Material eye)
    {
        if (_mats != null && _mats.All(m => m)) return _mats;
        var d = Load();
        var (s, h, e) = Bases(skin, fur, eye);
        _mats = d.Kind.Select((k, i) => k == 1 ? e : Keep(new Material(k == 0 ? s : h) { name = $"Bigfoot_{(k == 0 ? "Skin" : "Fur")}_{d.Region[i]}{(d.Mud[i] ? "_Mud" : "")}" })).ToArray();
        Dress();
        return _mats;
    }

    static Material Keep(Material m) { Object.DontDestroyOnLoad(m); return m; }

    static (Material, Material, Material) Bases(Material skin, Material fur, Material eye)
    {
        var s = new Material(skin) { name = "Bigfoot_Skin" };
        if (s.HasProperty("_NormalMap")) s.SetTexture("_NormalMap", null);
        if (s.HasProperty("_MaskMap")) s.SetTexture("_MaskMap", null);
        s.SetColor("_BaseColor", Color.white);
        var h = new Material(fur) { name = "Bigfoot_Fur" };
        if (h.HasProperty("_NormalMap")) h.SetTexture("_NormalMap", null);
        if (h.HasProperty("_MaskMap")) h.SetTexture("_MaskMap", null);
        h.SetColor("_BaseColor", Color.white);
        if (h.HasProperty("_AlphaCutoff")) h.SetFloat("_AlphaCutoff", 0.35f);
        if (h.HasProperty("_Tiling")) h.SetVector("_Tiling", new Vector4(1, 1, 0, 0));
        // Cards are seen from both sides.
        h.EnableKeyword("_DOUBLESIDED_ON");
        foreach (var p in new[] { "_DoubleSidedEnable" }) if (h.HasProperty(p)) h.SetFloat(p, 1);
        foreach (var p in new[] { "_CullMode", "_CullModeForward" }) if (h.HasProperty(p)) h.SetFloat(p, 0);
        var e = new Material(eye) { name = "Bigfoot_Eye" };
        if (e.HasProperty("_BaseColorMap")) e.SetTexture("_BaseColorMap", Tex("bf_eye.jpg"));
        e.SetColor("_BaseColor", new Color(1, 0.15f, 0.08f));
        if (e.HasProperty("_EmissiveColor")) { e.EnableKeyword("_EMISSIVE_COLOR"); e.SetColor("_EmissiveColor", new Color(1, 0.05f, 0.02f) * 300f); }
        // Matte, dry fur and skin. The game's own blood and dirt layers stay off: this mesh has none of their masks.
        foreach (var m in new[] { s, h })
        {
            m.DisableKeyword("_MASKMAP");
            m.DisableKeyword("_NORMALMAP");
            m.DisableKeyword("_NORMALMAP_TANGENT_SPACE");
            foreach (var n in new[] { "_Smoothness", "Smoothness", "_DirtSmoothness" }) if (m.HasProperty(n)) m.SetFloat(n, 0.08f);
            if (m.HasProperty("_EnableDirt")) m.SetFloat("_EnableDirt", 0);
            if (m.HasProperty("_BloodVisibility")) m.SetFloat("_BloodVisibility", 0);
            if (m.HasProperty("_SmoothnessRemapMin")) m.SetFloat("_SmoothnessRemapMin", 0);
            if (m.HasProperty("_SmoothnessRemapMax")) m.SetFloat("_SmoothnessRemapMax", 0.1f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0);
            if (m.HasProperty("_SpecularColor")) m.SetColor("_SpecularColor", new Color(0.04f, 0.04f, 0.04f));
        }
        foreach (var m in new[] { s, h, e }) Keep(m);
        if (_skinTex == null || !_skinTex.All(t => t) || !_furTex.Cast<Texture2D>().All(t => t))
        {
            _skinTex = new Texture2D[3];
            _furTex = new Texture2D[2, 3];
            for (var lv = 0; lv < 3; lv++)
            {
                _skinTex[lv] = Paint("bf_skin.jpg", false, lv);
                for (var mud = 0; mud < 2; mud++) _furTex[mud, lv] = Paint("bf_strands.png", mud == 1, lv);
            }
        }
        return (s, h, e);
    }

    // A texture muddied and bloodied in patches: made once per session, the first time he is seen.
    static Texture2D Paint(string file, bool mud, int blood)
    {
        if (!mud && blood == 0) return Tex(file);
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = $"Bigfoot_{file}_{(mud ? "mud" : "")}{blood}" };
        ImageConversion.LoadImage(t, Read(file), false);
        var px = t.GetPixels32();
        int w = t.width, hgt = t.height;
        var noise = Noise();
        // Blood covers more at the second level.
        var cut = blood == 1 ? 0.58f : 0.36f;
        for (var y = 0; y < hgt; y++)
        for (var x = 0; x < w; x++)
        {
            var i = y * w + x;
            var c = px[i];
            float r = c.r / 255f, g = c.g / 255f, b = c.b / 255f;
            var lum = (r + g + b) / 3;
            float u = (float)x / w, v = (float)y / hgt;
            if (mud)
            {
                var m = 0.45f + 0.4f * Sample(noise, u * 3, v * 3);
                r = Mathf.Lerp(r, 0.2f + lum * 0.4f, m); g = Mathf.Lerp(g, 0.15f + lum * 0.33f, m); b = Mathf.Lerp(b, 0.1f + lum * 0.25f, m);
            }
            if (blood > 0)
            {
                var n = Sample(noise, u * 5 + 0.37f, v * 5 + 0.61f) * 0.75f + Sample(noise, u * 19, v * 19) * 0.25f;
                var a = Mathf.Clamp01((n - cut) / 0.1f) * (blood == 1 ? 0.8f : 0.92f);
                r = Mathf.Lerp(r, 0.16f + lum * 0.55f, a); g = Mathf.Lerp(g, 0.01f + lum * 0.05f, a); b = Mathf.Lerp(b, 0.01f + lum * 0.04f, a);
            }
            px[i] = new Color32((byte)(r * 255), (byte)(g * 255), (byte)(b * 255), c.a);
        }
        t.SetPixels32(px);
        t.wrapMode = TextureWrapMode.Clamp;
        t.Apply(true, true);
        Object.DontDestroyOnLoad(t);
        return t;
    }

    static float[] _noise;
    const int NoiseSize = 128;

    // Tileable value noise, two octaves.
    static float[] Noise()
    {
        if (_noise != null) return _noise;
        var rnd = new System.Random(52);
        float[] Grid(int n) { var a = new float[n * n]; for (var i = 0; i < a.Length; i++) a[i] = (float)rnd.NextDouble(); return a; }
        var g1 = Grid(8); var g2 = Grid(32);
        float Smooth(float[] g, int n, float u, float v)
        {
            u *= n; v *= n;
            int x0 = (int)u % n, y0 = (int)v % n, x1 = (x0 + 1) % n, y1 = (y0 + 1) % n;
            float fx = u - (int)u, fy = v - (int)v;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            return Mathf.Lerp(Mathf.Lerp(g[y0 * n + x0], g[y0 * n + x1], fx), Mathf.Lerp(g[y1 * n + x0], g[y1 * n + x1], fx), fy);
        }
        _noise = new float[NoiseSize * NoiseSize];
        for (var y = 0; y < NoiseSize; y++)
        for (var x = 0; x < NoiseSize; x++)
            _noise[y * NoiseSize + x] = Smooth(g1, 8, (float)x / NoiseSize, (float)y / NoiseSize) * 0.65f + Smooth(g2, 32, (float)x / NoiseSize, (float)y / NoiseSize) * 0.35f;
        return _noise;
    }

    static float Sample(float[] n, float u, float v)
    {
        u = (u % 1 + 1) % 1 * NoiseSize; v = (v % 1 + 1) % 1 * NoiseSize;
        int x0 = (int)u % NoiseSize, y0 = (int)v % NoiseSize, x1 = (x0 + 1) % NoiseSize, y1 = (y0 + 1) % NoiseSize;
        float fx = u - (int)u, fy = v - (int)v;
        return Mathf.Lerp(Mathf.Lerp(n[y0 * NoiseSize + x0], n[y0 * NoiseSize + x1], fx), Mathf.Lerp(n[y1 * NoiseSize + x0], n[y1 * NoiseSize + x1], fx), fy);
    }

    public readonly GameObject Root;
    public readonly Transform[] Bones;
    public readonly SkinnedMeshRenderer Smr;
    readonly Data _data;
    readonly Dictionary<string, int> _idx = new();
    Clip _cur, _prev;
    float _t, _prevT, _blend = 1, _blendSecs = 0.2f;
    bool _loop = true, _prevLoop = true;
    public float Speed = 1;

    public BfModel(Material skin, Material fur, Material eye, float height)
    {
        _data = Load();
        Root = new GameObject("Bigfoot");
        var nb = _data.Names.Length;
        Bones = new Transform[nb];
        for (var i = 0; i < nb; i++)
        {
            Bones[i] = new GameObject(_data.Names[i]).transform;
            _idx[_data.Names[i]] = i;
        }
        for (var i = 0; i < nb; i++)
        {
            Bones[i].SetParent(_data.Parent[i] < 0 ? Root.transform : Bones[_data.Parent[i]], false);
            Bones[i].localPosition = _data.RestP[i];
            Bones[i].localRotation = _data.RestQ[i];
        }
        var mg = new GameObject("BigfootMesh");
        mg.transform.SetParent(Root.transform, false);
        Smr = mg.AddComponent<SkinnedMeshRenderer>();
        Smr.sharedMesh = _data.Mesh;
        Smr.bones = Bones;
        Smr.rootBone = Bone("Hips") ?? Bones[0];
        Smr.sharedMaterials = Materials(skin, fur, eye);
        // Skinned only when some camera sees him: fixed bounds around the hips, roomy enough for a leap or a sprawl.
        Smr.updateWhenOffscreen = false;
        Smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 4.2f);
        Smr.skinnedMotionVectors = false;
        // The model stands 2.45 m in its rest pose.
        Root.transform.localScale = Vector3.one * (height / 2.45f);
        try { Glow(); } catch (Exception e) { Core.Err(e); }
    }

    static Material _glow;

    // The lit eye shader cannot glow on its own: each eyeball gets a burning red ball over it, riding the head.
    void Glow()
    {
        var head = Bone("Head");
        if (!head || _data.Mesh.subMeshCount < 2) return;
        if (!_glow)
        {
            var line = ItemDatabaseManager.ItemById(474)?._heldPrefab?.GetComponent<Sons.Weapon.RangedWeapon>()?._trajectoryPathPrefab?.GetComponent<LineRenderer>();
            if (!line) return;
            _glow = new Material(line.sharedMaterial) { name = "Bigfoot_EyeGlow" };
            _glow.SetTexture("_UnlitColorMap", Texture2D.whiteTexture);
            // Kept low: a bright HDR red blooms and tonemaps toward pink.
            _glow.SetColor("_UnlitColor", new Color(2.4f, 0f, 0f, 1f));
            Object.DontDestroyOnLoad(_glow);
        }
        // The eyeballs in head space, through the head's bind pose: left of the midline and right of it.
        var bind = _data.Mesh.bindposes[_idx["Head"]];
        var verts = _data.Mesh.vertices;
        var tris = _data.Mesh.GetTriangles(1);
        foreach (var side in new[] { -1, 1 })
        {
            var pts = tris.Distinct().Select(i => verts[i]).Where(v => Mathf.Sign(v.x) == side).ToList();
            if (pts.Count == 0) continue;
            var b = new Bounds(pts[0], Vector3.zero);
            foreach (var v in pts) b.Encapsulate(v);
            var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(g.GetComponent<Collider>());
            g.name = "BigfootEyeGlow";
            g.transform.SetParent(head, false);
            g.transform.localPosition = bind.MultiplyPoint3x4(b.center);
            g.transform.localScale = Vector3.one * b.size.magnitude / 1.9f / head.lossyScale.x * Root.transform.lossyScale.x;
            g.GetComponent<MeshRenderer>().sharedMaterial = _glow;
            g.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    public Transform Bone(string name) => _idx.TryGetValue(name, out var i) ? Bones[i] : null;
    public bool Has(string clip) => _data.Clips.ContainsKey(clip);
    public string Current => _cur?.Name;
    public float Time01 => _cur == null ? 0 : _t / _cur.Length;
    public float ClipLength(string clip) => _data.Clips.TryGetValue(clip, out var c) ? c.Length : 0;
    public bool Done => _cur != null && !_loop && _t >= _cur.Length;

    public void Play(string clip, bool loop, float blend = 0.2f, bool restart = false)
    {
        if (!_data.Clips.TryGetValue(clip, out var c)) return;
        if (c == _cur && !restart) { _loop = loop; return; }
        _prev = _cur;
        _prevT = _t;
        _prevLoop = _loop;
        _cur = c;
        _t = 0;
        _loop = loop;
        _blend = _prev == null ? 1 : 0;
        _blendSecs = Mathf.Max(0.01f, blend);
    }

    static float Wrap(Clip c, float t, bool loop) => loop ? Mathf.Repeat(t, c.Length) : Mathf.Min(t, c.Length - 0.0001f);

    void Sample(Clip c, float t, int b, out Vector3 p, out Quaternion q)
    {
        var nb = Bones.Length;
        var f = t * c.Fps;
        var f0 = Mathf.Clamp((int)f, 0, c.Frames - 1);
        var f1 = Mathf.Min(f0 + 1, c.Frames - 1);
        var k = Mathf.Clamp01(f - f0);
        p = Vector3.Lerp(c.P[f0 * nb + b], c.P[f1 * nb + b], k);
        q = Quaternion.Slerp(c.Q[f0 * nb + b], c.Q[f1 * nb + b], k);
    }

    int _root = -2;

    // A still pose laid over one bone and everything below it (a holding arm, a flinch), at a weight.
    public class Layer
    {
        public Clip Pose;
        public bool[] Mask;
        public float Weight;
    }

    public readonly List<Layer> Layers = new();

    public Layer AddLayer(string clip, string bone)
    {
        if (!_data.Clips.TryGetValue(clip, out var c) || !_idx.TryGetValue(bone, out var root)) return null;
        var mask = new bool[Bones.Length];
        for (var i = 0; i < mask.Length; i++)
            for (var j = i; j >= 0; j = _data.Parent[j])
                if (j == root) { mask[i] = true; break; }
        var l = new Layer { Pose = c, Mask = mask };
        Layers.Add(l);
        return l;
    }

    public void Tick(float dt)
    {
        if (_cur == null) return;
        _t += dt * Speed;
        _prevT += dt * Speed;
        _blend = Mathf.Min(1, _blend + dt / _blendSecs);
        var a = Wrap(_cur, _t, _loop);
        var b = _prev != null ? Wrap(_prev, _prevT, _prevLoop) : 0;
        var layers = false;
        foreach (var l in Layers) layers |= l.Weight > 0;
        if (_root < -1) _root = _idx.TryGetValue("Root", out var r) ? r : -1;
        for (var i = 0; i < Bones.Length; i++)
        {
            Sample(_cur, a, i, out var p, out var q);
            if (_blend < 1 && _prev != null)
            {
                Sample(_prev, b, i, out var pp, out var pq);
                p = Vector3.Lerp(pp, p, _blend);
                q = Quaternion.Slerp(pq, q, _blend);
            }
            if (layers) foreach (var l in Layers)
            {
                if (l.Weight <= 0 || !l.Mask[i]) continue;
                Sample(l.Pose, 0, i, out var lp, out var lq);
                p = Vector3.Lerp(p, lp, l.Weight);
                q = Quaternion.Slerp(q, lq, l.Weight);
            }
            // Root bones are kept in place: the body is moved by the game, never by the clip.
            if (i == _root) p = _data.RestP[i];
            Bones[i].SetLocalPositionAndRotation(p, q);
        }
    }

    public void Destroy()
    {
        if (Root) Object.Destroy(Root);
    }
}
