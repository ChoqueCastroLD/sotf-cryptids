using System.Collections;
using HarmonyLib;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Gameplay;
using Sons.Inventory;
using Sons.Player;
using Sons.Weapon;
using Sons.Items.Core;
using SonsSdk;
using TheForest.Items.Inventory;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// His trophy: a pale copy of the severed head. Held up (the head taunt), it tears you through the static
// to where you look, up to 20 m, or right behind whoever you are staring at.
public static class SlenderHead
{
    public const int Id = 7421;
    const int Severed = 482;
    const string Title = "Slender's Head", Text = "Faceless. Hold it up and the forest folds: you step through the static to where you look.";
    const float Range = 20, Cooldown = 5;
    static Transform _store;
    static readonly Dictionary<IntPtr, Material> Mats = new();
    static float _ready;
    static bool _taunting;
    static readonly int IdHash = Animator.StringToHash("RightHandHeldItemId"), IdFloatHash = Animator.StringToHash("RightHandHeldItemIdFloat");

    public static void Register()
    {
        if (!ItemDatabaseManager._instance || ItemTools.IsItemRegistered(Id) || ItemDatabaseManager.ItemById(Severed) is not { } src) return;
        _store = new GameObject("CryptidsHeadPrefabs").transform;
        _store.gameObject.SetActive(false);
        Object.DontDestroyOnLoad(_store.gameObject);
        var data = Object.Instantiate(src);
        data.name = "CryptidsHeadItemData";
        data._id = Id;
        data._name = "CryptidsSlenderHead";
        data._editorName = Title;
        data._maxAmount = 1;
        data._canBeSpawned = false;
        data._uiData._itemId = Id;
        data._uiData._translationKey = null;
        data._uiData._title = data._uiData._titlePlural = Title;
        data._uiData._description = Text;
        // His own head in the game's white icon style: filled for the slot, outline for the hover ring.
        data._uiData._icon = Icon("head_icon.png");
        data._uiData._outlineIcon = Icon("head_outline.png");
        if (data._heldPrefab) data._heldPrefab = Tag(Object.Instantiate(data._heldPrefab, _store), "CryptidsHeadHeld");
        if (data._pickupPrefab) data._pickupPrefab = Tag(Object.Instantiate(data._pickupPrefab, _store), "CryptidsHeadPickup");
        ItemTools.RegisterItem(data);
    }

    static Texture2D Icon(string file)
    {
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Cryptids_" + file, wrapMode = TextureWrapMode.Clamp };
        ImageConversion.LoadImage(t, Assets.Bytes(file), false);
        t.Apply(true, true);
        Object.DontDestroyOnLoad(t);
        return t;
    }

    static Transform Tag(Transform t, string name)
    {
        t.name = name;
        if (t.GetComponent<HeldItemIdentifier>() is { } h) h._itemId = Id;
        foreach (var p in t.GetComponentsInChildren<PickUp>(true)) p._itemId = Id;
        foreach (var r in t.GetComponentsInChildren<ItemRenderable>(true)) r._itemId = Id;
        Dress(t);
        return t;
    }

    public static void Init()
    {
        Register();
        if (!LocalPlayer.Inventory || !ItemTools.IsItemRegistered(Id)) return;
        Props(LocalPlayer.Inventory.InventoryProps);
        foreach (var (key, value) in new[] { ("", Title), ("_PLURAL", Title), ("_DESC", Text) }) LocalizationTools.ItemsTable.AddEntry($"I_{Id}{key}", value);
    }

    static void Props(InventoryProps props)
    {
        if (!props) return;
        var all = props._propDefinitions.ToArray();
        if (all.Any(d => d._itemId == Id) || !all.Any(d => d._itemId == Severed)) return;
        props._propDefinitions.Add(new InventoryProps.PropDefinition { _heldLocator = all.First(d => d._itemId == Severed)._heldLocator, _itemId = Id });
    }

