using System;
using RedLoader;
using System.Text;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// The Slender Man runs on a cannibal actor: its AI, animations, ragdoll and network entity.
// Everything that makes it look like a cannibal (body, face, clothes, armour, and the systems that
// turn them back on) is switched off, and he wears his own skinned mesh on the same skeleton.
// Every machine builds him locally from the host's state.
public class Slender
{
    public static Slender Local;

    public readonly VailActor A;
    public readonly IntPtr Ptr;
    public readonly Animator An;
    public Transform Hand, HandL, Head, Neck;
    Transform[] _arm, _armL;
    SkinnedMeshRenderer _smr;
    readonly List<GameObject> _parts = new();
    readonly List<Behaviour> _systems = new();
    readonly List<Collider> _cols = new();
    readonly List<Behaviour> _quiet = new();
    readonly List<(Transform t, Vector3 p)> _bones = new();
    readonly List<GameObject> _junk = new();
    Vector3 _scale;
    public bool Visible = true, Lift, LiftL, Slow, Frenzy, IsTree, Beast;
    // Phase change, played on every machine: 1 he goes down, 2 he lies there convulsing.
    public byte Fall;
    float _liftW, _liftLW, _lookW, _grow = 1, _bleed;
    Transform _spine;
    Carry _carry;
    GameObject _tree;

    // About half a metre taller than a scaled-up cannibal.
    public const float Scale = 1.76f;
    public const float FrenzyGrow = 1.28f;
    const float FallGrow = 1.14f;
    const float K = Scale / 1.35f;

    // Wounds the players have dealt, shown on his body: 1 left arm torn off, 2 it grew back longer, 4 left leg torn off, 8 the leg grew back.
    public byte Wounds;
    Transform _armCut, _legCut;
    readonly List<(Transform t, Vector3 p)> _grown = new();

    public bool Alive => A && !A.IsDead() && A.gameObject.activeInHierarchy;
    // While hidden his colliders are off and the body would fall through the world, so he is pinned to where he last stood.
    Vector3 _home;
    bool _homeSet;
    // The body can be gone under him (the world reloaded it): then he is where he was last seen.
    public Vector3 Pos => A && (Visible || !_homeSet) ? A.transform.position : _home;

    public void Place(Vector3 p, Quaternion rot, bool _ = true)
    {
        _home = p;
        _homeSet = true;
        A.SetPositionAndRotation(p, rot, true);
    }
    public Vector3 Chest => A.transform.position + Vector3.up * 2.05f * K;

    Slender(VailActor a)
    {
        A = a;
        Ptr = a.Pointer;
        An = a.GetAnimator();
        Make();
    }

    // One of his copies for the split attack: same body, not the tracked Slender.
    public static Slender Copy(VailActor a) => new(a);

    public void Forget() => Unmake();

    public static Slender Take(VailActor a)
    {
        if (Local != null && Local.Ptr == a.Pointer) return Local;
        Drop();
        return Local = new Slender(a);
    }

    static readonly List<Slender> Corpses = new();

    public static void Drop()
    {
        if (Local is { A: var a } l && a && a.IsDead() && a.gameObject.activeInHierarchy) Corpses.Add(l);
        else Local?.Unmake();
        Local = null;
    }

    // A dead Slender keeps his looks until the game takes the body away, then the pooled actor is put back as it was.
    public static void Sweep(bool all)
    {
        for (var i = Corpses.Count - 1; i >= 0; i--)
            if (all || !Corpses[i].A || !Corpses[i].A.gameObject.activeInHierarchy) { Corpses[i].Unmake(); Corpses.RemoveAt(i); }
    }

    static readonly HashSet<string> Systems = new() { "VailActorLods", "VailActorVariations", "NpcArmourSystem", "DismembermentController", "GibSystem" };

    // Anything the cannibal body still draws besides our mesh (held bones, weapons, props, its death ragdoll) stays off.
    readonly Cloak _cloak = new();
    float _nextForeign;
    void HideForeign() => _cloak.Hide(A, null, _smr);

