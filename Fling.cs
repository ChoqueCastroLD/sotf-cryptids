using System.Collections;
using RedLoader;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace Cryptids;

// Moves the local player's body for the phase 2 blows: knocked flat and shoved, or thrown into a tree.
// Each machine moves only its own player; the host just says who, where and how hard.
public static class Fling
{
    static int _gen;
    public static bool Flying { get; private set; }

    // Knocked onto the back and slid along the ground.
    public static void Knock(float yaw, float dist, int damage, bool noise = true)
    {
        if (!LocalPlayer.Transform || Dread.Down) return;
        var dir = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
        Core.Log($"knocked down yaw={yaw:0} dmg={damage} dist={Reach(dir, dist):0.0}/{dist:0.0} m {HitName(dir, dist)}");
        Down(damage);
        LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 1f);
        Audio.Play(Audio.Thump, 1f);
        Dread.Burst(0.8f, noise);
        var g = ++_gen;
        Core.Coro(Slide(dir, Reach(dir, dist), 0.45f, 0.4f, 0, g), () => Core.InGame && g == _gen).RunCoro();
    }

    // Thrown: flies in an arc and slams into the trunk at the target, then lies at its foot.
    public static void Throw(Vector3 at, int damage, bool noise = true)
    {
        if (!LocalPlayer.Transform || Dread.Down) return;
        var p = LocalPlayer.Transform.position;
        var to = Core.Flat(at - p);
        if (to.magnitude < 0.5f) return;
        var dir = to.normalized;
        var dist = Mathf.Max(0, Reach(dir, to.magnitude - 0.7f));
        Core.Log($"thrown {dist:0.0}/{to.magnitude:0.0} m by {(Reach(dir, to.magnitude - 0.7f) < to.magnitude - 1.5f ? HitName(dir, to.magnitude) : "-")}");
        Dread.Burst(1f, noise);
        var g = ++_gen;
        Core.Coro(Hurl(dir, dist, damage, g, noise), () => Core.InGame && g == _gen).RunCoro();
    }

    static IEnumerator Hurl(Vector3 dir, float dist, int damage, int g, bool noise)
    {
        yield return Slide(dir, dist, Mathf.Clamp(dist / 17f, 0.3f, 1.1f), Mathf.Min(2f, dist * 0.18f), 1, g);
        Down(damage);
        LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 1.4f);
        Audio.Play(Audio.Thump, 1f);
        Dread.Burst(1.2f, noise);
    }

    // How far the body can travel before it would go into a wall or rock.
    static float Reach(Vector3 dir, float dist)
    {
        var from = LocalPlayer.Transform.position + Vector3.up;
        var me = LocalPlayer.Transform.root;
        // His own hitboxes (the hand holding us) are not a wall.
        var bf = Bigfoot.Local != null && Bigfoot.Local.A ? Bigfoot.Local.A.transform.root : null;
        var best = dist;
        foreach (var h in Physics.RaycastAll(from, dir, dist + 0.4f, ~0, QueryTriggerInteraction.Ignore))
            // The flight follows the ground, so a slope is not a wall either.
            if (h.transform.root != me && h.transform.root != bf && !h.collider.name.Contains("Terrain") && !h.transform.root.name.StartsWith("Cryptids") && h.distance - 0.5f < best) best = Mathf.Max(0, h.distance - 0.5f);
        return best;
    }

    static string HitName(Vector3 dir, float dist)
    {
        var from = LocalPlayer.Transform.position + Vector3.up;
        var me = LocalPlayer.Transform.root;
        var bf = Bigfoot.Local != null && Bigfoot.Local.A ? Bigfoot.Local.A.transform.root : null;
        var hits = Physics.RaycastAll(from, dir, dist, ~0, QueryTriggerInteraction.Ignore).Where(h => h.transform.root != me && h.transform.root != bf && !h.collider.name.Contains("Terrain") && !h.transform.root.name.StartsWith("Cryptids")).OrderBy(h => h.distance).ToArray();
        return hits.Length > 0 ? hits[0].collider.name + "@" + hits[0].distance.ToString("0.0") : "-";
    }

    // ease 0 eases out (a shove), 1 is linear (a throw).
    static IEnumerator Slide(Vector3 dir, float dist, float secs, float arc, int ease, int g)
    {
        Flying = true;
        var p0 = LocalPlayer.Transform.position;
        var lift = p0.y - Core.TerrainY(p0);
        for (var t = 0f; t < 1 && g == _gen; t += Time.deltaTime / secs)
        {
            if (!LocalPlayer.Transform || Dread.Down) break;
            var k = ease == 0 ? 1 - (1 - t) * (1 - t) : t;
            var p = p0 + dir * dist * k;
            // Thrown from his hand, the body comes down to the ground as it flies.
            // Shoved on a floor or a rock (well above the terrain): stays at that height.
            var ground = Core.TerrainY(p);
            if (ease == 0 && lift > 0.6f) p.y = p0.y;
            else p.y = Mathf.Max(ground, ground + lift * (1 - t)) + arc * 4 * t * (1 - t);
            LocalPlayer.Transform.position = p;
            Dread.StillBody();
            yield return null;
        }
        Dread.StillBody();
        if (g == _gen) Flying = false;
    }

    static void Down(int damage)
    {
        try { TheForest.DebugConsole.KnockDownLocalPlayer(damage); }
        catch (System.Exception e) { Core.Err(e); Dread.Hurt(damage); }
    }

    public static void Clear() { _gen++; Flying = false; }
}
