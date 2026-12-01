using SonsSdk;
using Sons.Ai.Vail;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Cryptids;

// His moves, the same ids on every machine: the host picks one, everyone plays it on the model.
public enum BfAnim : byte
{
    Idle, Walk, Run, Sprint, Sneak, Roar, Rage, Combo, SwipeL, SwipeR, Heavy, Slam, Claws, Lift, Toss, Hurl,
    JumpUp, JumpLoop, Land, Hold, HoldWalk, HoldSwing, Stagger, Die, Look,
}

// The Bigfoot on this machine: a hidden cannibal body the host moves (it carries the hitboxes and the network sync)
// and the real model riding on it, 3 m tall, with its own clips.
// Model: "Bigfoot" (https://skfb.ly/pDDtp) by Game-animal ripper, CC BY-NC 4.0.
public class Bigfoot
{
    public static Bigfoot Local;
    public static ulong NetId;
    public const float Height = 3f;
    // The cannibal body is ~1.9 m: scaled so its hitboxes cover the model.
    public const float Scale = Height / 1.9f;

    static readonly Dictionary<BfAnim, string> Clips = new()
    {
        [BfAnim.Idle] = "BigFoot_Idle", [BfAnim.Walk] = "B_Fast_Walk_F", [BfAnim.Run] = "B_Fast_Run", [BfAnim.Sprint] = "F_Fast_Run",
        [BfAnim.Sneak] = "B_Sneak_F", [BfAnim.Roar] = "B_Mocap_Howl_3_new_v2", [BfAnim.Rage] = "B_Mocap_Rage_v2",
        [BfAnim.Combo] = "B_SavageHits_Stepico_Fix_v7", [BfAnim.SwipeL] = "B_TP_Hit_L_v88", [BfAnim.SwipeR] = "B_TP_Hit_R2_v88",
        [BfAnim.Heavy] = "B_Hit_Strong_v6_Fix", [BfAnim.Slam] = "B_FatalFootGroundPunch_Stepico_Fix_v4", [BfAnim.Claws] = "B_FatalClawsGround_CamFix_v1",
        [BfAnim.Lift] = "B_FatalTwoHandThrow_CamFix", [BfAnim.Toss] = "B_ThrowGround_CamFix", [BfAnim.Hurl] = "B_ItemThrow_Spire_v3_TP",
        [BfAnim.JumpUp] = "B_Jump_Up", [BfAnim.JumpLoop] = "B_Jump_Loop", [BfAnim.Land] = "B_Jump",
        [BfAnim.Hold] = "B_TP_Item_Idle", [BfAnim.HoldWalk] = "B_TP_Walk_Item_v2", [BfAnim.HoldSwing] = "B_TP_ItemHit_R1_4",
        [BfAnim.Stagger] = "B_Shock_Reaction_Long__1_", [BfAnim.Die] = "B_Death_1", [BfAnim.Look] = "B_LookAround",
    };

    public readonly VailActor A;
    public readonly IntPtr Ptr;
    public BfModel M;
    readonly List<Renderer> _hidden = new();
    float _nextHide;
    Vector3 _lastPos;
    float _speed;
    BfAnim _act = BfAnim.Idle;
    bool _acting, _actLoop;
    // Layers: the right arm that carries someone while the legs walk; a flinch that covers his face when hit.
    BfModel.Layer _arm, _cover, _cower;
    float _flinchAt = -10;
    bool _flinchHeavy;
    public bool Holding, Dead;
    // Who hangs from his hand: a player id, or a companion actor (moved by the host).
    public ulong HeldPlayer;
    public VailActor HeldActor;

    public bool Alive => A && !A.IsDead() && !Dead;
    public Vector3 Pos => A.transform.position;
    public Vector3 Chest => Pos + Vector3.up * Height * 0.7f;
    public Transform Hand => M?.Bone("RightHand");
    public Vector3 Grip => Hand ? Hand.position : Pos + Vector3.up * Height * 0.75f + A.transform.forward * 1.2f;

    Bigfoot(VailActor a)
    {
        A = a;
        Ptr = a.Pointer;
        _lastPos = a.transform.position;
        Dress();
    }

    public static Bigfoot Take(VailActor a)
    {
        if (Local != null && Local.Ptr == a.Pointer) return Local;
        Drop();
        return Local = new Bigfoot(a);
    }

    public static void Drop()
    {
        Ragdolls.Drop();
        Local?.Undress();
        Local = null;
    }

    static Material _skin, _fur, _eye;

    // The model borrows the game's own character shaders: skin, the alpha-tested fur suit, the eyes.
    void Materials()
    {
        foreach (var smr in A.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            foreach (var m in smr.sharedMaterials)
            {
                if (!m) continue;
                if (!_skin && smr.name == "C1:cb_male_body") _skin = m;
                if (!_eye && smr.name == "C1:cb_male_eyes") _eye = m;
                if (!_fur && m.name == "FursuitUpperBody") _fur = m;
            }
        // Not every cannibal wears the fur suit: any loaded copy of its material does. Looked up once.
        if (!_fur) _fur = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m && m.name.StartsWith("FursuitUpperBody"));
        _fur ??= _skin;
        _eye ??= _skin;
    }

    void Dress()
    {
        Materials();
        BfModel.Read ??= Assets.Bytes;
        M = new BfModel(_skin, _fur, _eye, Height);
        Hide();
        A.transform.localScale = Vector3.one * Scale;
        if (A.GetAnimator() is { } an) an.applyRootMotion = false;
        Place();
        M.Play(Clips[BfAnim.Idle], true, 0.01f);
        _arm = M.AddLayer(Clips[BfAnim.Hold], "RightShoulder");
        _cover = M.AddLayer("B_Walk_BlindingPose", "Spine1");
        _cower = M.AddLayer("B_BlindingPose", "Spine");
    }

