using TheForest.Utils;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Cryptids;

// What this machine's player sees and hears: static when he is near or looked at, the drone, the hunt music,
// the gaze attack and being lifted. Nothing here is sent anywhere except whether he is in sight.
public static class Dread
{
    static GameObject _root;
    static RawImage _noise, _vignette;
    static float _level, _burst, _nextSight;
    public static bool Seeing;
    public static float Level => _level;
    public static float LookTime, SeenFor;
    public static float GazeStart = -1, GazeEnd = -1;
    public static float StaticRange = 5f;
    static float _grabEnd = -1;
    static float _grabDps, _lastHp = 100;
    static bool _sentSeeing;

    public static void Create()
    {
        if (_root) return;
        _root = new GameObject("CryptidsOverlay");
        Object.DontDestroyOnLoad(_root);
        var c = _root.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 500;
        var sc = _root.AddComponent<CanvasScaler>();
        sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1920, 1080);
        sc.matchWidthOrHeight = 1;
        _noise = Img("Static", NoiseTex());
        _vignette = Img("Vignette", VignetteTex());
        _noise.color = _vignette.color = new Color(1, 1, 1, 0);
    }

    static RawImage Img(string name, Texture t)
    {
        var g = new GameObject(name);
        g.transform.SetParent(_root.transform, false);
        var r = g.AddComponent<RawImage>();
        r.texture = t;
        r.raycastTarget = false;
        var rt = r.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        return r;
    }

    static Texture2D NoiseTex()
    {
        var t = new Texture2D(256, 256, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat, name = "CryptidsStatic" };
        var px = new Color32[256 * 256];
        for (var i = 0; i < px.Length; i++)
        {
            var v = (byte)Random.Range(0, 130);
            var line = (i / 256) % 3 == 0 ? 0.6f : 1f;
            px[i] = new Color32((byte)(v * line), (byte)(v * line), (byte)(v * line), (byte)Random.Range(90, 256));
        }
        t.SetPixels32(px);
        t.Apply();
        Object.DontDestroyOnLoad(t);
        return t;
    }

    static Texture2D VignetteTex()
    {
        var t = new Texture2D(128, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CryptidsVignette" };
        var px = new Color32[128 * 128];
        for (var y = 0; y < 128; y++)
        for (var x = 0; x < 128; x++)
        {
            var d = new Vector2((x - 63.5f) / 63.5f, (y - 63.5f) / 63.5f).magnitude;
            px[y * 128 + x] = new Color32(0, 0, 0, (byte)(Mathf.Clamp01((d - 0.45f) / 0.75f) * 255));
        }
        t.SetPixels32(px);
        t.Apply();
        Object.DontDestroyOnLoad(t);
        return t;
    }

    public static void Destroy()
    {
        if (_root) Object.Destroy(_root);
        _root = null;
        _qte = null;
        _fill = _shown = 0;
        Seeing = false;
        LookTime = SeenFor = 0;
        GazeStart = GazeEnd = _grabEnd = -1;
        _disarmed = false;
        _level = _burst = 0;
        _sentSeeing = false;
        _flashEnd = -1;
        _hushEnd = -1;
        if (_vision) Object.Destroy(_vision);
    }

    // Death screen or leaving the world: no static, no drone, no music.
    public static void Silence()
    {
        if (!_root) return;
        _level = _burst = 0;
        _grabEnd = -1;
        Disarm(false);
        _noise.color = _vignette.color = new Color(1, 1, 1, 0);
        if (_qte) { _shown = 0; _qte.localScale = Vector3.zero; }
        Audio.Static.Set(0, 3f);
        Audio.Drone.Set(0, 3f);
        Audio.Hunt.Set(0, 3f);
    }

    static float _hushEnd = -1, _graceEnd = -1;

    // Total silence for a while (or end it now with 0).
    public static void Hush(float secs) => _hushEnd = secs > 0 ? Time.time + secs : -1;

    // A face right in front of the camera with a scream. real: he is actually there, so no phantom is needed.
    public static void Jumpscare(bool real)
    {
        _hushEnd = -1;
        Burst(1.3f);
        Audio.Silence(false);
        Audio.Play(Audio.Scream, 1.3f);
        Audio.Play(Audio.Horror, 1f);
        LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 1f);
        if (real || Slender.Local is not { } s || !s.A) return;
        var cam = LocalPlayer.MainCamTr;
        var f = Core.Flat(cam.forward).normalized;
        var at = cam.position + f * 1.1f;
        at.y = cam.position.y - 2.0f * Slender.Scale / 1.76f;
        var face = s.Phantom(at, Quaternion.LookRotation(-f));
        if (face) Object.Destroy(face, 0.9f);
    }

    // Out of the fight: downed, dying, dead, or still getting up. A few seconds of grace after standing up.
    static void UpdateDown()
    {
        if (!LocalPlayer.Vitals) return;
        var st = LocalPlayer.Stats;
        // "Recovering from action" is also set by every weapon swing: it only counts while getting up from a fall.
        var out_ = LocalPlayer.Vitals.GetHealth() <= 0.5f || (st && (st.PlayerIsDowned || st.IsDead() || st.IsDying() || (Down && st.IsRecoveringFromAction)));
        if (out_) _graceEnd = Time.time + 8;
        var down = out_ || Time.time < _graceEnd;
        if (down != Down)
        {
            Down = down;
            RedLoader.RLog.Msg($"[Cryptids] I am {(down ? "down" : "up")} hp={LocalPlayer.Vitals.GetHealth():0} downed={st && st.PlayerIsDowned} recov={st && st.IsRecoveringFromAction}");
            if (Net.Client) Net.SendDown(down);
        }
    }

    // Static is Slender's alone: the Bigfoot's blows, grabs and roars pass noise: false and leave the screen clean.
    public static void Burst(float v, bool noise = true) { if (noise) _burst = Mathf.Max(_burst, v); }

    public static void Tick()
    {
        if (!_root) return;
        UpdateDown();
        if (LocalPlayer.Vitals && LocalPlayer.Vitals.GetHealth() <= 0 && !Net.Online) { Silence(); return; }
        var s = Slender.Local;
        var dt = Time.deltaTime;
        var visible = s != null && s.Alive && s.Visible;
        var dist = visible ? Vector3.Distance(LocalPlayer.MainCamTr.position, s.Chest) : 999;
        if (Time.time >= _nextSight)
        {
            _nextSight = Time.time + 0.1f;
            Seeing = visible && dist < 140 && InSight(s);
            if (Net.Client && Seeing != _sentSeeing) { _sentSeeing = Seeing; Net.SendSeeing(Seeing); }
        }
        if (!visible) Seeing = false;
        LookTime = Seeing ? LookTime + dt : Mathf.Max(0, LookTime - dt * 2);
        SeenFor = Seeing ? SeenFor + dt : 0;

        var stage = Net.Stage;
        // The static only starts when he is within StaticRange.
        var close = visible && dist < StaticRange;
        var near = close ? 1 - Mathf.Clamp01(dist / StaticRange) : 0;
        var target = close ? 0.1f + near * 0.3f : 0;
        if (Seeing && close) target += 0.15f + near * 0.3f + Mathf.Min(LookTime / 2.5f, 1) * 0.3f;
        if (stage == Stage.Dormant && Note.Distance < 30) target = Mathf.Max(target, (1 - Note.Distance / 30) * 0.05f);
        var gazing = GazeStart >= 0 && Time.time < GazeEnd + 0.2f;
        if (gazing)
        {
            var k = Mathf.Clamp01((Time.time - GazeStart) / Mathf.Max(0.1f, GazeEnd - GazeStart));
            target = Mathf.Max(target, (Seeing ? 0.4f : 0.15f) + k * (Seeing ? 0.55f : 0.2f));
        }
        if (Time.time < _flashEnd) target = 1.2f;
        // Dying ends the grab at once, so the respawn is never dragged back to his hand.
        if (_grabEnd >= 0 && (LocalPlayer.Vitals.GetHealth() <= 0 || Down || (s == null || !s.Alive) && (Bigfoot.Local == null || !Bigfoot.Local.Alive))) { StillBody(); _grabEnd = -1; }
        Struggle();
        Disarm(Time.time < _grabEnd);
        if (Time.time < _grabEnd)
        {
            if (_grabNoise) target = 0.95f;
            Hurt(_grabDps * dt);
            // Hanging from his hand wears you out: stamina bleeds away the longer it lasts.
            // The game refills stamina every frame: a ceiling that only falls keeps it going down.
            if (_stamCap < 0) _stamCap = LocalPlayer.Vitals.GetStamina();
            _stamCap = Mathf.Max(0, _stamCap - 9 * dt);
            if (LocalPlayer.Vitals.GetStamina() > _stamCap) LocalPlayer.Vitals.SetStamina(_stamCap);
        }
        else _stamCap = -1;
        // His native blows hit for ~45: soften any big sudden loss while he is on top of us.
        var hp = LocalPlayer.Vitals.GetHealth();
        if (visible && dist < 5 && hp > 0 && !Down && _lastHp - hp > 14 && Time.time >= _grabEnd) LocalPlayer.Vitals.SetHealth(hp + (_lastHp - hp) * 0.7f);
        _lastHp = LocalPlayer.Vitals.GetHealth();
        _burst = Mathf.Max(0, _burst - dt * 0.9f);
        _level = Mathf.Max(Mathf.Lerp(_level, target, dt * 5), _burst);

        var a = Mathf.Clamp01(_level);
        // He must stay visible through it: outside the note flash the static never covers more than a thin veil.
        var cap = Time.time < _flashEnd ? 0.3f : gazing ? 0.18f : 0.08f;
        _noise.color = new Color(1, 1, 1, a * a * cap);
        if (a > 0.003f) _noise.uvRect = new Rect(Random.value, Random.value, 1.6f, 0.9f);
        var hunt = stage == Stage.Hunting && s != null && s.Alive;
        _vignette.color = new Color(1, 1, 1, Mathf.Clamp01(a * 0.3f + (hunt ? 0.12f : 0)));

        Audio.Pause(Time.timeScale == 0);
        Audio.Silence(Time.time < _hushEnd);
        if (Time.time < _hushEnd)
        {
            _level = _burst = 0;
            _noise.color = _vignette.color = Color.clear;
            Audio.Static.Set(0, 3f);
            Audio.Drone.Set(0, 3f);
            Audio.Hunt.Set(0, 3f);
            return;
        }
        Audio.Static.Set(Mathf.Clamp01(a * 1.1f), 3f);
        var drone = stage is Stage.Stalking or Stage.Hunting ? (visible ? 0.25f + (1 - Mathf.Clamp01((dist - 3) / 55)) * 0.45f : 0.06f) : 0;
        Audio.Drone.Set(drone, 0.25f);
        Audio.Hunt.Set(hunt ? 0.55f : 0, hunt ? 0.6f : 0.15f);
    }

    static bool InSight(Slender s)
    {
        var cam = LocalPlayer.MainCamTr;
        foreach (var at in new[] { s.Head.position, s.Chest, s.Pos + Vector3.up * 1.1f })
        {
            var to = at - cam.position;
            var ang = Vector3.Angle(cam.forward, to);
            if (ang > 34) continue;
            if (!Physics.Raycast(cam.position, to.normalized, out var hit, to.magnitude, ~0, QueryTriggerInteraction.Ignore)) return true;
            if (hit.collider.GetComponentInParent<Sons.Ai.Vail.VailActor>() is { } a && a.Pointer == s.Ptr) return true;
            if (hit.distance > to.magnitude - 0.4f) return true;
        }
        return false;
    }

    // Host or local: the gaze attack begins (static rises) and lands (only on players looking at him).
    public static void Gaze(float secs)
    {
        GazeStart = Time.time;
        GazeEnd = Time.time + secs;
    }

    // Damage the mod deals on purpose: never mistaken for a native blow to soften.
    public static void Hurt(float damage)
    {
        LocalPlayer.Vitals.ApplyDamage(damage);
        _lastHp = LocalPlayer.Vitals.GetHealth();
    }

    public static void GazeHit(float damage)
    {
        var s = Slender.Local;
        if (s == null || !Seeing || Down || Core.InWater(LocalPlayer.Transform.position) || Vector3.Distance(LocalPlayer.Transform.position, s.Pos) > 40) { Burst(0.25f); return; }
        Hurt(damage);
        LocalPlayer.Vitals.SetStamina(Mathf.Max(0, LocalPlayer.Vitals.GetStamina() - 40));
        LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 1);
        Audio.Play(Audio.Sting, 0.8f);
        Burst(1.1f);
    }

    public static int GrabHand;

    static bool _grabNoise = true;

    public static void Grabbed(float secs, float dps, int hand, bool noise = true)
    {
        RedLoader.RLog.Msg($"[Cryptids] I am grabbed hand={hand}");
        _grabEnd = Time.time + secs;
        _grabDps = dps;
        GrabHand = hand;
        _grabNoise = noise;
        Burst(1, noise);
        Audio.Play(Audio.Sting, 1f);
    }

    static bool _disarmed;
    static float _stamCap = -1;

    // Held by him: hands empty, no swinging, no items, no inventory. What you held comes back when you get free.
    static void Disarm(bool on)
    {
        var inv = LocalPlayer.Inventory;
        if (!inv) return;
        if (on && inv.RightHandItem != null) inv.StashRightHandItem(false, false, true);
        if (on == _disarmed) return;
        _disarmed = on;
        if (on)
        {
            inv.StashHeldItems(true, true);
            inv.LockEquipmentSlot(Sons.Items.Core.EquipmentSlot.RightHand);
            inv.LockEquipmentSlot(Sons.Items.Core.EquipmentSlot.LeftHand);
            inv.BlockTogglingInventory = true;
        }
        else
        {
            inv.UnlockEquipmentSlot(Sons.Items.Core.EquipmentSlot.RightHand);
            inv.UnlockEquipmentSlot(Sons.Items.Core.EquipmentSlot.LeftHand);
            inv.BlockTogglingInventory = false;
            if (LocalPlayer.Vitals.GetHealth() > 0) inv.EquipPreviouslyHeldItems();
        }
    }

    static Rigidbody _body;
    public static void StillBody()
    {
        if (!_body && LocalPlayer.FpCharacter) _body = LocalPlayer.FpCharacter.GetComponent<Rigidbody>();
        if (_body) _body.velocity = Vector3.zero;
    }

    public static void Released()
    {
        if (_grabEnd < 0) return;
        StillBody();
        _grabEnd = -1;
        _fill = 0;
        Burst(0.6f);
    }

    // Everyone near the note at once: the screen tears, and each of them sees him standing close, somewhere else.
    static float _flashEnd = -1;
    static GameObject _vision;
    public const float FlashRange = 300;

    public static void Flash(float secs)
    {
        if (!LocalPlayer.Transform || Vector3.Distance(LocalPlayer.Transform.position, Note.PaperPos) > FlashRange) return;
        _flashEnd = Time.time + secs;
        Burst(1.2f);
        Audio.Play(Audio.Sting, 1f);
        if (_vision) Object.Destroy(_vision);
        if (Slender.Local is not { } s || !s.A) return;
        var me = LocalPlayer.Transform.position;
        var f = Core.Facing(LocalPlayer.Transform);
        Vector3 at = default;
        var found = false;
        // Prefer half behind a trunk, ten metres ahead.
        foreach (var c in Physics.OverlapSphere(me + f * 10, 6, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!c || !c.name.StartsWith("_Tree")) continue;
            var tc = c.bounds.center;
            var d = Core.Flat(tc - me);
            if (d.magnitude < 6 || Vector3.Angle(f, d) > 35) continue;
            var side = Vector3.Cross(Vector3.up, d.normalized) * (Random.value < 0.5f ? 0.55f : -0.55f);
            if (Core.Ground(tc + d.normalized * 0.9f + side, out at)) { found = true; break; }
        }
        if (!found)
        {
            var yaw = Random.Range(-25f, 25f);
            found = Core.Ground(me + Quaternion.Euler(0, yaw, 0) * f * 10, out at);
        }
        if (!found) return;
        _vision = s.Phantom(at, Quaternion.LookRotation(Core.Flat(me - at).normalized));
        if (_vision) Object.Destroy(_vision, secs);
    }

    // Quick-time escape, drawn like the game's own interaction prompt: a gray key cap with the letter,
    // a small arrow beside it. Each press fills the cap from the bottom; stop pressing and it drains.
    const int MashNeed = 9;
    const float Drain = 1.1f;
    static float _fill, _shown, _pop;
    static bool _asked;
    static float _heldSince = -1;
    static RectTransform _qte;
    static RawImage _cap, _capFill, _arrow;
    static TMPro.TextMeshProUGUI _letter;

    static bool MashPressed()
    {
        var kb = UnityEngine.InputSystem.Keyboard.current;
        var ms = UnityEngine.InputSystem.Mouse.current;
        var pad = UnityEngine.InputSystem.Gamepad.current;
        return (kb != null && kb.eKey.wasPressedThisFrame) || (ms != null && ms.leftButton.wasPressedThisFrame)
            || (pad != null && pad.buttonSouth.wasPressedThisFrame) || (_fakeMash > 0 && _fakeMash-- > 0);
    }

    // Test hook: counts as presses on the next frames.
    public static int _fakeMash;

    static void BuildQte()
    {
        var g = new GameObject("Struggle");
        g.transform.SetParent(_root.transform, false);
        _qte = g.AddComponent<RectTransform>();
        Place(_qte, new Vector2(0.5f, 0.5f), new Vector2(46, 46));
        _qte.anchoredPosition = new Vector2(0, -70);
        var tex = CapTex();
        _cap = Child("Cap", tex, Vector2.zero, Vector2.one);
        _capFill = Child("Fill", tex, Vector2.zero, new Vector2(1, 0));
        _arrow = Child("Arrow", ArrowTex(), Vector2.zero, Vector2.zero);
        _arrow.rectTransform.anchorMin = _arrow.rectTransform.anchorMax = new Vector2(0, 0.5f);
        _arrow.rectTransform.sizeDelta = new Vector2(9, 12);
        _arrow.rectTransform.anchoredPosition = new Vector2(-9, 0);
        var lg = new GameObject("Letter");
        lg.transform.SetParent(_qte, false);
        _letter = lg.AddComponent<TMPro.TextMeshProUGUI>();
        var font = SonsSdk.GameResources.GetFont("Roboto-Regular SDF") ?? SonsSdk.GameResources.GetFont("RobotoCondensed-Regular SDF");
        if (font) _letter.font = font;
        _letter.text = "E";
        _letter.fontSize = 26;
        _letter.alignment = TMPro.TextAlignmentOptions.Center;
        _letter.raycastTarget = false;
        var lr = _letter.rectTransform;
        lr.anchorMin = Vector2.zero;
        lr.anchorMax = Vector2.one;
        lr.offsetMin = lr.offsetMax = Vector2.zero;
    }

    static RawImage Child(string name, Texture t, Vector2 min, Vector2 max)
    {
        var g = new GameObject(name);
        g.transform.SetParent(_qte, false);
        var r = g.AddComponent<RawImage>();
        r.texture = t;
        r.raycastTarget = false;
        r.rectTransform.anchorMin = min;
        r.rectTransform.anchorMax = max;
        r.rectTransform.offsetMin = r.rectTransform.offsetMax = Vector2.zero;
        return r;
    }

    static void Struggle()
    {
        var held = Time.time < _grabEnd;
        if (!_qte) BuildQte();
        if (held && _heldSince < 0) _heldSince = Time.time;
        if (!held) _heldSince = -1;
        // It shows a beat after the grab, once the lift has registered, and fades rather than pops.
        var want = held && Time.time - _heldSince > 0.35f && !_asked ? 1f : 0f;
        _shown = Mathf.MoveTowards(_shown, want, Time.deltaTime * (want > 0 ? 6 : 4));
        if (!held && _shown <= 0) { _fill = 0; _asked = false; _pop = 0; }
        if (held && want > 0 && MashPressed())
        {
            _fill = Mathf.Min(1, _fill + 1f / MashNeed);
            _pop = 1;
            LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 2, 0.15f);
        }
        if (held && !_asked && _fill < 0.999f) _fill = Mathf.Max(0, _fill - Drain / MashNeed * Time.deltaTime);
        _pop = Mathf.MoveTowards(_pop, 0, Time.deltaTime * 7);
        if (held && _fill >= 0.999f && !_asked)
        {
            _asked = true;
            _pop = 1.6f;
            RedLoader.RLog.Msg("[Cryptids] mash complete, asking to be freed");
            Net.Ask(Net.Req.Free);
        }
        var a = _shown;
        _qte.localScale = Vector3.one * (0.9f + 0.1f * a + 0.12f * _pop);
        _cap.color = new Color(0.62f, 0.62f, 0.62f, 0.92f * a);
        _capFill.color = new Color(0.93f, 0.93f, 0.93f, 0.95f * a);
        _capFill.rectTransform.anchorMax = new Vector2(1, _fill);
        _capFill.uvRect = new Rect(0, 0, 1, _fill);
        _letter.color = new Color(0.22f, 0.22f, 0.22f, a);
        _arrow.color = new Color(1, 1, 1, 0.95f * a);
        _arrow.rectTransform.anchoredPosition = new Vector2(-10 - Mathf.Abs(Mathf.Sin(Time.time * 7)) * 3, 0);
    }

    static void Place(RectTransform rt, Vector2 anchor, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = anchor;
        rt.sizeDelta = size;
        rt.anchoredPosition = Vector2.zero;
    }

    // A rounded key cap with a thin light rim, antialiased.
    static Texture2D CapTex()
    {
        const int n = 64;
        const float r = 9, rim = 2.2f;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "CryptidsCap" };
        var px = new Color[n * n];
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var dx = Mathf.Max(Mathf.Abs(x + 0.5f - n / 2f) - (n / 2f - r), 0);
            var dy = Mathf.Max(Mathf.Abs(y + 0.5f - n / 2f) - (n / 2f - r), 0);
            var d = Mathf.Sqrt(dx * dx + dy * dy) - r;
            var inside = Mathf.Clamp01(0.5f - d);
            var edge = Mathf.Clamp01(1 - Mathf.Abs(d + rim / 2) / (rim / 2));
            var v = Mathf.Lerp(1f, 1.35f, edge);
            px[y * n + x] = new Color(Mathf.Min(1, 0.74f * v), Mathf.Min(1, 0.74f * v), Mathf.Min(1, 0.74f * v), inside);
        }
        t.SetPixels(px);
        t.Apply();
        Object.DontDestroyOnLoad(t);
        return t;
    }

    // The little white pointer the game puts beside its prompts.
    static Texture2D ArrowTex()
    {
        const int w = 18, h = 24;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "CryptidsArrow" };
        var px = new Color[w * h];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var half = (1 - (x + 0.5f) / w) * h / 2;
            var d = half - Mathf.Abs(y + 0.5f - h / 2f);
            px[y * w + x] = new Color(1, 1, 1, Mathf.Clamp01(d));
        }
        t.SetPixels(px);
        t.Apply();
        Object.DontDestroyOnLoad(t);
        return t;
    }

    public static bool Down;
    public static bool BeingGrabbed => Time.time < _grabEnd;
}
