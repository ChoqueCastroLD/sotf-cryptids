using System.Collections;
using Sons.Ai.Vail;
using RedLoader;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Cryptids;

// Bodies in the Bigfoot's fist: the game's own ragdoll (a dead cannibal or deer, or Kelvin and Virginia knocked limp),
// hung by the head from his hand, then thrown with real physics. Every machine hangs and throws its own copy of the
// ragdoll from the host's held actor and throw events; nothing here sends anything.
public static class Ragdolls
{
    static Carry _carry;
    static IntPtr _skip;     // just thrown or let go: not picked up again while the host's word catches up
    static Vector3 _hook;

    // Bodies already looked at (by pointer), so a held or flying one is never searched again, head or no head.
    static readonly Dictionary<IntPtr, (Rigidbody head, Rigidbody[] rbs)> _looked = new();
    static Rigidbody _head;
    static Rigidbody[] _rbs = System.Array.Empty<Rigidbody>();

    static void Look(VailActor a)
    {
        if (!_looked.TryGetValue(a.Pointer, out var l) || l.rbs.Length > 0 && !l.rbs[0])
        {
            if (_looked.Count > 32) _looked.Clear();
            l = (Carry.HeadOf(a), a.GetComponentsInChildren<Rigidbody>(true));
            _looked[a.Pointer] = l;
        }
        _head = l.head;
        _rbs = l.rbs;
    }

    static bool Same(VailActor x, VailActor y) => x && y && x.Pointer == y.Pointer;

    // Leaving the world: nothing of the last fight stays (companions get their interaction zones back).
    public static void Clear()
    {
        Drop();
        foreach (var list in _muted.Values) foreach (var c in list) if (c) c.enabled = true;
        _muted.Clear();
        _looked.Clear();
        _skip = IntPtr.Zero;
        _head = null;
        _rbs = System.Array.Empty<Rigidbody>();
    }

    // The ragdoll is on when its bodies are simulated.
    public static bool Limp(VailActor a)
    {
        if (!a) return false;
        Look(a);
        // (Before the switch its bones are switched off and parked at the world origin.)
        return _head && !_head.isKinematic && _head.gameObject.activeInHierarchy;
    }

    // Where the body is: the middle of its bones.
    public static Vector3 Center(VailActor a)
    {
        if (!a) return Vector3.zero;
        Look(a);
        var sum = Vector3.zero;
        var n = 0;
        // Only the simulated bones: the hit boxes are kinematic, and some of them sit idle at the world origin.
        foreach (var r in _rbs) { if (r && !r.isKinematic && r.gameObject.activeInHierarchy) { sum += r.position; n++; } }
        return n > 0 ? sum / n : _head ? _head.position : a.transform.position;
    }

    // Every frame, on every machine: the held body hangs from his hand. When he first takes it, the hook starts where
    // the head lies and rises to the hand at a steady pace, so the body comes up off the ground instead of popping in.
    public static void Tick(Bigfoot b)
    {
        var a = b.HeldActor;
        if (!a || a.Pointer != _skip) _skip = IntPtr.Zero;
        if (!a || a.Pointer == _skip || !a.gameObject.activeInHierarchy) { Drop(); return; }
        if (!Limp(a))
        {
            Drop();
            // A living companion not yet limp is carried whole, as before.
            if (Core.Host && !a.IsDead()) Carried(b, a);
            return;
        }
        if (_carry == null || !Same(_carry.Victim, a) || !_carry.Valid)
        {
            Drop();
            // Some ragdolls (deer) come on somewhere else entirely: brought to where the body is first.
            if (Vector3.Distance(_head.position, a.transform.position) > 3) Carry.Shift(a, a.transform.position + Vector3.up * 0.6f - _head.position);
            _hook = _head.position;
            _carry = Carry.Attach(a, _hook);
            if (_carry == null) return;
        }
        _hook = Vector3.MoveTowards(_hook, b.Grip, 7 * Time.deltaTime);
        _carry.Follow(_hook);
    }

