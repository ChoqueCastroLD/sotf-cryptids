using RedLoader;
using Sons.Gameplay;
using Sons.Gui.Input;
using Sons.Input;
using Sons.Items.Core;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Cryptids;

// The note nailed to an oak of our own that can't be cut, marked with crossed sticks.
// It is a real pickup of the note item: taking it wakes him.
public static class Note
{
    public static readonly Vector3 Tree = new(1794.759f, 58.846f, -478.782f);
    const float TrunkR = 0.16f;
    static readonly Vector3 TreeAt = new(1794.77f, 58.846157f, -478.75f), PaperAt = new(1794.8134f, 60.596096f, -478.61096f);
    static readonly Quaternion TreeRot = new(0f, 0.99971014f, 0f, 0.02407543f), PaperRot = new(-0.04784133f, 0.15003206f, 0.03364139f, 0.98694974f);
    const float TreeScale = 1.0148101f;
    static GameObject _tree;
    static float _nextTreeTry;
    static GameObject _root;
    static PickUp _pick;
    static Transform _ui;
    static Vector3 _paperPos;
    static float _takenAt = -100;
    static bool _looted, _shown;
    static Stage _last;
    public static float Distance = 999;
    public static Transform Root => _root ? _root.transform : null;
    public static PickUp Pick => _pick;
    // (Fixed, so the host knows it before the note is built, and a server that builds none knows it too.)
    public static Vector3 PaperPos => PaperAt;

    public static void Create()
    {
        if (_root) return;
        NoteItem.Init();
        SlenderHead.Init();
        _root = new GameObject("CryptidsNoteTree");
        Object.DontDestroyOnLoad(_root);
        var ground = Core.TerrainY(Tree);
        var dir = Core.Flat(PaperAt - TreeAt).normalized;
        _paperPos = PaperAt;
        MakeTree();
        if (NoteItem.Pickup is { } prefab)
        {
            var go = Object.Instantiate(prefab.gameObject, _paperPos, PaperRot, _root.transform);
            go.name = "CryptidsNote";
            if (go.GetComponent<Rigidbody>() is { } rb)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
            }
            _pick = go.GetComponent<PickUp>();
            _pick._disableInsteadOfDestroy = true;
            _pick._forceAutoEquip = true;
            go.SetActive(false);
        }
        foreach (var side in new[] { dir, -dir })
        foreach (var k in new[] { -1, 1 })
        {
            var st = Stick();
            if (!st) continue;
            st.position = new Vector3(Tree.x, ground + 2.45f, Tree.z) + side * (TrunkR + 0.06f);
            st.rotation = Quaternion.LookRotation(side) * Quaternion.Euler(0, 0, 42 * k) * Quaternion.FromToRotation(LongAxis(st), Vector3.up);
        }
    }

    static void MakeTree()
    {
        if (_tree || !_root) return;
        _tree = Props.Oak(TreeAt, TreeRot, TreeScale, _root.transform, false);
    }

    static Transform Stick()
    {
        var pickup = ItemTools.GetPickupPrefab(ItemTools.Identifiers.Stick)?.GetComponent<PickUp>();
        if (!pickup || !pickup._itemRenderable) return null;
        var go = Object.Instantiate(pickup._itemRenderable.gameObject, _root.transform);
        go.SetActive(true);
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        return go.transform;
    }

    static Vector3 LongAxis(Transform t)
    {
        var mf = t.GetComponentInChildren<MeshFilter>(true);
        if (!mf || !mf.sharedMesh) return Vector3.up;
        var e = mf.sharedMesh.bounds.extents;
        var local = e.x >= e.y && e.x >= e.z ? Vector3.right : e.y >= e.z ? Vector3.up : Vector3.forward;
        return t.InverseTransformDirection(mf.transform.TransformDirection(local)).normalized;
    }

    public static void Destroy()
    {
        if (_root) Object.Destroy(_root);
        if (_ui) Object.Destroy(_ui.gameObject);
        _root = null;
        _tree = null;
        _pick = null;
        _ui = null;
        _shown = false;
        Distance = 999;
    }

    // Our pickup was collected here: the item is already in the hands, being read.
    public static void Taken()
    {
        if (Time.time - _takenAt < 6) return;
        _takenAt = Time.time;
        RLog.Msg("[Cryptids] note taken");
        Net.Ask(Net.Req.Note);
    }

    public static void Tick()
    {
        if (!_root) return;
        var stage = Net.Stage;
        if (stage != _last)
        {
            if (stage == Stage.Dormant) _looted = false;
            _last = stage;
        }
        var me = LocalPlayer.Transform.position;
        Distance = Vector3.Distance(me, _paperPos);
        if (!_tree && Time.time >= _nextTreeTry && Distance < 400)
        {
            _nextTreeTry = Time.time + 10;
            MakeTree();
        }
        // Fallback: the game may collect the note by a path the Collect patch misses. If the shown note
        // disappeared without us hiding it, it was taken.
        if (_shown && stage == Stage.Dormant && Net.HeardHost && Time.time - _takenAt > 6 && (!_pick || !_pick.gameObject.activeInHierarchy))
        {
            RLog.Msg("[Cryptids] note taken (fallback)");
            _shown = false;
            Taken();
        }
        var show = stage == Stage.Dormant && Net.HeardHost && Time.time - _takenAt > 6;
        if (_pick && show != _shown)
        {
            _shown = show;
            if (show) _pick.ResetIsCollected();
            _pick.gameObject.SetActive(show);
        }
        string text = null;
        var at = Vector3.zero;
        if (false && stage == Stage.Defeated && !_looted && Slender.Local is { A: var a } s && a && a.IsDead() && Vector3.Distance(me, s.Head.position) < 2.8f)
        {
            text = "Search";
            at = s.Head.position + Vector3.up * 0.25f;
        }
        Prompt(at, text);
        if (text == null || !InputSystem.InputMapping.@default.Take.WasPerformedThisFrame()) return;
        _looted = true;
        Net.Ask(Net.Req.Loot);
    }

    static Texture _hand;
    static bool _searched;

    static void Prompt(Vector3 at, string text)
    {
        if (text == null && !_ui) return;
        if (!_ui) _ui = SonsUiTools.CreateLinkUi(null, "screen.take", 3.5f, true);
        var show = text != null;
        if (show)
        {
            var l = _ui.GetComponent<LinkUiElement>();
            if (!_hand && !_searched)
            {
                _searched = true;
                _hand = Resources.FindObjectsOfTypeAll<Texture2D>().FirstOrDefault(t => t.name == "PushHandIcon");
            }
            if (l._texture != _hand || l._text != text)
            {
                _ui.gameObject.SetActive(false);
                l.SetApplyTexture(true);
                l.SetTexture(_hand);
                l._applyText = true;
                l.SetText(text);
            }
            _ui.position = at;
        }
        if (_ui.gameObject.activeSelf != show) _ui.gameObject.SetActive(show);
    }
}
