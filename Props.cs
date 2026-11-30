using UnityEngine;
using Object = UnityEngine.Object;

namespace Cryptids;

// Copies of the game's own props with nothing left that lets them be cut, swapped or pooled.
public static class Props
{
    static GameObject _oakSrc;
    static Material[] _gray;

    static float _nextOakTry, _oakWait = 30;
    static GameObject OakSource()
    {
        if (_oakSrc) return _oakSrc;
        // A full search of loaded meshes is costly: rare, and rarer each time it finds nothing.
        if (Time.realtimeSinceStartup < _nextOakTry) return null;
        _nextOakTry = Time.realtimeSinceStartup + _oakWait;
        _oakWait = Mathf.Min(_oakWait * 2, 600);
        var f = Resources.FindObjectsOfTypeAll<MeshFilter>().FirstOrDefault(m => m.sharedMesh && m.sharedMesh.name == "TreeOakBMeshLOD1" && m.transform.parent && m.transform.parent.name.StartsWith("TreeOakB"));
        if (!f) return null;
        // Keep a private, hidden copy so the world streaming the original out never forces another search.
        var go = Object.Instantiate(f.transform.parent.gameObject);
        go.SetActive(false);
        go.name = "CryptidsOakSource";
        foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true)) Object.Destroy(b);
        Object.DontDestroyOnLoad(go);
        return _oakSrc = go;
    }

    public static GameObject Oak(Vector3 at, Quaternion rot, float scale, Transform parent, bool gray)
    {
        var src = OakSource();
        if (!src) return null;
        var go = Object.Instantiate(src);
        go.SetActive(false);
        go.name = gray ? "CryptidsGrayOak" : "CryptidsOak";
        foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true)) Object.Destroy(b);
        if (parent) go.transform.SetParent(parent, false);
        else Object.DontDestroyOnLoad(go);
        go.transform.SetPositionAndRotation(at, rot);
        go.transform.localScale = Vector3.one * scale;
        if (gray) Gray(go);
        go.SetActive(true);
        return go;
    }

    // A dead tree where he stood: ash-gray bark, no leaves at all.
    static void Gray(GameObject go)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            // The leaf shadow card would still cast a full crown's shadow.
            if (r.name.Contains("Shadow")) { r.enabled = false; continue; }
            var src = r.sharedMaterials;
            if (_gray == null || _gray.Length != src.Length || _gray.Any(m => !m))
            {
                _gray = new Material[src.Length];
                for (var i = 0; i < src.Length; i++)
                {
                    var m = new Material(src[i]) { name = src[i].name + "_Gray" };
                    if (src[i].shader.name.Contains("Leaves"))
                    {
                        // Clip every leaf away.
                        if (m.HasProperty("_AlphaCutoff")) m.SetFloat("_AlphaCutoff", 1.01f);
                    }
                    else
                    {
                        if (m.HasProperty("_BaseColorMap") && m.GetTexture("_BaseColorMap") is Texture t) m.SetTexture("_BaseColorMap", Ash(t));
                        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
                        foreach (var p in new[] { "_AddMoss", "_MossAmount", "_EnableMacroDetail" })
                            if (m.HasProperty(p)) m.SetFloat(p, 0);
                    }
                    Object.DontDestroyOnLoad(m);
                    _gray[i] = m;
                }
            }
            r.sharedMaterials = _gray;
        }
    }

    static readonly Dictionary<string, Texture2D> Ashes = new();

    // A pale, colourless copy of a texture, made once on the GPU and read back.
    static Texture Ash(Texture src)
    {
        if (Ashes.TryGetValue(src.name, out var done) && done) return done;
        int w = Mathf.Min(src.width, 512), h = Mathf.Min(src.height, 512);
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(src, rt);
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = src.name + "_Ash" };
        t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        var px = t.GetPixels32();
        for (var i = 0; i < px.Length; i++)
        {
            var c = px[i];
            var l = (byte)Mathf.Clamp(40 + (c.r * 0.3f + c.g * 0.59f + c.b * 0.11f) * 0.75f, 0, 255);
            px[i] = new Color32(l, l, l, c.a);
        }
        t.SetPixels32(px);
        t.Apply(true, true);
        Object.DontDestroyOnLoad(t);
        return Ashes[src.name] = t;
    }
}