    void Make()
    {
        var smrs = A.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var body = smrs.Where(x => x.sharedMesh && x.sharedMesh.name.Contains("Athletic_native")).OrderByDescending(x => x.sharedMesh.vertexCount).First();
        var mesh = Assets.Mesh();
        var mats = Assets.Materials(body.sharedMaterials[0], smrs.SelectMany(x => x.sharedMaterials).First(m => m && m.shader.name.Contains("Lit BloodReveal")));
        foreach (var b in A.GetComponentsInChildren<Behaviour>(true))
            if (b.enabled && Systems.Contains(b.GetIl2CppType().Name)) { b.enabled = false; _systems.Add(b); }
        foreach (var r in smrs)
            if (r.gameObject.activeSelf && r.transform.childCount == 0) { r.gameObject.SetActive(false); _parts.Add(r.gameObject); }
        HideForeign();
        foreach (var b in body.bones)
            if (Assets.Factors.TryGetValue(b.name, out var f)) { _bones.Add((b, b.localPosition)); b.localPosition *= f; }
        var go = new GameObject("SlenderBody");
        go.transform.SetParent(body.transform.parent, false);
        go.transform.localPosition = body.transform.localPosition;
        go.transform.localRotation = body.transform.localRotation;
        go.transform.localScale = body.transform.localScale;
        go.layer = body.gameObject.layer;
        _smr = go.AddComponent<SkinnedMeshRenderer>();
        _smr.sharedMesh = mesh;
        _smr.bones = body.bones;
        _smr.rootBone = body.rootBone;
        _smr.sharedMaterials = mats;
        _smr.updateWhenOffscreen = true;
        foreach (var c in A.GetComponentsInChildren<Collider>(true)) if (c.enabled) _cols.Add(c);
        foreach (var h in A.GetComponentsInChildren<FMOD.FMOD_AnimationEventHandler>(true)) if (h.enabled) { h.enabled = false; _quiet.Add(h); }
        _scale = A.transform.localScale;
        A.transform.localScale = Vector3.one * Scale;
        An.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var bones = A.GetComponentsInChildren<Transform>(true);
        Transform Bone(string n) => bones.FirstOrDefault(t => t.name == n && !t.GetComponent<Rigidbody>()) ?? bones.FirstOrDefault(t => t.name == n);
        Hand = Bone("C1:R_hand00_SC");
        HandL = Bone("C1:L_hand00_SC") ?? Hand;
        Head = Bone("C1:C_head0_SC");
        Neck = Bone("C1:C_neck0_SC");
        _arm = new[] { Bone("C1:R_arm0_SC"), Bone("C1:R_arm1_SC"), Bone("C1:R_arm2_SC") };
        _armL = new[] { Bone("C1:L_arm0_SC"), Bone("C1:L_arm1_SC"), Bone("C1:L_arm2_SC") };
        _armCut = _armL[1];
        _legCut = Bone("C1:L_leg1_SC");
        _spine = Neck ? Neck.parent : null;
        Tint(true);
    }

    void Unmake()
    {
        Core.Held.Remove(Ptr);
        Release();
        SetTree(false);
        foreach (var j in _junk) if (j) Object.Destroy(j);
        if (!A) return;
        foreach (var (t, p) in _grown) if (t) t.localPosition = p;
        foreach (var (t, p) in _bones) if (t) t.localPosition = p;
        if (_armCut) _armCut.localScale = Vector3.one;
        if (_legCut) _legCut.localScale = Vector3.one;
        // Hidden again first: putting the parts back must not show them while the body is still out there.
        HideForeign();
        foreach (var g in _parts) if (g) g.SetActive(true);
        foreach (var b in _systems) if (b) b.enabled = true;
        foreach (var h in _quiet) if (h) h.enabled = true;
        if (!A.IsDead()) foreach (var c in _cols) if (c) c.enabled = true;
        if (_smr) Object.Destroy(_smr.gameObject);
        A.transform.localScale = _scale;
        // The body stays hidden until the game takes it away (it pools bodies for later cannibals).
        _cloak.Release();
        An.speed = 1;
        // Copies share his materials: only the real one decides how bloodied they look.
        if (this == Local || Local == null) Assets.Bleed(0);
    }