    static void Carried(Bigfoot b, VailActor a) =>
        a.SetPositionAndRotation(b.Grip + Vector3.down * 1.5f, Quaternion.LookRotation(Core.Flat(-b.A.transform.forward).normalized), true);

    public static void Drop()
    {
        _carry?.Dispose();
        _carry = null;
    }

    // Let go where he stands: it just falls.
    public static void Release(VailActor a)
    {
        if (!a) return;
        _skip = a.Pointer;
        if (_carry != null && Same(_carry.Victim, a)) Drop();
    }

    // Thrown, on every machine: every body of it gets the velocity that lands it on the target after the flight time.
    public static bool Throw(VailActor a, Vector3 target, float secs, Chunk kind)
    {
        if (!a || !Limp(a)) return false;
        _skip = a.Pointer;
        if (_carry != null && Same(_carry.Victim, a)) Drop();
        var from = _head.position;
        var vel = (target - from) / secs + Vector3.up * (0.5f * 9.81f * secs);
        foreach (var r in _rbs)
        {
            if (!r || r.isKinematic) continue;
            r.velocity = vel;
            r.angularVelocity = Random.onUnitSphere * 3;
        }
        Core.Log($"ragdoll throw {a.TypeId} {Vector3.Distance(from, target):0} m");
        Core.Coro(Fly(a, kind, () => Center(a)), () => Core.InGame).RunCoro();
        return true;
    }

    // Kelvin and Virginia are never made ragdolls: the game counts a ragdolled actor as dead for good (tested: no way
    // back, not even Revive). In his fist they are carried whole and nobody can talk to them or give them orders:
    // their trigger colliders (the interaction zones) are off until he lets go.
    static readonly Dictionary<IntPtr, List<Collider>> _muted = new();

    public static void Mute(VailActor a, bool on)
    {
        if (!a) return;
        if (on)
        {
            if (_muted.ContainsKey(a.Pointer)) return;
            var off = a.GetComponentsInChildren<Collider>(true).Where(c => c && c.isTrigger && c.enabled).ToList();
            foreach (var c in off) c.enabled = false;
            _muted[a.Pointer] = off;
        }
        else if (_muted.Remove(a.Pointer, out var list))
            foreach (var c in list) if (c) c.enabled = true;
    }

    // A living companion thrown whole: the host flies the actor along the arc (the game sends its position to
    // everyone); every machine watches it for its own player.
    public static void FlingWhole(VailActor a, Vector3 target, float secs, Chunk kind)
    {
        if (!a) return;
        _skip = a.Pointer;
        if (Core.Host) Core.Coro(Arc(a, target, secs), () => Core.InGame).RunCoro();
        Core.Coro(Fly(a, kind, () => a.transform.position + Vector3.up), () => Core.InGame).RunCoro();
    }

    static IEnumerator Arc(VailActor a, Vector3 target, float secs)
    {
        var from = a.transform.position;
        var vel = (target - from) / secs + Vector3.up * (0.5f * 9.81f * secs);
        var p = from;
        var spin = Random.Range(-200f, 200f);
        var rot = a.transform.rotation;
        for (var t = 0f; t < 4 && a; t += Time.deltaTime)
        {
            vel += Vector3.down * 9.81f * Time.deltaTime;
            p += vel * Time.deltaTime;
            var ground = Core.TerrainY(p);
            if (t > 0.2f && p.y <= ground) { p.y = ground; a.SetPositionAndRotation(p, Quaternion.Euler(0, rot.eulerAngles.y, 0), true); yield break; }
            a.SetPositionAndRotation(p, rot * Quaternion.Euler(spin * t, 0, 0), true);
            yield return null;
        }
    }