    [HarmonyPatch(typeof(Sons.Multiplayer.Client.CoopPlayerRemoteSetup), nameof(Sons.Multiplayer.Client.CoopPlayerRemoteSetup.AddHeldItem))]
    static class RemoteProps
    {
        static void Prefix(Sons.Multiplayer.Client.CoopPlayerRemoteSetup __instance) => Props(__instance._inventoryProps);
    }

    [HarmonyPatch(typeof(Endnight.Rendering.AssetReferenceRenderable), "OnLoadDone")]
    static class Skin
    {
        static void Postfix(Endnight.Rendering.AssetReferenceRenderable __instance)
        {
            if (__instance.TryCast<ItemRenderable>() is not { } r || r._itemId != Id) return;
            Dress(r.transform.parent ? r.transform.parent : r.transform);
        }
    }

    // His own head, cut from his model: the vertices carried by the head and upper neck bones, centred on the
    // skull. It takes the place of the cannibal head inside every copy of the item (dropped, held, inventory).
    static Mesh _head;
    static readonly Vector3 Centre = new(0, -0.01f, 0.03f);
    const float Height = 0.36f;

    static Mesh HeadMesh()
    {
        if (_head) return _head;
        var src = Assets.Mesh();
        var v = src.vertices;
        var n = src.normals;
        var uv = src.uv;
        var bw = src.boneWeights;
        static int Top(BoneWeight w)
        {
            var b = w.boneIndex0; var m = w.weight0;
            if (w.weight1 > m) { b = w.boneIndex1; m = w.weight1; }
            if (w.weight2 > m) { b = w.boneIndex2; m = w.weight2; }
            if (w.weight3 > m) b = w.boneIndex3;
            return b;
        }
        var map = new int[v.Length];
        var keep = new List<int>();
        var lo = new Vector3(1e9f, 1e9f, 1e9f);
        var hi = -lo;
        for (var i = 0; i < v.Length; i++)
        {
            var b = Top(bw[i]);
            map[i] = -1;
            if (b < 5 || b > 14) continue;
            map[i] = keep.Count;
            keep.Add(i);
            lo = Vector3.Min(lo, v[i]);
            hi = Vector3.Max(hi, v[i]);
        }
        var mid = (lo + hi) / 2;
        var k = Height / Mathf.Max(0.01f, hi.y - lo.y);
        var mesh = new Mesh { name = "CryptidsSlenderHeadMesh" };
        mesh.vertices = keep.Select(i => (v[i] - mid) * k).ToArray();
        mesh.normals = keep.Select(i => n[i]).ToArray();
        mesh.uv = keep.Select(i => uv[i]).ToArray();
        mesh.subMeshCount = src.subMeshCount;
        for (var sm = 0; sm < src.subMeshCount; sm++)
        {
            var t = src.GetTriangles(sm);
            var o = new List<int>();
            for (var i = 0; i + 2 < t.Length; i += 3)
                if (map[t[i]] >= 0 && map[t[i + 1]] >= 0 && map[t[i + 2]] >= 0) { o.Add(map[t[i]]); o.Add(map[t[i + 1]]); o.Add(map[t[i + 2]]); }
            mesh.SetTriangles(o.ToArray(), sm);
        }
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        Object.DontDestroyOnLoad(mesh);
        RLog.Msg($"[Cryptids] head mesh {keep.Count} verts, size {(hi - lo) * k}");
        return _head = mesh;
    }