    public void Show(bool v)
    {
        if (Visible == v) return;
        if (!v && A) { _home = A.transform.position; _homeSet = true; var ty = Core.TerrainY(_home); if (_home.y < ty - 3) _home.y = ty; }
        Visible = v;
        if (_smr) _smr.enabled = v;
        HideForeign();
        if (A && !A.IsDead()) foreach (var c in _cols) if (c) c.enabled = v;
        if (!v) Release();
    }

    // By day he stands as a dead gray tree where he was. Nothing can hurt it.
    public void SetTree(bool on)
    {
        if (IsTree == on && (!on || _tree)) return;
        IsTree = on;
        if (!on)
        {
            if (_tree) Object.Destroy(_tree);
            _tree = null;
            return;
        }
        if (!A) return;
        var p = Pos;
        p.y = Core.TerrainY(p) - 0.15f;
        _tree = Props.Oak(p, Quaternion.Euler(0, Random.Range(0f, 360f), 0), 1.05f, null, true);
    }

    public GameObject TreeObject => _tree;

    // Pose from the host's snapshot on the other machines.
    public void Mirror(byte flags, byte wounds)
    {
        Show((flags & 1) != 0);
        Lift = (flags & 2) != 0;
        Slow = (flags & 4) != 0;
        LiftL = (flags & 16) != 0;
        var frenzy = (flags & 32) != 0;
        if (frenzy != Frenzy) { Frenzy = frenzy; Tint(); }
        Beast = (flags & 128) != 0;
        SetTree((flags & 64) != 0);
        Wound(wounds, !_mirrored);
        _mirrored = true;
    }
    bool _mirrored;

    public byte Flags => (byte)((Visible ? 1 : 0) | (Lift ? 2 : 0) | (Slow ? 4 : 0) | (LiftL ? 16 : 0) | (Frenzy ? 32 : 0) | (IsTree ? 64 : 0) | (Beast ? 128 : 0));

    // Catches the body up with the wounds it should show. Newly torn limbs fall off as pieces.
    // A freshly built body (reload, respawn, late join) takes its old wounds silently: no limb drops again, no regrow replays.
    public void Wound(byte w, bool silent = false)
    {
        if (w == Wounds || !A) return;
        var add = (byte)(w & ~Wounds);
        Wounds = w;
        if (silent)
        {
            if ((add & 2) != 0 && _armCut)
            {
                _grown.Clear();
                foreach (var t in new[] { _armL[1], _armL[2], HandL })
                    if (t && t != Hand) _grown.Add((t, t.localPosition));
            }
            Tint(true);
            return;
        }
        if ((add & 1) != 0 && _armCut) Tear(_armCut);
        if ((add & 2) != 0 && _armCut)
        {
            // It does not just appear: it pushes out of the stump over a few seconds, then stretches longer.
            _grown.Clear();
            foreach (var t in new[] { _armL[1], _armL[2], HandL })
                if (t && t != Hand) _grown.Add((t, t.localPosition));
            _armGrow = 0.001f;
        }
        if ((add & 4) != 0 && _legCut) Tear(_legCut);
        if ((add & 8) != 0 && _legCut) _legGrow = 0.001f;
        Tint();
    }

    // Redder with every wound; from phase 2 on he is drenched. The colour seeps in rather than switching.
    float BleedTarget => ((Wounds & 1) != 0 ? 0.35f : 0) + ((Wounds & 4) != 0 ? 0.4f : 0) + (Frenzy ? 1.25f : Fall != 0 ? 0.8f : 0);
    public void Tint(bool now = false)
    {
        if (!now) return;
        _bleed = BleedTarget;
        if (this == Local || Local == null) Assets.Bleed(_bleed);
    }