    // A real body to throw, on the host: a cannibal (or deer) close by, alive or dead, or a fresh one.
    // It ends up dead and limp on the ground at his feet.
    public static IEnumerator Fetch(Chunk kind, Vector3 spot, System.Action<VailActor> got)
    {
        var deer = kind == Chunk.Deer;
        VailActor pick = null;
        foreach (var a in VailActorManager.GetActiveActors().ToArray())
        {
            if (!a || Core.Held.Contains(a.Pointer) || a.Pointer == _skip || BfBrain.Retired.Contains(a.Pointer) || a.TypeId is VailActorTypeId.Robby or VailActorTypeId.Virginia) continue;
            var d = Vector3.Distance(a.transform.position, spot);
            if (d > 14) continue;
            if (Bigfoot.Local != null && a.Pointer == Bigfoot.Local.Ptr || Slender.Local != null && a.Pointer == Slender.Local.Ptr) continue;
            if (deer ? a.TypeId is not (VailActorTypeId.Deer or VailActorTypeId.Moose) : a.ClassId != VailActorClassId.Cannibal) continue;
            // Slender's copies are cannibals too: never thrown.
            if (a.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(r => r.name.StartsWith("Slender"))) continue;
            if (!pick || d < Vector3.Distance(pick.transform.position, spot)) pick = a;
        }
        if (!pick)
        {
            var before = VailActorManager.GetActiveActors().ToArray().Where(x => x).Select(x => x.Pointer).ToHashSet();
            VailWorldSimulation.InstantSpawnActor(deer ? VailActorTypeId.Deer : VailActorTypeId.MuddyMale, spot, Quaternion.Euler(0, Random.Range(0, 360f), 0), State.Default, Sons.Areas.AreaMask.None, 0);
            yield return null;
            pick = VailActorManager.GetActiveActors().ToArray().Where(x => x && !before.Contains(x.Pointer)).OrderBy(x => Vector3.Distance(x.transform.position, spot)).FirstOrDefault();
        }
        if (!pick) { got(null); yield break; }
        if (!pick.IsDead())
        {
            pick.SetPositionAndRotation(spot, pick.transform.rotation, true);
            pick.ForceDeath();
        }
        // The ragdoll comes on a moment after death; if it is slow, it is switched on.
        for (var t = 0f; t < 2 && pick && !Limp(pick); t += 0.1f)
        {
            if (t > 0.35f && t < 0.45f) pick.SetRagdoll(true);
            yield return new WaitForSeconds(0.1f);
        }
        got(pick && Limp(pick) ? pick : null);
    }

    // The flight: it smashes the trees it meets, knocks down the local player once, and the ground bursts where it
    // comes down. The body stays, like any other.
    static IEnumerator Fly(VailActor a, Chunk kind, Func<Vector3> where)
    {
        var hitMe = false;
        var smashed = new HashSet<IntPtr>();
        var last = where();
        for (var t = 0f; t < 4 && a; t += Time.deltaTime)
        {
            yield return null;
            if (!a) yield break;
            var p = where();
            var vel = (p - last) / Mathf.Max(Time.deltaTime, 0.001f);
            last = p;
            var yaw = Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg;
            if (smashed.Count == 0 && Time.frameCount % 3 == 0)
            {
                var n = Physics.OverlapSphereNonAlloc(p, 1.1f, Boulders.Near, ~0, QueryTriggerInteraction.Ignore);
                for (var i = 0; i < n && smashed.Count == 0; i++)
                    if (Trees.TreeOf(Boulders.Near[i]) is { } tr && smashed.Add(tr.Pointer) && Trees.Thrown.Take()) Trees.Smash(tr, yaw);
            }
            if (!hitMe && LocalPlayer.Transform && t > 0.15f && Vector3.Distance(LocalPlayer.Transform.position + Vector3.up, p) < 1.9f)
            {
                hitMe = true;
                Boulders.Hit(yaw, 5, 24);
                Boulders.Burst(p, kind, 0.4f);
            }
            if (t > 0.3f && p.y < Core.TerrainY(p) + 0.6f) { Boulders.Burst(p, Chunk.Earth, 0.6f); yield break; }
        }
    }
}
