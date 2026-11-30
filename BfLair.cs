using SonsSdk;
using HarmonyLib;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// His lair: in the thickest forest on the island (west, 47 trees within 18 m), one tree stands far bigger than the rest,
// with a black hollow at its foot. At night two red points sometimes show deep inside.
// Chop it down and he comes out. Every machine builds the same tree from the same spot; the host counts the chops.
public static class BfLair
{
    public static readonly Vector3 Spot = new(-1600, 0, -100);
    const float Grow = 2.3f;
    static GameObject _tree, _eyes;
    static object _real;
    static GameObject _cut, _felled;
    static float _nextCheck, _nextBlink;
    static bool _fallen;

    public static GameObject Tree => _tree;
    public static Vector3 Pos => _tree ? _tree.transform.position : Spot;

    // Standing while he sleeps in it; down while he is out, and until he comes back after a defeat.
    static bool Standing => BfNet.Stage == BfStage.Dormant;

    public static void Tick()
    {
        if (Time.time < _nextCheck || !LocalPlayer.Transform) return;
        _nextCheck = Time.time + 1;
        var d = Core.Flat(LocalPlayer.Transform.position - Spot).magnitude;
        // Standing again after he went back in (or a fresh tree for a late joiner): the old one goes first.
        if (_tree && (d > 450 || Standing == _fallen)) Remove();
        if (!_tree && Standing && d < 350) Build();
        if (_eyes)
        {
            // Show, don't tell: at night, now and then, two red points in the dark of the hollow.
            if (Core.Night && Time.time >= _nextBlink) { _nextBlink = Time.time + Random.Range(6f, 14f); _eyes.SetActive(true); }
            else if (_eyes.activeSelf && Time.time >= _nextBlink - Random.Range(4f, 5.5f)) _eyes.SetActive(false);
        }
    }

    static void Build()
    {
        if (_real != null) { Trees.ShowReal(_real); _real = null; }
        // Spot has no height: the search sphere has to sit on the ground there.
        var src = Trees.Around(new Vector3(Spot.x, Core.TerrainY(Spot), Spot.z), 15).FirstOrDefault();
        if (!src) return;
        _fallen = false;
        _cut = Trees.CutPrefab(src);
        _tree = Trees.CopyOf(src, "CryptidsLair");
        _real = Trees.HideReal(src);
        _tree.transform.localScale = src.lossyScale * Grow;
        // Snow and bare-season swaps were dropped with the copy: only the trunk keeps its collider (for the axe).
        _tree.SetActive(true);
        Hollow(src.position);
        Core.Log($"lair tree at {src.position}");
    }

    static Material _black, _red;