    // Cuts the part of his mesh that hangs from this bone into its own piece, which drops to the ground.
    readonly HashSet<IntPtr> _torn = new();
    void Tear(Transform bone)
    {
        if (!_torn.Add(bone.Pointer)) return;
        try
        {
            var idx = new HashSet<int>();
            var bs = _smr.bones;
            for (var i = 0; i < bs.Length; i++) if (bs[i] && bs[i].IsChildOf(bone)) idx.Add(i);
            var baked = new Mesh();
            _smr.BakeMesh(baked, true);
            var src = _smr.sharedMesh;
            var bw = src.boneWeights;
            var verts = baked.vertices;
            var norms = baked.normals;
            var uvs = src.uv;
            var keep = new bool[bw.Length];
            for (var i = 0; i < bw.Length; i++) keep[i] = idx.Contains(bw[i].boneIndex0) && bw[i].weight0 >= 0.5f;
            var map = new Dictionary<int, int>();
            var nv = new List<Vector3>();
            var nn = new List<Vector3>();
            var nu = new List<Vector2>();
            var subs = new List<int[]>();
            var mats = new List<Material>();
            var all = _smr.sharedMaterials;
            for (var s = 0; s < src.subMeshCount; s++)
            {
                var tris = src.GetTriangles(s);
                var outT = new List<int>();
                for (var t = 0; t < tris.Length; t += 3)
                {
                    if (!keep[tris[t]] || !keep[tris[t + 1]] || !keep[tris[t + 2]]) continue;
                    for (var k = 0; k < 3; k++)
                    {
                        var v = tris[t + k];
                        if (!map.TryGetValue(v, out var ni)) { ni = map[v] = nv.Count; nv.Add(verts[v]); nn.Add(norms[v]); nu.Add(uvs[v]); }
                        outT.Add(ni);
                    }
                }
                if (outT.Count == 0) continue;
                subs.Add(outT.ToArray());
                mats.Add(all[Mathf.Min(s, all.Length - 1)]);
            }
            Object.Destroy(baked);
            bone.localScale = Vector3.zero;
            if (nv.Count < 3) return;
            var center = Vector3.zero;
            foreach (var v in nv) center += v;
            center /= nv.Count;
            for (var i = 0; i < nv.Count; i++) nv[i] -= center;
            var m = new Mesh { name = "SlenderLimb" };
            m.vertices = nv.ToArray();
            m.normals = nn.ToArray();
            m.uv = nu.ToArray();
            m.subMeshCount = subs.Count;
            for (var i = 0; i < subs.Count; i++) m.SetTriangles(subs[i], i);
            m.RecalculateBounds();
            var go = new GameObject("SlenderLimb");
            Object.DontDestroyOnLoad(go);
            go.transform.SetPositionAndRotation(_smr.transform.TransformPoint(center), _smr.transform.rotation);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            var box = go.AddComponent<BoxCollider>();
            box.size = Vector3.Max(m.bounds.size, Vector3.one * 0.08f);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 6;
            rb.AddForce((Random.onUnitSphere + Vector3.up) * 2.5f, ForceMode.VelocityChange);
            rb.AddTorque(Random.onUnitSphere * 6, ForceMode.VelocityChange);
            _junk.Add(go);
            Object.Destroy(go, 600);
        }
        catch (Exception e)
        {
            Core.Err(e);
            bone.localScale = Vector3.zero;
        }
    }

    bool ArmL => (Wounds & 1) == 0 || (Wounds & 2) != 0;
    float _armGrow = 1, _legGrow = 1;
    const float GrowSecs = 2.6f;

    // Regrowth: the limb swells out of the stump with a wet shudder, overshooting a little before it settles.
    static Vector3 Swell(float k) => Vector3.one * (k < 1 ? Mathf.Clamp01(k * 1.15f) * (1 + Mathf.Sin(k * 40) * 0.06f * (1 - k)) : 1);

