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
        mesh.subMeshCount = subs.Length;
        for (var s = 0; s < subs.Length; s++) mesh.SetTriangles(subs[s], s);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        Object.DontDestroyOnLoad(mesh);
        d0.Mesh = mesh;
        return _d = d0;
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

    // Skin from the cannibal skin shader, fur from the game's alpha-tested fur suit, eyes glowing red.
    public static Material[] Materials(Material skin, Material fur, Material eye)
    {
        if (_mats != null && _mats.All(m => m)) return _mats;
        var s = new Material(skin) { name = "Bigfoot_Skin" };
        s.SetTexture("_BaseColorMap", Tex("bf_skin.jpg"));
        if (s.HasProperty("_NormalMap")) s.SetTexture("_NormalMap", null);
        if (s.HasProperty("_MaskMap")) s.SetTexture("_MaskMap", null);
        s.SetColor("_BaseColor", Color.white);
        var h = new Material(fur) { name = "Bigfoot_Fur" };
        h.SetTexture("_BaseColorMap", Tex("bf_strands.png"));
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
        // Matte, dry fur and skin.
        foreach (var m in new[] { s, h })
        {
            m.DisableKeyword("_MASKMAP");
            m.DisableKeyword("_NORMALMAP");
            m.DisableKeyword("_NORMALMAP_TANGENT_SPACE");
            foreach (var n in new[] { "_Smoothness", "Smoothness", "_DirtSmoothness" }) if (m.HasProperty(n)) m.SetFloat(n, 0.08f);
            if (m.HasProperty("_EnableDirt")) m.SetFloat("_EnableDirt", 0);
            if (m.HasProperty("_SmoothnessRemapMin")) m.SetFloat("_SmoothnessRemapMin", 0);
            if (m.HasProperty("_SmoothnessRemapMax")) m.SetFloat("_SmoothnessRemapMax", 0.1f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0);
            if (m.HasProperty("_SpecularColor")) m.SetColor("_SpecularColor", new Color(0.04f, 0.04f, 0.04f));
        }
        foreach (var m in new[] { s, h, e }) Object.DontDestroyOnLoad(m);
        return _mats = new[] { s, e, h };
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
        Smr.updateWhenOffscreen = true;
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
            _glow.SetColor("_UnlitColor", new Color(9f, 0.35f, 0.12f, 1f));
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

    // Root bones are kept in place: the body is moved by the game, never by the clip.
    static bool InPlace(string bone) => bone == "Root";

    public void Tick(float dt)
    {
        if (_cur == null) return;
        _t += dt * Speed;
        _prevT += dt * Speed;
        _blend = Mathf.Min(1, _blend + dt / _blendSecs);
        var a = Wrap(_cur, _t, _loop);
        var b = _prev != null ? Wrap(_prev, _prevT, _prevLoop) : 0;
        for (var i = 0; i < Bones.Length; i++)
        {
            Sample(_cur, a, i, out var p, out var q);
            if (_blend < 1 && _prev != null)
            {
                Sample(_prev, b, i, out var pp, out var pq);
                p = Vector3.Lerp(pp, p, _blend);
                q = Quaternion.Slerp(pq, q, _blend);
            }
            if (InPlace(_data.Names[i])) p = _data.RestP[i];
            Bones[i].localPosition = p;
            Bones[i].localRotation = q;
        }
    }

    public void Destroy()
    {
        if (Root) Object.Destroy(Root);
    }
}
