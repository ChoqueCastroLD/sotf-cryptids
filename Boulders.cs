using RedLoader;
using System.Collections;
using Sons.Ai.Vail;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

public enum Chunk : byte { Rock, Earth, Log, Tree, Deer, Cannibal }

// What the Bigfoot throws, and the ground he shakes. All of it is played on every machine from what the host sends;
// each machine only checks its own player for hits, and moves only that player.
// Thrown things never stop: they go through trees (which break), fences and walls, until they hit the ground.
// They can be dodged, never blocked. A hit throws the player 5 m and the chunk bursts into pieces of what it was.
public static class Boulders
{
    static readonly List<GameObject> _live = new();
    static Material _rock, _earth, _wood;
    static Mesh _lump;
    static int _gen;
    static float _nextHit;
    static bool _scanned;

    // Materials from the world around: a real rock's, a real dirt's. Looked up once per fight.
    public static void Prepare()
    {
        if (_scanned) return;
        _scanned = true;
        try
        {
            // The loaded materials, not every renderer in the world (that froze the game for a second or two): the ones
            // known to look right by name, else the first that sounds right.
            var all = Resources.FindObjectsOfTypeAll<Material>();
            foreach (var m in all)
            {
                if (!m) continue;
                var n = m.name;
                if (!_rock && n.StartsWith("SmallRiverRockA")) _rock = m;
                else if (!_earth && n == "MudDirtAnimatedMaterial") _earth = m;
                else if (!_wood && n.StartsWith("TreeBirchBark")) _wood = m;
                if (_rock && _earth && _wood) break;
            }
            if (!(_rock && _earth && _wood)) foreach (var m in all)
            {
                if (_rock && _earth && _wood) break;
                if (!m) continue;
                var n = m.name.ToLowerInvariant();
                if (!_rock && (n.Contains("rock") || n.Contains("boulder") || n.Contains("cliff")) && !n.Contains("moss")) _rock = m;
                else if (!_earth && (n.Contains("dirt") || n.Contains("mud") || n.Contains("soil"))) _earth = m;
                else if (!_wood && (n.Contains("bark") || n.Contains("log") || n.Contains("trunk")) && !n.Contains("leaf") && !n.Contains("snow")) _wood = m;
            }
        }
        catch (System.Exception e) { Core.Err(e); }
        Core.Log($"boulder mats rock={(_rock ? _rock.name : "none")} earth={(_earth ? _earth.name : "none")} wood={(_wood ? _wood.name : "none")}");
    }

