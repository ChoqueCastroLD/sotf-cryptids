using RedLoader;
using System.Collections;
using SonsSdk;
using Sons.Items.Core;
using Sons.Weapon;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// When he dies the sky answers: a bolt drops on him, the forest goes white for an instant, then thunder.
public static class Lightning
{
    public static void Strike(Vector3 at)
    {
        var root = new GameObject("CryptidsBolt");
        Object.DontDestroyOnLoad(root);
        // The bolt itself: a jagged white line from the clouds to his body, plus a thinner fork.
        Bolt(root, at + new Vector3(Random.Range(-15f, 15f), 120, Random.Range(-15f, 15f)), at, 0.55f, 14);
        Bolt(root, at + new Vector3(Random.Range(-6f, 6f), 45, Random.Range(-6f, 6f)), at + Vector3.up * 1.5f, 0.2f, 8);
        var light = new GameObject("Flash").AddComponent<Light>();
        light.transform.SetParent(root.transform, false);
        light.transform.position = at + Vector3.up * 6;
        light.type = LightType.Point;
        light.range = 120;
        Clones.Glow(light, 60000);
        light.color = new Color(0.85f, 0.9f, 1f);
        light.shadows = LightShadows.None;
        Core.Coro(Fade(root, light), () => root).RunCoro();
        var d = LocalPlayer.Transform ? Vector3.Distance(LocalPlayer.Transform.position, at) : 50;
        LocalPlayer.CameraShakeRadius(at, 60, Mathf.Lerp(1.2f, 0.3f, d / 60));
        Dread.Burst(0.5f);
        Audio.Play(Audio.Thunder, Mathf.Lerp(1f, 0.45f, Mathf.Clamp01(d / 150)));
    }

    static IEnumerator Fade(GameObject root, Light light)
    {
        // Two flickers, then it fades out.
        var lines = root.GetComponentsInChildren<LineRenderer>();
        foreach (var (on, wait) in new[] { (true, 0.08f), (false, 0.06f), (true, 0.12f) })
        {
            light.enabled = on;
            foreach (var l in lines) l.enabled = on;
            yield return new WaitForSeconds(wait);
        }
        for (var t = 0f; t < 0.6f; t += Time.deltaTime)
        {
            var k = 1 - t / 0.6f;
            Clones.Glow(light, 60000 * k);
            foreach (var l in lines) l.widthMultiplier *= 0.93f;
            yield return null;
        }
        Object.Destroy(root);
    }

    static void Bolt(GameObject root, Vector3 from, Vector3 to, float width, int segs)
    {
        var line = Object.Instantiate(ItemDatabaseManager.ItemById(474)._heldPrefab.GetComponent<RangedWeapon>()._trajectoryPathPrefab).GetComponent<LineRenderer>();
        line.transform.SetParent(root.transform, false);
        line.useWorldSpace = true;
        line.widthCurve = new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(1, 1));
        line.widthMultiplier = width;
        line.positionCount = segs + 1;
        Clones.Solid(line, new Color(4f, 4.2f, 5f, 1f));
        for (var i = 0; i <= segs; i++)
        {
            var k = (float)i / segs;
            var p = Vector3.Lerp(from, to, k);
            if (i > 0 && i < segs) p += new Vector3(Random.Range(-1f, 1f), 0, Random.Range(-1f, 1f)) * (4 * (1 - k) + 0.6f);
            line.SetPosition(i, p);
        }
    }
}