    // One copy per source material, carrying his textures: skin for the head, cloth for the collar.
    static Material HeadMat(Material src, int sub)
    {
        var key = src.Pointer + sub;
        if (Mats.TryGetValue(key, out var c) && c) return c;
        var part = sub == 0 ? "clothing" : "skin";
        c = new Material(src) { name = "CryptidsSlenderHead_" + part };
        if (c.HasProperty("_BaseColorMap")) c.SetTexture("_BaseColorMap", Assets.Tex(part + "_base.jpg", false));
        if (c.HasProperty("_MainTex")) c.SetTexture("_MainTex", Assets.Tex(part + "_base.jpg", false));
        if (c.HasProperty("_MaskMap")) c.SetTexture("_MaskMap", Assets.Tex(part + "_mask.png", true));
        if (c.HasProperty("_NormalMap")) c.SetTexture("_NormalMap", Assets.Tex(part + "_normal.jpg", true));
        if (c.HasProperty("_BaseColor")) c.SetColor("_BaseColor", Color.white);
        if (c.HasProperty("_Color")) c.SetColor("_Color", Color.white);
        Object.DontDestroyOnLoad(c);
        return Mats[key] = c;
    }

    static void Dress(Transform root)
    {
        foreach (var rend in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mf = rend.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh || mf.sharedMesh.name == "CryptidsSlenderHeadMesh" || !mf.sharedMesh.name.Contains("Head")) continue;
            var mats = rend.sharedMaterials;
            var src = mats.FirstOrDefault(m => m && m.shader.name.Contains("Skin")) ?? mats.FirstOrDefault(m => m);
            if (!src) continue;
            var head = HeadMesh();
            mf.sharedMesh = head;
            rend.sharedMaterials = Enumerable.Range(0, head.subMeshCount).Select(sm => HeadMat(src, sm)).ToArray();
            rend.transform.localPosition = Centre;
            rend.transform.localRotation = Quaternion.identity;
            rend.transform.localScale = Vector3.one;
        }
    }

    // Each machine drops its own head where he died, so every player can take one.
    public static void Drop(Vector3 at)
    {
        Register();
        if (ItemDatabaseManager.ItemById(Id)?._pickupPrefab is not { } prefab) return;
        if (!Core.Ground(at, out var g)) g = at;
        // Resting on the ground, not floating: the pickup's body is kinematic and never settles by itself.
        var go = Object.Instantiate(prefab.gameObject, g + Vector3.up * 0.2f, Quaternion.Euler(0, Random.Range(0, 360f), 80));
        go.name = "CryptidsHeadDrop";
        go.SetActive(true);
        // The bolt left it smouldering: a weak ember glow and a slow flicker, so it can be found in the dark grass.
        // It goes with the head when it is picked up.
        var light = new GameObject("Ember").AddComponent<Light>();
        light.transform.SetParent(go.transform, false);
        light.transform.position = g + Vector3.up * 0.5f;
        light.type = LightType.Point;
        light.range = 7;
        light.color = new Color(1f, 0.42f, 0.16f);
        light.shadows = LightShadows.None;
        Clones.Glow(light, 1800);
        Core.Coro(Smoulder(light), () => light).RunCoro();
        RLog.Msg($"[Cryptids] head dropped at {g}");
    }

    static IEnumerator Smoulder(Light light)
    {
        // Strong for the first minutes after the kill, then down to a faint glow that stays.
        var t0 = Time.time;
        while (light)
        {
            var age = Time.time - t0;
            var k = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(age / 240f));
            Clones.Glow(light, 1800 * k * (0.75f + 0.25f * Mathf.PerlinNoise(age * 2.3f, 0.5f)));
            yield return new WaitForSeconds(0.08f);
        }
    }

    static bool Held => LocalPlayer.Inventory && LocalPlayer.Inventory.RightHandItem?._itemID == Id;

    public static void Tick()
    {
        if (!Held) { _taunting = false; return; }
        // The static only lingers while the head recharges, fading as it gets ready again.
        if (Time.time < _ready) Dread.Burst(0.45f * (_ready - Time.time) / Cooldown);
        // The arms pick their pose by item id: with ours in hand they use the severed head's.
        var an = LocalPlayer.Animator;
        if (!an) return;
        if (an.GetInteger(IdHash) == Id) { an.SetInteger(IdHash, Severed); an.SetFloat(IdFloatHash, Severed); }
        var h = Sons.Animation.AnimationHashes.SeveredHeadScareHash;
        var now = false;
        for (var l = 0; l < an.layerCount && !now; l++) now = an.GetCurrentAnimatorStateInfo(l) is var s && (s.shortNameHash == h || s.fullPathHash == h);
        if (now && !_taunting && Time.time >= _ready)
        {
            _ready = Time.time + Cooldown;
            Core.Coro(Step(), () => Core.InGame).RunCoro();
        }
        _taunting = now;
    }

    public static void Use() => Core.Coro(Step(), () => Core.InGame).RunCoro();

    static IEnumerator Step()
    {
        Audio.Play(Audio.Thump, 0.6f);
        yield return new WaitForSeconds(0.35f);
        if (!LocalPlayer.Transform) yield break;
        var cam = LocalPlayer.MainCamTr;
        var me = LocalPlayer.Transform;
        Vector3 dest;
        Vector3? face = null;
        if (Target(cam) is { } t)
        {
            var back = Core.Flat(t.forward).normalized;
            if (back.sqrMagnitude < 0.01f) back = Core.Flat(t.position - me.position).normalized;
            dest = t.position - back;
            face = t.position;
        }
        else if (Physics.Raycast(cam.position, cam.forward, out var hit, Range, ~0, QueryTriggerInteraction.Ignore) && !hit.transform.IsChildOf(me))
            dest = hit.point - cam.forward * 0.6f;
        else
            // Looking far away (or at the sky): as far as the head reaches along the look.
        {
            var fwd = Core.Flat(cam.forward);
            if (fwd.sqrMagnitude < 0.01f) fwd = Core.Flat(me.forward);
            dest = me.position + fwd.normalized * Range;
        }
        var under = Core.Underground(me.position);
        bool Land(Vector3 at, out Vector3 g) => (under ? Core.GroundNear(at, out g) : Core.Ground(at, out g)) && !Core.InWater(g) && Vector3.Distance(g, me.position) <= Range + 2;
        // Where that spot is no good (water, a cliff, nothing below), fall back towards you until there is ground.
        var flat = Core.Flat(dest - me.position);
        var ok = Land(dest, out var g);
        for (var d = flat.magnitude - 2; !ok && d >= 3; d -= 2) ok = Land(me.position + flat.normalized * d, out g);
        if (!ok) { Audio.Play(Audio.Thump, 0.3f); yield break; }
        me.position = g + Vector3.up * 0.1f;
        if (face is { } f) me.rotation = Quaternion.LookRotation(Core.Flat(f - g).normalized);
        Dread.Burst(1f);
        Audio.Play(Audio.Sting, 0.45f);
    }

    // Whoever (player, cannibal, mutant, animal) sits closest to the crosshair, within 20 m and in clear sight.
    static Transform Target(Transform cam)
    {
        Transform best = null;
        var bestAng = 12f;
        var seen = 0;
        var me = LocalPlayer.Transform;
        void Try(Transform t)
        {
            if (!t || t.Pointer == me.Pointer) return;
            var to = t.position + Vector3.up * 1.2f - cam.position;
            if (to.magnitude > Range) return;
            var ang = Vector3.Angle(cam.forward, to);
            seen++;
            if (ang >= bestAng) return;
            // Line of sight: anything solid between us that is not part of the target or of me blocks it.
            foreach (var hit in Physics.RaycastAll(cam.position, to.normalized, to.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore))
                if (hit.distance > 0.8f && (hit.point - t.position).magnitude > 1.6f && hit.collider.name != "Pusher" && !hit.transform.IsChildOf(t) && !hit.transform.IsChildOf(me) && !hit.collider.GetComponentInParent<VailActor>()) return;
            bestAng = ang;
            best = t;
        }
        foreach (var p in Core.Players) Try(p.t);
        foreach (var a in VailActorManager.GetActiveActors().ToArray())
            if (a && !a.IsDead() && (Slender.Local == null || a.Pointer != Slender.Local.Ptr || Slender.Local.Visible)) Try(a.transform);
        return best;
    }
}
