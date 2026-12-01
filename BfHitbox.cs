using Sons.Ai.Vail;
using Sons.Weapon;
using UnityEngine;

namespace Cryptids;

// The Bigfoot's hit boxes are the hidden cannibal's own (the game's DamageNodes, with their ballistics, blood, flesh sound
// and per-part damage), moved onto the bones of his model and sized to his 3 m. Left where they were, they kept the
// cannibal's shape and pose, and most shots went straight through him. They go back exactly as they were when he lets
// the body go, because the game pools bodies. Every machine moves its own copy; damage still reaches the host the
// game's way (ServerProcessImpact, see BfBrain.Absorb).
public sealed class BfHitbox
{
    public readonly List<(Transform t, Transform bone)> Parts = new();

    readonly List<Moved> _moved = new();

    sealed class Moved
    {
        public Transform T, Parent;
        public Vector3 Pos, Scale;
        public Quaternion Rot;
        public CapsuleCollider Cap;
        public Vector3 Center;
        public float Radius, Height;
        public int Dir;
    }

    // Which of the cannibal's boxes goes where: from one bone to the next (null: a ball), radius in metres at his 3 m.
    static readonly (string node, string from, string to, float r)[] Map =
    {
        ("stomachCollision", "Hips", "Spine1", 0.5f),
        ("BodyCollision", "Spine1", "Neck", 0.6f),
        ("headCollision", "Neck", "Head", 0.36f),
        ("leftArmCollision", "LeftArm", "LeftForeArm", 0.22f),
        ("leftLowerArmCollision", "LeftForeArm", "LeftHand", 0.22f),
        ("rightArmCollision", "RightArm", "RightForeArm", 0.22f),
        ("rightLowerArmCollision", "RightForeArm", "RightHand", 0.22f),
        ("leftLegCollision", "LeftUpLeg", "LeftLeg", 0.27f),
        ("leftLowerLegCollision", "LeftLeg", "LeftFoot", 0.2f),
        ("rightLegCollision", "RightUpLeg", "RightLeg", 0.27f),
        ("rightLowerLegCollision", "RightLeg", "RightFoot", 0.2f),
    };

    public BfHitbox(BfModel m, VailActor body, Cloak cloak)
    {
        var nodes = new Dictionary<string, DamageNode>();
        foreach (var n in body.GetComponentsInChildren<DamageNode>(true))
        {
            if (!n) continue;
            if (!nodes.ContainsKey(n.name) && Map.Any(x => x.node == n.name)) { nodes[n.name] = n; continue; }
            // Anything else of the body that could take a hit (a boat engine part, a spare box) is switched off.
            cloak.Mute(n._collider ? n._collider : n.GetComponent<Collider>());
        }
        foreach (var (name, from, to, r) in Map)
        {
            if (!nodes.TryGetValue(name, out var n)) continue;
            var a = m.Bone(from);
            var b = m.Bone(to);
            var cap = n.GetComponent<CapsuleCollider>();
            if (!a || !b || !cap) { cloak.Mute(cap); continue; }
            var t = n.transform;
            _moved.Add(new Moved
            {
                T = t, Parent = t.parent, Pos = t.localPosition, Rot = t.localRotation, Scale = t.localScale,
                Cap = cap, Center = cap.center, Radius = cap.radius, Height = cap.height, Dir = cap.direction,
            });
            var len = Vector3.Distance(a.position, b.position);
            // The head reaches past the head bone to the crown.
            var end = name == "headCollision" ? b.position + (b.position - a.position) * 0.9f : b.position;
            if (name == "headCollision") len *= 1.9f;
            t.SetParent(a, false);
            t.localScale = Vector3.one;
            t.position = (a.position + end) * 0.5f;
            t.rotation = Quaternion.FromToRotation(Vector3.up, (end - a.position).normalized);
            var k = Mathf.Max(t.lossyScale.x, 0.0001f);
            cap.direction = 1;
            cap.center = Vector3.zero;
            cap.radius = r / k;
            cap.height = (len + 2 * r) / k;
            if (!cap.enabled) cap.enabled = true;
            var part = Parts.Count;
            Parts.Add((t, a));
            n.RegisterImpactCallback((System.Action<IImpactSender, IImpactData>)((s, d) => OnImpact(d, part)));
        }
        Core.Log($"bigfoot wears {Parts.Count} of the body's hit boxes");
    }

    // The last blow struck on this machine: which part, from where, how hard. The host's health hook reads it.
    public static int LastPart = -1;
    public static Vector3 LastDir;
    public static bool LastHeavy;
    public static float LastAt = -10;

    static void OnImpact(IImpactData d, int part)
    {
        try
        {
            // (Only a player's blow gets this far: the body takes nothing else, see OnlyPlayersHurt.)
            if (d == null) return;
            var b = Bigfoot.Local;
            if (b == null || !b.A || b.Hits == null || part >= b.Hits.Parts.Count) return;
            var at = b.Hits.Parts[part].t;
            var dir = d.Velocity;
            if (dir.sqrMagnitude < 0.01f && TheForest.Utils.LocalPlayer.Transform) dir = at.position - TheForest.Utils.LocalPlayer.Transform.position;
            dir = Core.Flat(dir).normalized;
            var dmg = Mathf.Max(d.OriginalRawDamage, d.RemainingRawDamage);
            var heavy = d.IsPowerAttack || d.ImpactType == ImpactType.Explosion || dmg >= 30;
            LastPart = part;
            LastDir = dir;
            LastHeavy = heavy;
            LastAt = Time.time;
            // Felt at once on the hitter's screen; the host tells everyone else when the damage reaches him.
            b.Kick(part, dir, dmg, heavy);
        }
        catch (Exception e) { Core.Err(e); }
    }

    // Back onto the cannibal's skeleton exactly as they were.
    public void Destroy()
    {
        foreach (var x in _moved)
        {
            if (!x.T) continue;
            if (x.Parent) x.T.SetParent(x.Parent, false);
            x.T.localPosition = x.Pos;
            x.T.localRotation = x.Rot;
            x.T.localScale = x.Scale;
            if (!x.Cap) continue;
            x.Cap.direction = x.Dir;
            x.Cap.center = x.Center;
            x.Cap.radius = x.Radius;
            x.Cap.height = x.Height;
        }
        _moved.Clear();
        Parts.Clear();
    }
}