    public void Late()
    {
        if (!A) return;
        if (!Visible && _homeSet && (A.transform.position - _home).sqrMagnitude > 0.25f) A.transform.position = _home;
        var alive = !A.IsDead();
        // Beast: no steady rhythm left, every move lurches faster or drags.
        An.speed = !alive ? 1f : Fall == 2 ? 0.4f : Beast ? 1.1f + Mathf.PerlinNoise(Time.time * 1.7f, 9.3f) * 0.9f : Frenzy ? (Lift || LiftL ? 1f : 1.3f) : Slow && !Lift ? 0.4f : 1f;
        var dt = Time.deltaTime;
        var bt = BleedTarget;
        if (_bleed != bt)
        {
            _bleed = Mathf.MoveTowards(_bleed, bt, dt * 0.3f);
            if (this == Local || Local == null) Assets.Bleed(_bleed);
        }
        // The game can re-arm the borrowed cannibal body at any time: sweep its props off once a second.
        if (Time.time >= _nextForeign) { _nextForeign = Time.time + 1; HideForeign(); }
        var growTo = Frenzy ? FrenzyGrow : Fall != 0 ? FallGrow : 1;
        if (_grow != growTo)
        {
            _grow = Mathf.MoveTowards(_grow, growTo, dt * (Fall != 0 ? 0.05f : 0.12f));
            A.transform.localScale = Vector3.one * Scale * _grow;
        }
        if (!ArmL && _armCut) _armCut.localScale = Vector3.zero;
        else if (_armGrow < 1 && _armCut)
        {
            _armGrow = Mathf.Min(1, _armGrow + dt / GrowSecs);
            _armCut.localScale = Swell(_armGrow);
            var len = Mathf.Lerp(1, 1.45f, Mathf.SmoothStep(0, 1, (_armGrow - 0.5f) * 2));
            foreach (var (t, p) in _grown) if (t) t.localPosition = p * len;
        }
        else if ((Wounds & 2) != 0) foreach (var (t, p) in _grown) if (t) t.localPosition = p * 1.45f;
        if ((Wounds & 4) != 0 && (Wounds & 8) == 0 && _legCut) _legCut.localScale = Vector3.zero;
        else if (_legGrow < 1 && _legCut)
        {
            _legGrow = Mathf.Min(1, _legGrow + dt / GrowSecs);
            _legCut.localScale = Swell(_legGrow);
        }
        _liftW = Mathf.MoveTowards(_liftW, Lift && alive ? 1 : 0, dt * 2.5f);
        _liftLW = Mathf.MoveTowards(_liftLW, LiftL && alive && ArmL ? 1 : 0, dt * 2.5f);
        if (_liftW > 0)
        {
            Aim(_arm[0], _arm[1], LiftPoint, _liftW);
            Aim(_arm[1], _arm[2], LiftPoint, _liftW);
        }
        if (_liftLW > 0 && _armL[0] && _armL[1] && _armL[2])
        {
            Aim(_armL[0], _armL[1], LiftPointL, _liftLW);
            Aim(_armL[1], _armL[2], LiftPointL, _liftLW);
        }
        _carry?.Follow(Hand.position);
        if (this == Local && Dread.BeingGrabbed && alive && LocalPlayer.Transform && LocalPlayer.Vitals.GetHealth() > 0)
        {
            var left = Dread.GrabHand == 1;
            var h = left ? HandL : Hand;
            var w = left ? _liftLW : _liftW;
            LocalPlayer.Transform.position = Vector3.Lerp(LocalPlayer.Transform.position, h.position + Vector3.down * 1.75f - A.transform.forward * 0.15f, Mathf.Clamp01(w * 0.6f + 0.2f));
            // Held in the air, the body would keep gaining fall speed and land as if it fell from a cliff.
            Dread.StillBody();
        }
        var cam = LocalPlayer.MainCamTr;
        _lookW = Mathf.MoveTowards(_lookW, alive && Visible && cam && Vector3.Distance(cam.position, Head.position) < 60 ? 1 : 0, dt * 1.5f);
        if (_lookW > 0)
        {
            var f = A.transform.forward;
            var to = (cam.position - Head.position).normalized;
            var d = Vector3.RotateTowards(f, to, 0.8f, 0);
            var tilt = 14f + Mathf.Sin(Time.time * 0.37f) * 7f;
            var q = Quaternion.AngleAxis(tilt, d) * Quaternion.FromToRotation(f, d);
            Head.rotation = Quaternion.Slerp(Quaternion.identity, q, _lookW) * Head.rotation;
        }
        // Charging his gaze: the head cocks to one side and vibrates harder until it lands.
        if (this == Local && alive && Visible && Dread.GazeStart >= 0 && Time.time < Dread.GazeEnd)
        {
            var k = Mathf.Clamp01((Time.time - Dread.GazeStart) / Mathf.Max(0.1f, Dread.GazeEnd - Dread.GazeStart));
            var buzz = new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f)) * (3 + k * 14);
            Head.localRotation *= Quaternion.Euler(buzz + new Vector3(0, 0, 28 * Mathf.SmoothStep(0, 1, k * 3)));
        }
        // On the ground after his fall: the whole body convulses.
        if (Fall == 2 && alive && Visible)
        {
            var t = Time.time * 14f;
            Vector3 N(float o) => new Vector3(Mathf.PerlinNoise(t, o) - 0.5f, Mathf.PerlinNoise(o, t) - 0.5f, Mathf.PerlinNoise(t + o, t - o) - 0.5f);
            if (_spine) _spine.localRotation *= Quaternion.Euler(N(1.3f) * 30f);
            if (_arm[0]) _arm[0].localRotation *= Quaternion.Euler(N(2.9f) * 50f);
            if (_armL[0]) _armL[0].localRotation *= Quaternion.Euler(N(4.1f) * 50f);
            Head.localRotation *= Quaternion.Euler(N(6.7f) * 45f);
        }
        // Beast: the body itself lurches, the spine jerking against every move.
        if (Beast && alive && Visible && _spine)
        {
            var t = Time.time * 5f;
            var j = new Vector3(Mathf.PerlinNoise(t, 8.1f) - 0.5f, Mathf.PerlinNoise(3.3f, t) - 0.5f, Mathf.PerlinNoise(t, t * 0.5f) - 0.5f) * 26f;
            if (Mathf.PerlinNoise(t * 0.3f, 1.7f) > 0.7f) j *= 2f;
            _spine.localRotation *= Quaternion.Euler(j);
        }
        // Frantic: the head snaps and shudders.
        if (Frenzy && alive && Visible)
        {
            var t = Time.time * 9f;
            var j = new Vector3(Mathf.PerlinNoise(t, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, t) - 0.5f, Mathf.PerlinNoise(t, t) - 0.5f) * 38f;
            if (Mathf.PerlinNoise(t * 0.25f, 4.1f) > 0.72f) j *= 2.2f;
            Head.localRotation *= Quaternion.Euler(j);
        }
    }

    public Vector3 LiftPoint => A.transform.position + A.transform.forward * 1.4f * K + A.transform.right * 0.45f + Vector3.up * 2.5f * K;
    public Vector3 LiftPointL => A.transform.position + A.transform.forward * 1.4f * K - A.transform.right * 0.45f + Vector3.up * 2.5f * K;

    static void Aim(Transform bone, Transform tip, Vector3 target, float w)
    {
        var q = Quaternion.FromToRotation(tip.position - bone.position, target - bone.position);
        bone.rotation = Quaternion.Slerp(Quaternion.identity, q, w) * bone.rotation;
    }

    public void Hold(VailActor victim)
    {
        Release();
        _carry = Carry.Attach(victim, Hand.position);
    }

    public VailActor Release()
    {
        var v = _carry?.Victim;
        _carry?.Dispose();
        _carry = null;
        return v;
    }

    public bool Holding => _carry != null;

    // A still copy of how he stands right now, for the visions everyone sees at the same moment.
    public GameObject Phantom(Vector3 at, Quaternion rot)
    {
        if (!_smr || !A) return null;
        var m = new Mesh();
        _smr.BakeMesh(m, true);
        var go = new GameObject("SlenderVision");
        Object.DontDestroyOnLoad(go);
        var turn = rot * Quaternion.Inverse(A.transform.rotation);
        go.transform.SetPositionAndRotation(at + turn * (_smr.transform.position - A.transform.position), turn * _smr.transform.rotation);
        go.AddComponent<MeshFilter>().sharedMesh = m;
        go.AddComponent<MeshRenderer>().sharedMaterials = _smr.sharedMaterials;
        return go;
    }

    // His death, on every machine: the bolt leaves a charred husk in his last pose. It keels over stiff like a felled
    // tree, then crumbles into the ground. The body under him never goes limp (a boss leaves no ragdoll behind):
    // it is hidden at once and the host takes it away.
    public void Crumble()
    {
        if (!A || !_smr) return;
        var feet = A.transform.position;
        var fwd = Core.Flat(A.transform.forward).normalized;
        var husk = Phantom(feet, A.transform.rotation);
        Show(false);
        if (husk) Core.Coro(Husk(husk, feet, fwd), () => husk).RunCoro();
    }

    static System.Collections.IEnumerator Husk(GameObject g, Vector3 feet, Vector3 fwd)
    {
        var mesh = g.GetComponent<MeshFilter>().sharedMesh;
        var mats = g.GetComponent<MeshRenderer>().materials;
        var orig = mats.Select(m => m && m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white).ToArray();
        var axis = Vector3.Cross(Vector3.up, fwd == Vector3.zero ? Vector3.forward : fwd);
        // Rigid in the bolt for a moment, blackening.
        for (var t = 0f; t < 0.6f && g; t += Time.deltaTime)
        {
            Char(mats, orig, t / 0.6f * 0.85f);
            g.transform.position += Random.insideUnitSphere * 0.004f;
            yield return null;
        }
        // Over backwards, stiff, faster and faster.
        var fell = 0f;
        for (var t = 0f; t < 1 && g; t += Time.deltaTime / 0.9f)
        {
            var to = -84f * t * t;
            g.transform.RotateAround(feet, axis, to - fell);
            fell = to;
            Char(mats, orig, 0.85f + 0.15f * t);
            yield return null;
        }
        if (!g) yield break;
        var down = feet - fwd * 1.6f;
        down.y = Core.TerrainY(down);
        Boulders.Burst(down, Chunk.Earth, 0.35f);
        yield return new WaitForSeconds(1.2f);
        // Into the ground.
        var from = g.transform.position;
        for (var t = 0f; t < 1 && g; t += Time.deltaTime / 2.5f)
        {
            g.transform.position = from + Vector3.down * (1.2f * t * t);
            yield return null;
        }
        if (g) Object.Destroy(g);
        if (mesh) Object.Destroy(mesh);
        foreach (var m in mats) if (m) Object.Destroy(m);
    }

    static void Char(Material[] mats, Color[] orig, float k)
    {
        for (var i = 0; i < mats.Length; i++)
        {
            var m = mats[i];
            if (!m) continue;
            var c = Color.Lerp(orig[i], new Color(0.06f, 0.05f, 0.05f, orig[i].a), k);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }
    }

    public string Describe() => $"slender alive={Alive} visible={Visible} tree={IsTree} frenzy={Frenzy} wounds={Wounds} pos={(A ? Pos : Vector3.zero)} hp={(A ? A.GetHealth() : 0):0} lift={Lift}/{LiftL} carry={Holding} fall={Fall} beast={Beast} grow={_grow:0.00} bleed={_bleed:0.00}";

    // Client: follow the host's actor by its network id.
    public static ulong NetId;

    // Client, just before the frame is drawn: dressed the moment the body arrives.
    public static void Catch()
    {
        if (NetId == 0 || Local != null && Local.A) return;
        if (Net.Find<VailActor>(NetId) is { } a && a) Take(a);
    }

    static float _nextClientSweep;
    public static void ClientTick()
    {
        if (Time.time >= _nextClientSweep) { _nextClientSweep = Time.time + 2; Sweep(false); }
        if (NetId == 0) { if (Local != null) Drop(); return; }
        if (Local == null || !Local.A || Net.IdOf(Local.A) != NetId)
        {
            var a = Net.Find<VailActor>(NetId);
            if (a) Take(a);
            else if (Local != null) Drop();
        }
        if (Local == null) return;
        var f = Net.ClientFlags;
        Local.Mirror(f, Net.ClientWounds);
        if (Local.A && !Local.A.IsDead() && Local._limp != ((f & 8) != 0))
        {
            Local._limp = (f & 8) != 0;
            Anim.Set(Local.An, "Limping", Local._limp);
        }
    }

    bool _limp;
}