    static void Hollow(Vector3 at)
    {
        var trunk = _tree.GetComponentsInChildren<Collider>(true).Where(c => c.name.StartsWith("_Tree")).OrderBy(c => c.bounds.min.y).FirstOrDefault();
        var r = trunk ? Mathf.Min(trunk.bounds.extents.x, trunk.bounds.extents.z) : 1.2f;
        r = Mathf.Clamp(r, 0.6f, 2.5f);
        // Faces the most open side, so the dark mouth is what you see walking up.
        var dir = Vector3.forward;
        var best = -1f;
        for (var i = 0; i < 8; i++)
        {
            var d = Quaternion.Euler(0, i * 45, 0) * Vector3.forward;
            var free = Physics.Raycast(at + Vector3.up * 1.5f + d * (r + 0.3f), d, out var h, 25, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 25;
            if (free > best) { best = free; dir = d; }
        }
        var src = _tree.GetComponentInChildren<Renderer>(true)?.sharedMaterial;
        if (!_black && src)
        {
            _black = new Material(src) { name = "CryptidsHollow" };
            foreach (var p in new[] { "_BaseColorMap", "_MaskMap", "_NormalMap" }) if (_black.HasProperty(p)) _black.SetTexture(p, null);
            _black.SetColor("_BaseColor", Color.black);
            foreach (var p in new[] { "_Smoothness", "Smoothness" }) if (_black.HasProperty(p)) _black.SetFloat(p, 0);
            _black.DisableKeyword("_MASKMAP");
            _black.DisableKeyword("_NORMALMAP");
            Object.DontDestroyOnLoad(_black);
            _red = new Material(_black) { name = "CryptidsHollowEyes" };
            _red.SetColor("_BaseColor", new Color(1, 0.05f, 0.02f));
            if (_red.HasProperty("_EmissiveColor")) { _red.EnableKeyword("_EMISSIVE_COLOR"); _red.SetColor("_EmissiveColor", new Color(1, 0.05f, 0.02f) * 400); }
            Object.DontDestroyOnLoad(_red);
        }
        var mouth = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(mouth.GetComponent<Collider>());
        mouth.name = "CryptidsHollow";
        mouth.transform.SetParent(_tree.transform, true);
        mouth.transform.position = at + Vector3.up * (r * 1.3f) + dir * r * 0.95f;
        mouth.transform.rotation = Quaternion.LookRotation(dir);
        mouth.transform.localScale = new Vector3(r * 1.1f, r * 2.4f, r * 0.5f) / _tree.transform.lossyScale.x;
        if (_black) mouth.GetComponent<Renderer>().sharedMaterial = _black;
        _eyes = new GameObject("CryptidsHollowEyes");
        _eyes.transform.SetParent(mouth.transform, false);
        for (var s = -1; s <= 1; s += 2)
        {
            var e = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(e.GetComponent<Collider>());
            e.transform.SetParent(_eyes.transform, false);
            e.transform.localPosition = new Vector3(s * 0.09f, 0.18f, 0.35f);
            e.transform.localScale = new Vector3(0.045f, 0.025f, 0.02f);
            if (_red) e.GetComponent<Renderer>().sharedMaterial = _red;
        }
        _eyes.SetActive(false);
    }

    static void Remove()
    {
        if (_tree) Trees.Forget(_tree);
        _tree = null;
        _eyes = null;
        if (_felled) Object.Destroy(_felled);
        _felled = null;
        _cut = null;
        if (_real != null) Trees.ShowReal(_real);
        _real = null;
        _fallen = false;
    }

    // Each blow: chips fly, the trunk shivers. From the sixth on, something big stirs inside.
    public static void Chopped(int n)
    {
        if (!_tree) return;
        var at = _tree.transform.position + Vector3.up * 1.2f;
        Boulders.Burst(at, Chunk.Log, 0.25f);
        if (n >= 6 && LocalPlayer.Transform && Vector3.Distance(LocalPlayer.Transform.position, at) < 40)
        {
            Audio.Play(Audio.Scream, 0.15f + n * 0.02f, at);
            LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 3, 0.15f + n * 0.02f);
        }
    }

    // It goes over, and lies there until he is back in it.
    public static void Fall(float yaw)
    {
        if (!_tree) return;
        _fallen = true;
        if (_eyes) _eyes.SetActive(false);
        // Single player: a real cuttable tree goes over (the game's own fall and logs); online, the copy topples on every machine.
        _felled = Trees.Drop(_tree, yaw, 900, _cut);
    }

    public static void Clear()
    {
        Remove();
        _black = _red = null;
    }
}

// An axe (any blade) that strikes the lair tree: the host counts it.
[HarmonyPatch(typeof(weaponInfo), nameof(weaponInfo.OnTriggerEnter))]
static class LairChop
{
    static float _next;

    static void Postfix(Collider other)
    {
        if (!other || Time.time < _next) return;
        var tree = BfLair.Tree;
        if (!tree || !other.transform.IsChildOf(tree.transform) || BfNet.Stage != BfStage.Dormant) return;
        _next = Time.time + 0.45f;
        BfNet.Ask(BfNet.Req.Chop);
    }
}
