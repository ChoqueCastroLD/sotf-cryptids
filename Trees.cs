using System.Collections;
using RedLoader;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// Falling trees, played the same on every machine from a position the host sends.
// A real forest tree is never cut: it is hidden, a stripped copy falls in its place, and after a while
// the log sinks away and the real tree is back. Nothing here is saved.
public static class Trees
{
    class Real { public Transform Root; public List<Renderer> Rs = new(); public List<Collider> Cs = new(); }

    static readonly List<GameObject> _copies = new();
    static readonly List<Real> _hidden = new();
    static readonly List<GameObject> _ring = new();
    static GameObject _hold;
    static int _gen;

    // Root of a pooled forest tree, from one of its trunk colliders.
    public static Transform TreeOf(Collider c)
    {
        if (!c || !c.name.StartsWith("_Tree")) return null;
        var t = c.transform;
        while (t && !(t.name.StartsWith("Tree") && t.name.Contains("(Clone)"))) t = t.parent;
        return t;
    }

    // Standing forest trees near a point, nearest first.
    public static List<Transform> Around(Vector3 at, float r)
    {
        var seen = new HashSet<IntPtr>();
        var list = new List<Transform>();
        foreach (var c in Physics.OverlapSphere(at + Vector3.up, r, ~0, QueryTriggerInteraction.Ignore))
            if (TreeOf(c) is { } t && seen.Add(t.Pointer)) list.Add(t);
        return list.OrderBy(t => Core.Flat(t.position - at).sqrMagnitude).ToList();
    }

    public static Transform Find(Vector3 at, float r) => Around(at, r).FirstOrDefault(t => Core.Flat(t.position - at).magnitude <= r);

    public static float Height(Transform root)
    {
        var top = 0f;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
            if (r.enabled && r.name.Contains("Renderable")) top = Mathf.Max(top, r.bounds.max.y - root.position.y);
        return top > 2 ? top : 15;
    }

