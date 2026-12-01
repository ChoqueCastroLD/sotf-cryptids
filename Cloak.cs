using Sons.Ai.Vail;
using UnityEngine;

namespace Cryptids;

// Keeps the borrowed cannibal body out of sight. Every renderer it has (shown or not, its LODs, its death ragdoll, a
// weapon the game hands it later) gets forceRenderingOff, which the game's LOD and culling never touch, so nothing of
// the cannibal can flash for a frame. The game pools actor bodies, so a body is only put back as it was once the game
// has taken it away (switched off or destroyed); until then it stays hidden, even after the cryptid has left it.
public sealed class Cloak
{
    readonly HashSet<IntPtr> _seen = new();
    readonly List<Renderer> _off = new();
    readonly List<Collider> _muted = new();
    GameObject _go;
    VailActor _actor;
    (int uid, ulong net) _key;

    // Who the body is right now: the world's id and the network id. A pooled body handed to a new cannibal gets new ones.
    // (Either can read 0 for a moment while the body is being taken away: only two real ids that differ count.)
    static (int uid, ulong net) KeyOf(VailActor a) => a ? (a.GetWorldSimActor()?.UniqueId ?? 0, Net.IdOf(a)) : (0, 0);

    bool Reused()
    {
        if (!_actor) return false;
        var k = KeyOf(_actor);
        return _key.uid != 0 && k.uid != 0 && k.uid != _key.uid || _key.net != 0 && k.net != 0 && k.net != _key.net;
    }

    // Hides every renderer under root that is not under one of ours (keep). Cheap to repeat: known ones are skipped.
    public void Hide(Component root, Transform keep = null, Renderer keepR = null)
    {
        if (!root) return;
        _go = root.gameObject;
        _actor = root.GetComponent<VailActor>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!r || r == keepR || keep && r.transform.IsChildOf(keep)) continue;
            if (!_seen.Add(r.Pointer)) { if (!r.forceRenderingOff) r.forceRenderingOff = true; continue; }
            r.forceRenderingOff = true;
            _off.Add(r);
        }
    }

    // A collider of the body switched off while the cryptid wears it (the cannibal's own hit boxes, when he has his own).
    public void Mute(Collider c)
    {
        if (!c || !c.enabled) return;
        c.enabled = false;
        _muted.Add(c);
    }

    void Restore()
    {
        foreach (var r in _off) if (r) r.forceRenderingOff = false;
        _off.Clear();
        foreach (var c in _muted) if (c) c.enabled = true;
        _muted.Clear();
        _seen.Clear();
        _go = null;
        _actor = null;
    }

    // Taken back by the game: switched off, destroyed, or already handed to another cannibal.
    bool Gone => !_go || !_go.activeInHierarchy || Reused();

    // The cryptid is done with this body. Put back now if the game already took it, else once it does.
    public void Release()
    {
        if (!_go || !_go.activeInHierarchy) { Restore(); return; }
        _key = KeyOf(_actor);
        if (!Parked.Contains(this)) Parked.Add(this);
    }

    static readonly List<Cloak> Parked = new();
    static float _next;

    // Four times a second (from Core): bodies the game has taken back are put back as they were.
    public static void Sweep(bool all = false)
    {
        if (!all && Time.time < _next) return;
        _next = Time.time + 0.25f;
        for (var i = Parked.Count - 1; i >= 0; i--)
        {
            var c = Parked[i];
            if (!all && !c.Gone) continue;
            // Leaving the world: the pooled bodies go back as they were, ready for the next session.
            c.Restore();
            Parked.RemoveAt(i);
        }
    }
}
