using System.Collections;
using RedLoader;
using Sons.Items.Core;
using Sons.Weapon;
using SonsSdk;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// The split attack, as every machine sees it: a black orb hangs ten metres above where he stood,
// his copies walk at the players, and each copy that dies is pulled up into the orb.
public static class Clones
{
    public static readonly Dictionary<int, Slender> Known = new();
    static GameObject _orb;
    public static bool HasOrb => _orb;
    public static Vector3 OrbPos;
    static LineRenderer _ring;

    public static void Orb(Vector3 at)
    {
        if (_orb) Object.Destroy(_orb);
        OrbPos = at;
        _orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        _orb.name = "CryptidsOrb";
        Object.DontDestroyOnLoad(_orb);
        Object.Destroy(_orb.GetComponent<Collider>());
        _orb.transform.position = at;
        _orb.transform.localScale = Vector3.one;
        var line = ItemDatabaseManager.ItemById(474)._heldPrefab.GetComponent<RangedWeapon>()._trajectoryPathPrefab.GetComponent<LineRenderer>();
        var m = new Material(line.sharedMaterial) { name = "CryptidsOrbMat" };
        m.SetColor("_UnlitColor", Color.black);
        _orb.GetComponent<MeshRenderer>().sharedMaterial = m;
        // Pitch black is invisible against the night sky, so it bleeds a dim red glow and crackles.
        var light = new GameObject("Glow").AddComponent<Light>();
        light.transform.SetParent(_orb.transform, false);
        light.type = LightType.Point;
        light.range = 35;
        light.intensity = 4;
        light.color = new Color(0.9f, 0.08f, 0.05f);
        light.shadows = LightShadows.None;
        Glow(light, 3500);
        var arcs = new List<LineRenderer>();
        for (var i = 0; i < 9; i++)
        {
            var l = Object.Instantiate(line.gameObject).GetComponent<LineRenderer>();
            l.transform.SetParent(_orb.transform, false);
            l.useWorldSpace = true;
            l.widthMultiplier = 0.06f;
            l.positionCount = 6;
            l.textureMode = LineTextureMode.Stretch;
            Solid(l, new Color(3.5f, 0.15f, 0.08f, 1f));
            arcs.Add(l);
        }
        // A thin red corona around the black disc, always turned to the camera, like an eclipse.
        var ring = Object.Instantiate(line.gameObject).GetComponent<LineRenderer>();
        ring.transform.SetParent(_orb.transform, false);
        ring.useWorldSpace = true;
        ring.textureMode = LineTextureMode.Stretch;
        ring.loop = true;
        ring.positionCount = 32;
        ring.widthMultiplier = 0.09f;
        Solid(ring, new Color(5f, 0.25f, 0.1f, 1f));
        _ring = ring;
        Core.Coro(Pulse(_orb, light, arcs), () => _orb).RunCoro();
    }

    // The borrowed line material is the dashed aim trajectory: give it a plain white map so lines read solid.
    public static void Solid(LineRenderer l, Color c)
    {
        var m = l.material;
        m.SetTexture("_UnlitColorMap", Texture2D.whiteTexture);
        m.SetColor("_UnlitColor", c);
        l.textureMode = LineTextureMode.Stretch;
    }

    // HDRP lights want physical units; the plain Light.intensity barely registers.
    public static void Glow(Light light, float lumen)
    {
        var hd = light.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>() ?? light.gameObject.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();
        hd.SetIntensity(lumen, UnityEngine.Rendering.HighDefinition.LightUnit.Lumen);
    }