    static Material Tinted(Material src, Color c)
    {
        var m = src ? new Material(src) : null;
        if (!m)
        {
            var any = _rock ? _rock : _earth;
            if (!any) return null;
            m = new Material(any);
            if (m.HasProperty("_BaseColorMap")) m.SetTexture("_BaseColorMap", null);
        }
        if (!src && m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        return m;
    }

    static Material Mat(Chunk k)
    {
        switch (k)
        {
            case Chunk.Rock: return _rock ??= Tinted(null, new Color(0.42f, 0.41f, 0.39f));
            case Chunk.Earth: return _earth ??= Tinted(null, new Color(0.26f, 0.18f, 0.11f));
            default: return _wood ??= Tinted(null, new Color(0.3f, 0.21f, 0.14f));
        }
    }

    // A rough lump: a sphere pushed in and out by noise.
    static Mesh Lump()
    {
        if (_lump) return _lump;
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        var src = go.GetComponent<MeshFilter>().sharedMesh;
        var v = src.vertices;
        for (var i = 0; i < v.Length; i++)
        {
            var p = v[i];
            var n = Mathf.PerlinNoise(p.x * 3 + 7, p.y * 3 + p.z * 2 + 3) * 0.55f + Mathf.PerlinNoise(p.z * 7, p.x * 7) * 0.2f;
            v[i] = p * (0.7f + n);
        }
        _lump = new Mesh { name = "CryptidsLump", vertices = v, triangles = src.triangles, uv = src.uv };
        _lump.RecalculateNormals();
        _lump.RecalculateBounds();
        Object.Destroy(go);
        return _lump;
    }

    static GameObject Piece(Chunk k, float size)
    {
        var go = new GameObject("CryptidsChunk");
        go.AddComponent<MeshFilter>().sharedMesh = Lump();
        go.AddComponent<MeshRenderer>().sharedMaterial = Mat(k);
        go.transform.localScale = new Vector3(size, size * Random.Range(0.6f, 0.9f), size * Random.Range(0.8f, 1.1f));
        return go;
    }

    // A dead body for him to throw: the pose of a real one nearby, baked into a still mesh.
    // Bodies too far to be drawn have nothing to bake; failing all, his own hidden body is a cannibal, shrunk to a man's size.
    static GameObject Corpse(Chunk k)
    {
        var want = k == Chunk.Deer ? VailActorClassId.Animal : VailActorClassId.Cannibal;
        var me = Core.Self ? LocalPlayer.Transform.position : Bigfoot.Local != null && Bigfoot.Local.A ? Bigfoot.Local.Pos : Vector3.zero;
        var near = new List<VailActor>();
        foreach (var a in VailActorManager.GetActiveActors())
        {
            if (!a || a.ClassId != want || Bigfoot.Local != null && a.Pointer == Bigfoot.Local.Ptr || Slender.Local != null && a.Pointer == Slender.Local.Ptr) continue;
            if (k == Chunk.Deer && a.TypeId != VailActorTypeId.Deer && a.TypeId != VailActorTypeId.Moose) continue;
            near.Add(a);
        }
        foreach (var a in near.OrderBy(a => (a.transform.position - me).sqrMagnitude).Take(4))
            if (Bake(a, false) is { } go) return go;
        return Bigfoot.Local != null && Bigfoot.Local.A ? Bake(Bigfoot.Local.A, true) : null;
    }

    static GameObject Bake(VailActor src, bool own)
    {
        var go = new GameObject("CryptidsCorpse");
        var top = 0f;
        foreach (var smr in src.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (!smr.gameObject.activeInHierarchy || (!own && !smr.enabled)) continue;
            // Slender's copies are cannibals too: never thrown.
            if (smr.name.StartsWith("Slender")) { Object.Destroy(go); return null; }
            if (own && (Bigfoot.Local.M == null || smr.transform.IsChildOf(Bigfoot.Local.M.Root.transform) || !smr.name.StartsWith("C1:"))) continue;
            var m = new Mesh();
            smr.BakeMesh(m);
            var part = new GameObject(smr.name);
            part.transform.SetParent(go.transform, false);
            part.transform.position = smr.transform.position - src.transform.position;
            part.transform.rotation = smr.transform.rotation;
            part.AddComponent<MeshFilter>().sharedMesh = m;
            part.AddComponent<MeshRenderer>().sharedMaterials = smr.sharedMaterials;
            top = Mathf.Max(top, m.bounds.max.y + part.transform.localPosition.y);
        }
        if (go.transform.childCount == 0) { Object.Destroy(go); return null; }
        // A man-sized body whatever the source's scale.
        if (own && top > 0.5f) go.transform.localScale = Vector3.one * Mathf.Clamp(1.9f / top, 0.2f, 1.5f);
        return go;
    }

    // The tree a thrown tree is copied from: the nearest one, found once and kept while it stands.
    static Transform _treeSrc;

    static Transform TreeSource(Vector3 at)
    {
        if (_treeSrc && _treeSrc.gameObject.activeInHierarchy && Core.Flat(_treeSrc.position - at).magnitude < 150) return _treeSrc;
        _treeSrc = Trees.Around(at, 25).FirstOrDefault() ?? Trees.Around(at, 60).FirstOrDefault();
        return _treeSrc;
    }

    // Shared by every flying thing's tree check.
    internal static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Collider> Near = new(48);

    static GameObject Make(Chunk k, Vector3 at)
    {
        GameObject go = null;
        switch (k)
        {
            case Chunk.Rock: go = Piece(k, Random.Range(1.4f, 1.9f)); break;
            case Chunk.Earth:
                go = Piece(k, 1.9f);
                for (var i = 0; i < 4; i++)
                {
                    var s = Piece(Chunk.Rock, 0.4f);
                    s.transform.SetParent(go.transform, false);
                    s.transform.localPosition = Random.onUnitSphere * 0.45f;
                }
                break;
            case Chunk.Log:
            case Chunk.Tree:
                if (TreeSource(at) is { } t)
                {
                    go = Trees.CopyOf(t, "CryptidsThrownTree");
                    foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                    go.transform.localScale = t.lossyScale * (k == Chunk.Log ? 0.28f : 0.5f);
                    go.SetActive(true);
                }
                break;
            case Chunk.Deer:
            case Chunk.Cannibal:
                go = Corpse(k);
                break;
        }
        go ??= Piece(Chunk.Rock, 1.6f);
        go.transform.position = at;
        _live.Add(go);
        return go;
    }

    // Torn out of the ground before a throw: it starts buried in front of him, the earth bursts, and it rises into his
    // hand over the lift, then waits there for the throw (or crumbles if the throw never comes).
    static GameObject _pulled;
    static Chunk _pulledKind;

    public static void Pull(Vector3 ground, Chunk k, float secs, Func<Vector3> hand)
    {
        Prepare();
        Drop();
        ground.y = Core.TerrainY(ground);
        var big = k is Chunk.Tree ? 2.5f : k is Chunk.Log ? 1.6f : 1f;
        var go = Make(k, ground + Vector3.down * big);
        _pulled = go;
        _pulledKind = k;
        Burst(ground, Chunk.Earth, 0.5f);
        var g = _gen;
        Core.Coro(Rise(go, ground, big, Mathf.Max(secs, 0.3f), hand), () => Core.InGame && g == _gen).RunCoro();
    }

    static IEnumerator Rise(GameObject go, Vector3 ground, float big, float secs, Func<Vector3> hand)
    {
        var start = go.transform.position;
        var rot0 = go.transform.rotation;
        var tilt = Quaternion.Euler(Random.Range(-25f, 25f), Random.Range(0, 360f), Random.Range(-25f, 25f));
        var dust = 0f;
        for (var t = 0f; go && _pulled == go && t < secs; t += Time.deltaTime)
        {
            var u = t / secs;
            // Slow at first, wrenched loose, then quick up to the hand.
            var e = u * u * (3 - 2 * u);
            go.transform.position = Vector3.Lerp(start, hand(), e) + Random.insideUnitSphere * (0.06f * (1 - u));
            go.transform.rotation = Quaternion.Slerp(rot0, tilt * rot0, e);
            if ((dust += Time.deltaTime) > 0.5f && u < 0.6f) { dust = 0; Burst(ground, Chunk.Earth, 0.15f); }
            yield return null;
        }
        // Held until the throw takes it.
        for (var t = 0f; go && _pulled == go && t < 4; t += Time.deltaTime)
        {
            go.transform.position = hand();
            yield return null;
        }
        if (go && _pulled == go) { Burst(go.transform.position, _pulledKind, 0.6f); Drop(); }
    }

    // He reels with a piece in his hand: it breaks apart there.
    public static void Crumble()
    {
        if (_pulled) Burst(_pulled.transform.position, _pulledKind, 0.5f);
        Drop();
    }

    // A pulled piece that will not be thrown.
    static void Drop()
    {
        if (!_pulled) { _pulled = null; return; }
        _live.Remove(_pulled);
        Object.Destroy(_pulled);
        _pulled = null;
    }

    // The host's throw: from his hand toward a point, landing there after the given flight time, then on until the ground.
    public static void Throw(Vector3 from, Vector3 target, Chunk k, float secs)
    {
        Prepare();
        GameObject go;
        if (_pulled && _pulledKind == k) { go = _pulled; go.transform.position = from; _pulled = null; }
        else { Drop(); go = Make(k, from); }
        Core.Log($"throw {k} {go.name} {Vector3.Distance(from, target):0} m");
        var g = _gen;
        Core.Coro(Fly(go, from, target, k, secs), () => Core.InGame && g == _gen).RunCoro();
    }

    const float G = 9.81f;

    static IEnumerator Fly(GameObject go, Vector3 from, Vector3 target, Chunk k, float secs)
    {
        var vel = (target - from) / secs + Vector3.up * (0.5f * G * secs);
        var spin = Random.onUnitSphere * Random.Range(160f, 320f);
        var rot0 = go.transform.rotation;
        var p = from;
        var big = k is Chunk.Tree ? 2.4f : k is Chunk.Log ? 1.6f : 1.3f;
        var hitMe = false;
        var smashed = false;
        var frame = 0;
        for (var t = 0f; t < 6 && go; t += Time.deltaTime)
        {
            var dt = Time.deltaTime;
            vel += Vector3.down * G * dt;
            p += vel * dt;
            go.transform.position = p;
            go.transform.rotation = Quaternion.Euler(spin * t) * rot0;
            // Trees in its path burst and fall; nothing slows it.
            // (One tree per throw, looked for every third frame.)
            if (!smashed && ++frame % 3 == 0)
            {
                var n = Physics.OverlapSphereNonAlloc(p, big, Near, ~0, QueryTriggerInteraction.Ignore);
                for (var i = 0; i < n && !smashed; i++)
                    if (Trees.TreeOf(Near[i]) is { } tr) { smashed = true; if (Trees.Thrown.Take()) Trees.Smash(tr, Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg); }
            }
            if (!hitMe && Core.Self && Vector3.Distance(LocalPlayer.Transform.position + Vector3.up, p) < big + 0.6f)
            {
                hitMe = true;
                Hit(Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg, 5, k is Chunk.Tree ? 30 : 24);
                Burst(p, k, 0.5f);
            }
            if (p.y < Core.TerrainY(p) + 0.2f && t > 0.2f) break;
            yield return null;
        }
        if (!go) yield break;
        Burst(p, k, 1);
        _live.Remove(go);
        Object.Destroy(go);
    }

    // The local player is struck: thrown back on the ground. One blow at a time.
    public static void Hit(float yaw, float dist, int damage)
    {
        if (Time.time < _nextHit || Dread.Down || Fling.Flying) return;
        _nextHit = Time.time + 1.2f;
        Fling.Knock(yaw, dist, damage, false);
    }

    // It breaks into pieces of what it was: stones, clods, splinters, a body that drops.
    public static void Burst(Vector3 at, Chunk k, float amount)
    {
        // (Only something to see: a server skips it.)
        if (Core.Ds) return;
        Prepare();
        Audio.Play(Audio.Thump, 1f, at);
        if (LocalPlayer.Transform && Vector3.Distance(LocalPlayer.Transform.position, at) < 22) LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.6f);
        var n = Mathf.Max(1, (int)(8 * amount));
        var mat = k is Chunk.Deer or Chunk.Cannibal ? Mat(Chunk.Earth) : Mat(k);
        for (var i = 0; i < n; i++)
        {
            GameObject go;
            if (k is Chunk.Log or Chunk.Tree or Chunk.Deer or Chunk.Cannibal && i % 2 == 0)
            {
                go = Piece(Chunk.Log, 1);
                go.transform.localScale = new Vector3(0.09f, 0.09f, Random.Range(0.5f, 1.3f));
            }
            else go = Piece(Chunk.Rock, Random.Range(0.15f, 0.45f) * (k == Chunk.Rock ? 1.3f : 1));
            go.GetComponent<MeshRenderer>().sharedMaterial = k is Chunk.Log or Chunk.Tree ? Mat(Chunk.Log) : mat;
            go.transform.position = at + Random.insideUnitSphere * 0.6f + Vector3.up * 0.3f;
            go.transform.rotation = Random.rotation;
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var rb = go.AddComponent<Rigidbody>();
            go.AddComponent<SphereCollider>().radius = 0.4f;
            rb.velocity = (Random.onUnitSphere + Vector3.up * 1.2f) * Random.Range(3f, 8f);
            rb.angularVelocity = Random.onUnitSphere * 10;
            _live.Add(go);
            var g = _gen;
            Core.Coro(Fade(go, Random.Range(2f, 3.5f)), () => Core.InGame && g == _gen).RunCoro();
        }
    }