// A dead body hung by the head from a moving point (a hand or a branch).
public class Carry
{
    public VailActor Victim;
    Rigidbody _head;
    GameObject _hook;
    ConfigurableJoint _joint;

    // Cannibals' head bone, or for other bodies (Kelvin, Virginia, deer) the first bone named like a head or neck.
    public static Rigidbody HeadOf(VailActor v)
    {
        if (!v) return null;
        // Not the hit boxes ("headCollision"): the ragdoll's own bones.
        var rbs = v.GetComponentsInChildren<Rigidbody>(true).Where(r => !r.name.Contains("Collision") && !r.name.Contains("Collider")).ToArray();
        return rbs.FirstOrDefault(r => r.name == "C1:C_head0_SC")
               ?? rbs.FirstOrDefault(r => r.name.ToLowerInvariant().Contains("head"))
               ?? rbs.FirstOrDefault(r => r.name.ToLowerInvariant().Contains("neck"));
    }

    public static Carry Attach(VailActor v, Vector3 at, float slack = 0, Vector3? headAt = null)
    {
        var head = HeadOf(v);
        if (!head) return null;
        var c = new Carry { Victim = v, _head = head };
        var off = (headAt ?? at) - head.position;
        if (off.magnitude > 0.25f) Shift(v, off);
        c._hook = new GameObject("CryptidsHook");
        c._hook.transform.position = at;
        Object.DontDestroyOnLoad(c._hook);
        var rb = c._hook.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        var j = c._joint = head.gameObject.AddComponent<ConfigurableJoint>();
        j.connectedBody = rb;
        j.autoConfigureConnectedAnchor = false;
        j.anchor = Vector3.zero;
        j.connectedAnchor = Vector3.zero;
        var m = slack > 0 ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Locked;
        j.xMotion = j.yMotion = j.zMotion = m;
        if (slack > 0) j.linearLimit = new SoftJointLimit { limit = slack };
        return c;
    }