    static IEnumerator Pulse(GameObject orb, Light light, List<LineRenderer> arcs)
    {
        var next = 0f;
        while (orb)
        {
            var k = Mathf.Sin(Time.time * 3.1f);
            orb.transform.localScale = Vector3.one * (1 + k * 0.06f);
            Glow(light, 3500f + k * 1000f + Random.Range(-150f, 150f));
            var cam = TheForest.Utils.LocalPlayer.MainCamTr;
            if (_ring && cam)
            {
                var c0 = orb.transform.position;
                var z = (cam.position - c0).normalized;
                var x = Vector3.Cross(z, Vector3.up).normalized;
                if (x.sqrMagnitude < 0.01f) x = Vector3.right;
                var y = Vector3.Cross(x, z);
                var rad = 0.56f * (1 + k * 0.06f);
                for (var i = 0; i < 32; i++)
                {
                    var a = i / 32f * Mathf.PI * 2;
                    _ring.SetPosition(i, c0 + (x * Mathf.Cos(a) + y * Mathf.Sin(a)) * rad + z * 0.05f);
                }
                _ring.widthMultiplier = 0.07f + 0.04f * (k * 0.5f + 0.5f);
            }
            if (Time.time >= next)
            {
                // Short jagged arcs leaping off the surface, redrawn a dozen times a second.
                next = Time.time + 0.08f;
                var c = orb.transform.position;
                foreach (var l in arcs)
                {
                    var dir = Random.onUnitSphere;
                    var len = Random.Range(0.8f, 2.6f);
                    for (var i = 0; i < 6; i++)
                    {
                        var t = i / 5f;
                        var p = c + dir * (0.5f + len * t);
                        if (i > 0) p += Random.insideUnitSphere * 0.18f;
                        l.SetPosition(i, p);
                    }
                    l.enabled = Random.value < 0.75f;
                }
            }
            yield return null;
        }
    }

    public static void EndOrb()
    {
        if (_orb) Object.Destroy(_orb);
        _orb = null;
        foreach (var s in Known.Values) s?.Forget();
        Known.Clear();
        _finding.Clear();
    }

    // Client: skin the host's copy once its actor has arrived over the network.
    public static void Add(int index, ulong netId)
    {
        if (!Net.Client) return;
        // Already dressed (the host repeats this while the split lasts).
        if (netId == 0) return;
        if (Known.TryGetValue(index, out var k) && k != null && k.A && Net.IdOf(k.A) == netId) return;
        // A newer id for the same copy replaces a search still running for an older one.
        if (_finding.TryGetValue(index, out var cur) && cur == netId) return;
        _finding[index] = netId;
        Core.Coro(Find(index, netId), () => Core.InGame).RunCoro();
    }

    static readonly Dictionary<int, ulong> _finding = new();
    static IEnumerator Find(int index, ulong netId)
    {
        // Every frame: the plain cannibal must not show for even a moment once it has arrived.
        for (var t = 0f; t < 10; t += Time.deltaTime)
        {
            if (!_finding.TryGetValue(index, out var want) || want != netId) yield break;
            if (Net.Find<Sons.Ai.Vail.VailActor>(netId) is { } a && a)
            {
                if (Known.TryGetValue(index, out var old) && old != null) old.Forget();
                Known[index] = Slender.Copy(a);
                break;
            }
            yield return null;
        }
        if (_finding.TryGetValue(index, out var w) && w == netId) _finding.Remove(index);
    }

    // The copy goes limp and is dragged up into the orb, shrinking, then is gone.
    public static void Die(int index)
    {
        if (!Known.TryGetValue(index, out var s) || s == null) return;
        Known.Remove(index);
        if (!s.A) return;
        var at = s.A.transform.position;
        var ghost = s.Phantom(at, s.A.transform.rotation);
        s.Forget();
        Audio.Play(Audio.Thump, 0.7f);
        if (ghost) Core.Coro(Rise(ghost, at), () => ghost).RunCoro();
    }

    static IEnumerator Rise(GameObject g, Vector3 from)
    {
        var to = OrbPos;
        var spin = new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f)).normalized * Random.Range(200f, 360f);
        var t = 0f;
        // A beat limp on the spot, then pulled up.
        yield return new WaitForSeconds(0.3f);
        while (g && t < 1)
        {
            t += Time.deltaTime / 1.3f;
            var k = t * t;
            g.transform.position = Vector3.Lerp(from, to, k) + Vector3.up * Mathf.Sin(t * Mathf.PI) * 1.5f;
            g.transform.Rotate(spin * Time.deltaTime, Space.World);
            g.transform.localScale = Vector3.one * Mathf.Lerp(1, 0.05f, k);
            yield return null;
        }
        if (g) Object.Destroy(g);
    }

    public static void Late()
    {
        foreach (var s in Known.Values) s?.Late();
    }
}