    static IEnumerator Fade(GameObject go, float secs)
    {
        yield return new WaitForSeconds(secs);
        var s0 = go ? go.transform.localScale : Vector3.one;
        for (var k = 0f; k < 1 && go; k += Time.deltaTime / 0.8f)
        {
            go.transform.localScale = s0 * (1 - k);
            yield return null;
        }
        if (go) { _live.Remove(go); Object.Destroy(go); }
    }

    // He lands or slams: everyone within the radius goes down, the ground shakes much further.
    public static void Quake(Vector3 at, float radius, int damage)
    {
        Audio.Play(Audio.Thump, 1.4f, at);
        Audio.Play(Audio.Thunder, 0.5f, at);
        Burst(at, Chunk.Earth, 0.8f);
        if (!Core.Self) return;
        var me = LocalPlayer.Transform.position;
        var d = Vector3.Distance(Core.Flat(me), Core.Flat(at));
        if (d < 45) LocalPlayer.CameraShakeRadius(me, 5, Mathf.Lerp(2f, 0.4f, d / 45));
        if (d < radius && Mathf.Abs(me.y - at.y) < 4)
        {
            var away = Core.Flat(me - at);
            var yaw = away.sqrMagnitude < 0.01f ? Random.Range(0, 360f) : Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg;
            Hit(yaw, 2.5f, damage);
        }
    }

    public static void Clear()
    {
        _gen++;
        foreach (var go in _live) if (go) Object.Destroy(go);
        _live.Clear();
    }
}