    // A copy with nothing of the game's left on it: no pooling, no cutting, no season swaps.
    static GameObject Copy(Transform src, string name)
    {
        if (!_hold) { _hold = new GameObject("CryptidsTreeHold"); _hold.SetActive(false); Object.DontDestroyOnLoad(_hold); }
        // Made under an inactive parent, so none of the game's scripts on it ever wake up.
        var go = Object.Instantiate(src.gameObject, _hold.transform);
        go.name = name;
        foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true)) try { Object.DestroyImmediate(b); } catch { }
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) if (r.name.Contains("Shadow") || r.name.Contains("Snow") || r.name.Contains("Vines")) r.enabled = false;
        go.SetActive(false);
        go.transform.SetParent(null, false);
        go.transform.SetPositionAndRotation(src.position, src.rotation);
        go.transform.localScale = src.lossyScale;
        _copies.Add(go);
        return go;
    }

    static Real Hide(Transform root)
    {
        var real = new Real { Root = root };
        foreach (var r in root.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; real.Rs.Add(r); }
        foreach (var c in root.GetComponentsInChildren<Collider>()) if (c.enabled) { c.enabled = false; real.Cs.Add(c); }
        _hidden.Add(real);
        return real;
    }

    static void Restore(Real real)
    {
        if (real == null) return;
        foreach (var r in real.Rs) if (r) r.enabled = true;
        foreach (var c in real.Cs) if (c) c.enabled = true;
        _hidden.Remove(real);
    }

    // He cuts the tree standing at this point: it falls toward the given heading.
    public static void Fell(Vector3 at, float yaw)
    {
        var root = Find(at, 3f);
        if (!root) { Core.Log($"fell: no tree at {at}"); return; }
        var go = Copy(root, "CryptidsFelled");
        var real = Hide(root);
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        go.SetActive(true);
        var g = _gen;
        Core.Coro(Topple(go, Quaternion.Euler(0, yaw, 0) * Vector3.forward, 0, true, 28, real), () => Core.InGame && g == _gen).RunCoro();
    }

    // His shield: trees burst out of the ground in a tight ring around him.
    public static void Ring(Vector3 center, float radius, int n)
    {
        EndRing(false);
        var src = Find(center, 40);
        for (var i = 0; i < n; i++)
        {
            var dir = Quaternion.Euler(0, i * 360f / n, 0) * Vector3.forward;
            var p = center + dir * radius;
            p.y = Core.TerrainY(p);
            var rot = Quaternion.Euler(0, Random.Range(0f, 360f), 0);
            GameObject go;
            if (src) { go = Copy(src, "CryptidsRing"); go.transform.SetPositionAndRotation(p, rot); go.transform.localScale = src.lossyScale * 0.8f; go.SetActive(true); }
            else go = Props.Oak(p, rot, 0.8f, null, false);
            if (!go) continue;
            if (!_copies.Contains(go)) _copies.Add(go);
            _ring.Add(go);
            var g = _gen;
            Core.Coro(Rise(go, i * 0.06f), () => Core.InGame && g == _gen).RunCoro();
        }
        Audio.Play(Audio.Thump, 1f, center);
        if (LocalPlayer.Transform && Vector3.Distance(LocalPlayer.Transform.position, center) < 30) LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.8f);
        // If the host's order to drop them never comes, they still fall.
        var gg = _gen;
        Core.Coro(RingTimeout(center), () => Core.InGame && gg == _gen).RunCoro();
    }

    static IEnumerator RingTimeout(Vector3 center)
    {
        var mine = new List<GameObject>(_ring);
        yield return new WaitForSeconds(40);
        if (_ring.Count > 0 && _ring.SequenceEqual(mine)) EndRing(true, center);
    }

    // The ring is cut all at once: every tree falls outward.
    public static void EndRing(bool fall, Vector3 center = default)
    {
        var g = _gen;
        var i = 0;
        foreach (var go in _ring)
        {
            if (!go) continue;
            if (!fall) { _copies.Remove(go); Object.Destroy(go); continue; }
            var dir = Core.Flat(go.transform.position - center);
            dir = dir.sqrMagnitude < 0.01f ? Vector3.forward : dir.normalized;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            Core.Coro(Topple(go, dir, i++ * 0.08f, i == 1, 14, null), () => Core.InGame && g == _gen).RunCoro();
        }
        _ring.Clear();
    }

    static IEnumerator Rise(GameObject go, float delay)
    {
        var t = go.transform;
        var end = t.position;
        var start = end - Vector3.up * 14;
        t.position = start;
        if (delay > 0) yield return new WaitForSeconds(delay);
        for (var k = 0f; k < 1 && go; k += Time.deltaTime / 1.1f)
        {
            t.position = Vector3.Lerp(start, end, 1 - (1 - k) * (1 - k)) + new Vector3(Random.Range(-0.05f, 0.05f), 0, Random.Range(-0.05f, 0.05f));
            yield return null;
        }
        if (go) t.position = end;
    }

    // Three blows of the axe and a shiver, then it goes over and hits the ground.
    static IEnumerator Topple(GameObject go, Vector3 dir, float delay, bool chops, float stay, Real real)
    {
        var t = go.transform;
        var p0 = t.position;
        var r0 = t.rotation;
        var axis = Vector3.Cross(Vector3.up, dir).normalized;
        if (delay > 0) yield return new WaitForSeconds(delay);
        if (chops)
            for (var i = 0; i < 3; i++)
            {
                Audio.Play(Audio.Thump, 0.9f, p0);
                for (var k = 0f; k < 0.3f && go; k += Time.deltaTime)
                {
                    t.rotation = Quaternion.AngleAxis(Mathf.Sin(k * 60) * 1.2f * (1 - k / 0.3f), axis) * r0;
                    yield return null;
                }
            }
        for (var k = 0f; k < 1 && go; k += Time.deltaTime / 2.1f)
        {
            t.rotation = Quaternion.AngleAxis(87 * Mathf.Pow(k, 2.4f), axis) * r0;
            yield return null;
        }
        if (!go) { Restore(real); yield break; }
        Audio.Play(Audio.Thump, 1f, p0 + dir * 6);
        if (LocalPlayer.Transform && Vector3.Distance(LocalPlayer.Transform.position, p0 + dir * 6) < 25) LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.9f);
        // A small bounce as the crown hits.
        for (var k = 0f; k < 1 && go; k += Time.deltaTime / 0.45f)
        {
            t.rotation = Quaternion.AngleAxis(87 - Mathf.Sin(k * Mathf.PI) * 4, axis) * r0;
            yield return null;
        }
        yield return new WaitForSeconds(stay);
        for (var k = 0f; k < 1 && go; k += Time.deltaTime / 2.5f)
        {
            t.position = p0 - Vector3.up * 3 * k;
            yield return null;
        }
        if (go) { _copies.Remove(go); Object.Destroy(go); }
        Restore(real);
    }

    // When the trunk lands, where does it lie: base, heading and length.
    public static float FallSecs(bool chops) => (chops ? 0.9f : 0) + 2.1f;

    public static void Clear()
    {
        _gen++;
        foreach (var go in _copies) if (go) Object.Destroy(go);
        _copies.Clear();
        _ring.Clear();
        foreach (var r in _hidden.ToArray()) Restore(r);
        _hidden.Clear();
    }

    // Positions travel in the effect's player field: two floats packed into one ulong.
    public static ulong Pack(Vector3 p) => ((ulong)(uint)BitConverter.SingleToInt32Bits(p.x) << 32) | (uint)BitConverter.SingleToInt32Bits(p.z);

    public static Vector3 Unpack(ulong v)
    {
        var p = new Vector3(BitConverter.Int32BitsToSingle((int)(uint)(v >> 32)), 0, BitConverter.Int32BitsToSingle((int)(uint)v));
        p.y = Core.TerrainY(p);
        return p;
    }
}
