using Sons.Ai.Vail;
using Sons.Items.Core;
using Sons.Weapon;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// The ones he takes end up hung by the neck high in the trees.
public static class Hangings
{
    class H
    {
        public VailActor V;
        public Carry C;
        public LineRenderer Rope;
        public Vector3 Tie;
    }

    static readonly List<H> All = new();
    const int Max = 6;
    public static Vector3 Last;

    public static void HangNear(VailActor v, Vector3 near)
    {
        if (!v || !Pick(near, out var anchor, out var tie)) { RedLoader.RLog.Msg("[Cryptids] hang: no branch"); return; }
        var ok = Apply(v, anchor, tie);
        if (ok) { Last = tie; Net.SendHang(Net.IdOf(v), anchor, tie); }
        RedLoader.RLog.Msg($"[Cryptids] hang ok={ok} at {tie} ({tie.y - Core.TerrainY(tie):0.0} m up)");
    }

    static bool Pick(Vector3 near, out Vector3 anchor, out Vector3 tie)
    {
        anchor = tie = default;
        var best = float.MaxValue;
        foreach (var c in Physics.OverlapSphere(near, 40, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!c || !c.name.StartsWith("_Tree")) continue;
            var b = c.bounds;
            var r = b.extents.x;
            if (r is < 0.15f or > 0.9f) continue;
            var h = Core.TerrainY(b.center) + Random.Range(4.4f, 5.6f);
            if (b.max.y < h + 1.5f) continue;
            // Try a few sides of the trunk: one side is often blocked by another branch or a bush.
            var start = Random.Range(0, 360f);
            for (var k = 0; k < 6; k++)
            {
                var dir = Quaternion.Euler(0, start + k * 60, 0) * Vector3.forward;
                var a = new Vector3(b.center.x, h, b.center.z) + dir * (r + 0.3f);
                if (Physics.CheckSphere(a + dir * 0.2f + Vector3.down * 1.3f, 0.3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                var d = Vector3.Distance(Core.Flat(a), Core.Flat(near)) + Random.Range(0, 8f);
                if (d < best)
                {
                    best = d;
                    anchor = a;
                    tie = new Vector3(b.center.x, h + 0.7f, b.center.z) + dir * (r * 0.9f);
                }
                break;
            }
        }
        return best < float.MaxValue;
    }

    public static bool Apply(VailActor v, Vector3 anchor, Vector3 tie)
    {
        if (!v || !Carry.HeadOf(v)) return false;
        foreach (var x in All.Where(x => x.V && x.V.Pointer == v.Pointer).ToArray()) Remove(x);
        while (All.Count >= Max) Remove(All[0]);
        var c = Carry.Attach(v, anchor, 0.35f, anchor + Vector3.down * 0.35f);
        if (c == null) return false;
        All.Add(new H { V = v, C = c, Rope = Rope(), Tie = tie });
        return true;
    }

    static void Remove(H h)
    {
        h.C?.Dispose();
        Core.Relax(h.V);
        if (h.Rope) Object.Destroy(h.Rope.gameObject);
        All.Remove(h);
    }

    public static void Clear()
    {
        foreach (var h in All.ToArray()) Remove(h);
    }

    public static void Tick()
    {
        for (var i = All.Count - 1; i >= 0; i--)
        {
            var h = All[i];
            if (!h.C.Valid) { Remove(h); continue; }
            h.Rope.SetPosition(0, h.Tie);
            h.Rope.SetPosition(1, h.C.HeadPos);
        }
    }

    static LineRenderer Rope()
    {
        var line = Object.Instantiate(ItemDatabaseManager.ItemById(474)._heldPrefab.GetComponent<RangedWeapon>()._trajectoryPathPrefab).GetComponent<LineRenderer>();
        line.name = "CryptidsRope";
        line.useWorldSpace = true;
        line.widthCurve = new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 1));
        line.widthMultiplier = 0.03f;
        line.positionCount = 2;
        line.material.SetColor("_UnlitColor", new Color(0.3f, 0.24f, 0.15f, 1f));
        Object.DontDestroyOnLoad(line.gameObject);
        return line;
    }
}