    // Moves a ragdoll as one piece: only the top bodies move, children come along.
    public static void Shift(VailActor v, Vector3 off)
    {
        var rbs = v.GetComponentsInChildren<Rigidbody>(true);
        var set = new HashSet<IntPtr>(rbs.Select(r => r.transform.Pointer));
        var kin = rbs.Select(r => r.isKinematic).ToArray();
        foreach (var r in rbs) r.isKinematic = true;
        foreach (var r in rbs)
        {
            var p = r.transform.parent;
            var top = true;
            while (p && top) { if (set.Contains(p.Pointer)) top = false; p = p.parent; }
            if (top) r.transform.position += off;
        }
        for (var i = 0; i < rbs.Length; i++)
        {
            rbs[i].isKinematic = kin[i];
            if (!kin[i]) { rbs[i].velocity = Vector3.zero; rbs[i].angularVelocity = Vector3.zero; }
        }
    }

    // The head is gone: every bone of it, on the posed and the ragdoll skeletons.
    public static void PopHead(VailActor v)
    {
        if (!v) return;
        foreach (var t in v.GetComponentsInChildren<Transform>(true))
            if (t.name == "C1:C_head0_SC") t.localScale = Vector3.one * 0.01f;
    }

    public Vector3 HeadPos => _head ? _head.position : Vector3.zero;
    public bool Valid => _head && Victim && Victim.gameObject.activeInHierarchy;

    public void Follow(Vector3 at)
    {
        if (_hook) _hook.transform.position = at;
    }

    public void Dispose()
    {
        if (_joint) Object.Destroy(_joint);
        if (_hook) Object.Destroy(_hook);
        _joint = null;
        _hook = null;
    }
}
