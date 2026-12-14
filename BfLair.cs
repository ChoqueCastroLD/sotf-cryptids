using SonsSdk;
using HarmonyLib;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// His lair: in the thickest forest on the island (west, 47 trees within 18 m), one tree stands far bigger than the rest.
// Chop it down and he comes out. Every machine builds the same tree from the same spot; the host counts the chops.
public static class BfLair
{
    public static readonly Vector3 Spot = new(-1600, 0, -100);
    const float Grow = 2.3f;
    static GameObject _tree;
    static object _real;
    static GameObject _cut, _felled;
    static float _nextCheck;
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
        Core.Log($"lair tree at {src.position}");
    }

    static void Remove()
    {
        if (_tree) Trees.Forget(_tree);
        _tree = null;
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

    // It goes over, and lies there until he is back in it. (Once: the effect and the snapshot can both ask.)
    public static void Fall(float yaw)
    {
        if (!_tree || _fallen) return;
        _fallen = true;
        // Single player: a real cuttable tree goes over (the game's own fall and logs); online, the copy topples on every machine.
        _felled = Trees.Drop(_tree, yaw, 900, _cut);
    }

    public static void Clear()
    {
        Remove();
    }
}

// An axe (any blade) that strikes the lair tree: the host counts it.
[HarmonyPatch(typeof(weaponInfo), nameof(weaponInfo.OnTriggerEnter))]
static class LairChop
{
    static float _next;

    static void Postfix(Collider other)
    {
        try
        {
            if (!other || Time.time < _next) return;
            var tree = BfLair.Tree;
            if (!tree || !other.transform.IsChildOf(tree.transform) || BfNet.Stage != BfStage.Dormant) return;
            _next = Time.time + 0.45f;
            BfNet.Ask(BfNet.Req.Chop);
        }
        catch (System.Exception e) { Core.Err(e); }
    }
}