    // Hit: an arm comes up over his face for a moment (a heavy blow bends him over it). Not in the middle of a move.
    public void Flinch(bool heavy)
    {
        if (_acting || Dead) return;
        _flinchAt = Time.time;
        _flinchHeavy = heavy;
    }

    // Anything the cannibal body draws (its skin, a weapon the game hands it later) stays off.
    void Hide()
    {
        foreach (var r in A.GetComponentsInChildren<Renderer>(true))
        {
            if (!r || !r.enabled || M != null && r.transform.IsChildOf(M.Root.transform)) continue;
            r.enabled = false;
            _hidden.Add(r);
        }
    }

    void Undress()
    {
        M?.Destroy();
        M = null;
        if (!A) return;
        foreach (var r in _hidden) if (r) r.enabled = true;
        A.transform.localScale = Vector3.one;
    }

    void Place()
    {
        if (M == null || !M.Root) return;
        M.Root.transform.SetPositionAndRotation(A.transform.position, Quaternion.Euler(0, A.transform.eulerAngles.y, 0));
    }

    public static float Length(BfAnim a) => Local?.M != null && Clips.TryGetValue(a, out var c) ? Local.M.ClipLength(c) : 1;

    // A move: played once (or looped until the next one), then back to walking or standing.
    public void Act(BfAnim a, bool loop = false)
    {
        if (M == null || !Clips.TryGetValue(a, out var c)) return;
        _act = a;
        _acting = true;
        _actLoop = loop;
        M.Speed = 1;
        M.Play(c, loop, 0.15f, true);
        if (a == BfAnim.Die) Dead = true;
    }

    public void StopAct() => _acting = false;

    // Every machine: the model rides the body, legs follow how fast it really moves, the held one hangs from his hand.
    public void Late()
    {
        if (!A || M == null) return;
        if (Time.time >= _nextHide) { _nextHide = Time.time + 1; Hide(); }
        var dt = Mathf.Max(Time.deltaTime, 0.001f);
        var v = Core.Flat(A.transform.position - _lastPos).magnitude / dt;
        _lastPos = A.transform.position;
        // A jump or a teleport is not a walk.
        if (v < 40) _speed = Mathf.Lerp(_speed, v, Mathf.Min(1, dt * 5));
        Place();
        if (_acting && !_actLoop && M.Done) _acting = false;
        if (!_acting && !Dead)
        {
            // At their own 2.45 m the clips cover about: walk 1.8 m/s, stride-run 3.2 m/s, lope 5.5 m/s. He is Height/2.45 of that.
            // Arms swing at his sides in all three (the old run held them out in front).
            const float k = Height / 2.45f;
            string clip;
            float rate;
            // Carrying someone: the legs walk, the right arm stays down with them (the old carry walk flapped both arms).
            if (Holding) { clip = _speed > 0.6f ? Clips[BfAnim.Walk] : Clips[BfAnim.Hold]; rate = _speed > 0.6f ? Mathf.Clamp(_speed / (1.8f * k), 0.6f, 1.6f) : 1; }
            else if (_speed < 0.6f) { clip = Clips[BfAnim.Idle]; rate = 1; }
            else if (_speed < 3.5f) { clip = Clips[BfAnim.Walk]; rate = Mathf.Clamp(_speed / (1.8f * k), 0.6f, 1.6f); }
            else if (_speed < 6.5f) { clip = Clips[BfAnim.Run]; rate = Mathf.Clamp(_speed / (3.2f * k), 0.8f, 1.6f); }
            else { clip = Clips[BfAnim.Sprint]; rate = Mathf.Clamp(_speed / (5.5f * k), 0.8f, 2.1f); }
            M.Play(clip, true, 0.25f);
            M.Speed = rate;
        }
        if (_arm != null) _arm.Weight = Mathf.MoveTowards(_arm.Weight, Holding && !_acting ? 1 : 0, dt * 5);
        var ft = Time.time - _flinchAt;
        var fw = _acting || Dead ? 0 : ft < 0.12f ? ft / 0.12f : Mathf.Clamp01(1 - (ft - 0.12f) / (_flinchHeavy ? 0.7f : 0.45f));
        if (_cover != null) _cover.Weight = _flinchHeavy ? 0 : fw * 0.85f;
        if (_cower != null) _cower.Weight = _flinchHeavy ? fw * 0.9f : 0;
        M.Tick(Time.deltaTime);
        // Only he grabs while Slender is not around, so a grab on this machine with him holding is his.
        if (Holding && Dread.BeingGrabbed && Alive && (Slender.Local == null || !Slender.Local.Alive) && LocalPlayer.Transform && LocalPlayer.Vitals.GetHealth() > 0)
        {
            // Lifted by the neck: the body hangs from his fist.
            LocalPlayer.Transform.position = Vector3.Lerp(LocalPlayer.Transform.position, Grip + Vector3.down * 1.7f, 0.6f);
            Dread.StillBody();
        }
        // A body in his fist (a thrown corpse, or Kelvin or Virginia as a shield) hangs limp from his hand.
        Ragdolls.Tick(this);
    }

    public string Describe() => $"bigfoot pos={Pos} alive={Alive} act={_act}/{_acting} speed={_speed:0.0} held={HeldPlayer}/{(HeldActor ? HeldActor.TypeId.ToString() : "-")}";
}
