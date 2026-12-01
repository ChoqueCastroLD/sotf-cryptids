using System.Collections;
using RedLoader;
using Sons.Ai.Vail;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Cryptids;

// Host only: what the Slender Man does.
// Taking the note: everyone near sees him at once, then he executes a cannibal right behind whoever took it.
// From then on he hunts every night in two phases. By day he stands as a dead gray tree that nothing can hurt.
// If he loses everyone he goes back to stalking: he shows up, watches, takes cannibals into the trees.
public static class Brain
{
    static int _gen;
    static Slender S => Slender.Local;
    static Data D => Core.D;
    public static float BossHp { get => D.BossHp; set => D.BossHp = value; }
    public static float BossMax { get => D.BossMax; set => D.BossMax = value; }
    public static int Phase { get => D.Phase; set => D.Phase = value; }
    static float _nextManifest, _nextKidnap, _nextTurn, _nextSweep, _nextFlinch, _lookTime, _grabDamage;
    static bool _watching, _phaseUp, _invuln;
    // Immortal: blows still draw blood but take nothing off him (his fall into phase 2, his failed teleport).
    static bool _immortal, _beastUp, _shieldUp;
    static float _burst, _burstAt, _nextShield;
    static int _hits;
    // Players he just knocked flat: in beast mode he leaves them and goes for the next one.
    static readonly Dictionary<ulong, float> _knocked = new();
    // Health: phase 1 is the first third, phase 2 the rest; below the last third he turns into a beast.
    const float P2 = 2f / 3f, P3 = 1f / 3f;
    static Transform _watchTarget;
    // Network ids change between sessions, so who took the note is only kept for this one.
    static ulong _firstTarget, _noteTaker;
    static VailActor _victim, _execVictim;
    public static readonly HashSet<ulong> ClientSeeing = new();
    static readonly HashSet<ulong> Looted = new();

    public static bool Watching => _watching;
    public static bool Limping => S != null && (S.Wounds & 12) == 4 && D.Stage == Stage.Hunting;
    static float K => Slender.Scale / 1.35f;

    public static VailActor LocalVictim(ulong id) => _execVictim;

    public static void Begin()
    {
        if (D.Stage == Stage.Defeated && Core.Hour >= D.ReturnHour) D.Stage = Stage.Dormant;
        if (D.Stage is Stage.Stalking or Stage.Hunting) Run(false);
    }

    public static void End()
    {
        _gen++;
        _watching = false;
        _invuln = false;
        _immortal = _beastUp = _shieldUp = false;
        _standoff = false;
        _legRegrow = -1;
        _phaseUp = false;
        _noteTaker = 0;
        _holding.Clear();
        ClientDown.Clear();
        // Split copies are real actors the world would save: never leave them behind.
        foreach (var c in _copies.ToArray()) if (c.A) { Core.Held.Remove(c.A.Pointer); if (!c.A.IsDead()) VailActorManager.RemoveActor(c.A); }
        _copies.Clear();
        _victim = _execVictim = null;
        ClientSeeing.Clear();
        Looted.Clear();
    }

    static void Run(bool first)
    {
        var g = ++_gen;
        _invuln = false;
        _immortal = _beastUp = _shieldUp = false;
        _standoff = false;
        _nextManifest = Time.time + (first ? Random.Range(16f, 26f) : Random.Range(40f, 70f));
        _nextKidnap = Time.time + Random.Range(150f, 260f);
        Core.Coro(Life(), () => g == _gen && Core.InGame, Recover).RunCoro();
    }

    // A bug in one of his routines must never leave him frozen and unhittable: clear the fight flags and start over.
    static float _lastRecover = -100;
    static void Recover()
    {
        _invuln = false;
        _immortal = _beastUp = _shieldUp = false;
        _standoff = false;
        try { ResetPose(); } catch (Exception e) { Core.Err(e); }
        TearDown();
        var wait = Mathf.Max(0, _lastRecover + 10 - Time.time);
        _lastRecover = Time.time + wait;
        var g = _gen;
        Core.Coro(Restart(wait, g), () => Core.InGame).RunCoro();
    }

    // Someone struck the gray tree: everyone nearby hears the hollow knock.
    public static void Knock()
    {
        if (S == null || !S.IsTree || Time.time < _nextShrug) return;
        _nextShrug = Time.time + 0.4f;
        Net.Fx(Fx.Shrug, 0, 0);
    }

    static IEnumerator Restart(float wait, int g)
    {
        if (wait > 0) yield return new WaitForSeconds(wait);
        if (g == _gen && Core.InGame && D.Stage is Stage.Stalking or Stage.Hunting) Run(false);
    }

    // The note was taken.
    public static void Wake(ulong by)
    {
        if (D.Stage != Stage.Dormant) return;
        D.Stage = Stage.Stalking;
        D.Dread = Mathf.Max(D.Dread, 0.3f);
        _firstTarget = _noteTaker = by;
        Net.SnapshotNow();
        var g = ++_gen;
        Core.Coro(Intro(by), () => g == _gen && Core.InGame, Recover).RunCoro();
    }

    // Everyone in the fight fell: he is simply gone, and the note is back on its oak, waiting.
    // Only his tally of defeats survives.
    static void Wipe()
    {
        RedLoader.RLog.Msg("[Cryptids] everyone fell: back to the note (" + string.Join(", ", Core.Players.Select(p => $"{p.id} down={IsDown(p)} d={(p.t ? Vector3.Distance(p.t.position, S != null ? S.Pos : p.t.position) : -1):0}")) + ")");
        var defeats = D.Defeats;
        Net.Fx(Fx.Vanish, 0, 0);
        Reset();
        D.Defeats = defeats;
        Net.SnapshotNow();
    }

    public static void Reset()
    {
        _gen++;
        _invuln = false;
        _immortal = _beastUp = _shieldUp = false;
        _standoff = false;
        _legRegrow = -1;
        _phaseUp = false;
        _noteTaker = 0;
        _force = 0;
        ResetPose();
        if (_copies.Count > 0)
        {
            foreach (var c in _copies.ToArray()) KillCopy(c, _copies);
            Net.Fx(Fx.Merge, 0, 0);
        }
        Clones.EndOrb();
        if (S != null && S.A && !S.A.IsDead()) VailActorManager.RemoveActor(S.A);
        Slender.Drop();
        Core.D = new Data();
        Net.SnapshotNow();
    }

    static IEnumerator Life()
    {
        while (true)
        {
            if (D.Stage == Stage.Hunting) { yield return Hunt(); continue; }
            if (D.Stage != Stage.Stalking) yield break;
            if (Time.time >= _nextKidnap)
            {
                yield return Kidnap();
                _nextKidnap = Time.time + Random.Range(240f, 420f);
                continue;
            }
            if (Time.time >= _nextManifest)
            {
                yield return Manifest();
                _nextManifest = Time.time + Random.Range(55f, 140f) * (Core.Night ? 0.6f : 1f) * Mathf.Lerp(1f, 0.55f, D.Dread);
                continue;
            }
            yield return new WaitForSeconds(0.5f);
        }
    }

    public static void Tick()
    {
        if (D.Stage == Stage.Defeated && Core.Hour >= D.ReturnHour)
        {
            D.Stage = Stage.Dormant;
            Slender.Drop();
            D.ActorUid = 0;
        }
        if (Time.time >= _nextSweep)
        {
            _nextSweep = Time.time + 2;
            Slender.Sweep(false);
        }
        if (_invuln && _victim && !_victim.IsDead() && _victim.GetHealth() < 99) _victim.DamageActor(-(100 - _victim.GetHealth()), true);
        var s = S;
        if (s == null || !s.Alive) return;
        if (!Core.Held.Contains(s.Ptr)) Core.Freeze(s.A);
        var hp = s.A.GetHealth();
        var full = _baseHp > 1 ? _baseHp : 100;
        if (hp < full - 0.5f)
        {
            s.A.DamageActor(-(full - hp), true);
            Hit(full - hp);
        }
        if (_watching && _watchTarget && Time.time >= _nextTurn)
        {
            _nextTurn = Time.time + 0.1f;
            var want = Face(s.Pos, _watchTarget.position);
            if (Quaternion.Angle(s.A.transform.rotation, want) > 4) s.A.SetPositionAndRotation(s.Pos, Quaternion.RotateTowards(s.A.transform.rotation, want, 5), true);
        }
    }

    static bool _standoff;
    static float _nextShrug, _baseHp;

    // The body under him is a cannibal with ~100 health. Every blow on it comes straight off his own health,
    // so the body never loses any (several shots in one frame used to kill it and leave a corpse on the ground).
    public static bool Absorb(VailActor a, float dmg)
    {
        // A split copy: the blow comes off its own little health, never the body's (a shotgun blast used to kill the
        // body outright and leave it on the ground as a ragdoll). The split loop takes it down at zero.
        foreach (var c in _copies)
            if (c.A && c.A.Pointer == a.Pointer)
            {
                if (dmg > 0 && c.Hp > 0) { c.Hp -= dmg; Net.Fx(Fx.Hurt, 0, 0.1f); }
                return true;
            }
        if (S == null || !S.A || S.A.Pointer != a.Pointer) return false;
        Hit(dmg);
        return true;
    }

    static void Hit(float dmg)
    {
        if (S == null) return;
        // Falling into phase 2 or failing to teleport: the blood shows, the blow takes nothing.
        if (_immortal && !S.IsTree) { if (dmg > 0) Net.Fx(Fx.Hurt, 0, dmg / 120f); return; }
        if (S.IsTree || _invuln || _standoff)
        {
            // The blow goes nowhere: a dull thump instead of a wound, so players learn to wait.
            if (S.Visible && Time.time >= _nextShrug) { _nextShrug = Time.time + 0.4f; Net.Fx(Fx.Shrug, 0, 0); }
            return;
        }
        if (D.Stage == Stage.Stalking)
        {
            if (!S.Visible) return;
            StartHunt();
            BossHp -= dmg;
            return;
        }
        if (D.Stage != Stage.Hunting) return;
        if (Limping) dmg *= 1.5f;
        BossHp -= dmg;
        _grabDamage += dmg;
        Net.Fx(Fx.Hurt, 0, dmg / 120f);
        if (Phase == 1 && dmg >= 25 && Time.time >= _nextFlinch)
        {
            _nextFlinch = Time.time + 4;
            Anim.Pulse(S.An, "HitBody", 0.3f);
        }
        var f = BossHp / BossMax;
        var w = S.Wounds;
        if (f < 5f / 6f && (w & 1) == 0) Wound(1);
        // A big blow never skips a phase: it stops at the line.
        if (f <= P2 && Phase == 1) { Phase = 2; _phaseUp = true; BossHp = BossMax * P2; f = P2; }
        if (f <= P3 && Phase == 2 && !_phaseUp) { Phase = 3; _beastUp = true; BossHp = BossMax * P3; f = P3; }
        // Hurt hard and fast in phase 2: he walls himself in with trees.
        if (Phase == 2 && dmg > 0)
        {
            _burst = _burst * Mathf.Exp(-(Time.time - _burstAt) / 5f) + dmg;
            _burstAt = Time.time;
            if (_burst > BossMax * 0.05f && Time.time >= _nextShield) { _shieldUp = true; _burst = 0; }
        }
        if (f < 0.5f && (w & 4) == 0)
        {
            Wound(4);
            Anim.Set(S.An, "Limping", true);
            _legRegrow = Time.time + 14;
        }
        if (BossHp <= 0) Die();
    }

    static float _legRegrow = -1;
    static int _force;

    // The torn leg does not stay gone: a while later he stops, shudders and it grows back. He walks again.
    static IEnumerator RegrowLeg()
    {
        _legRegrow = -1;
        _invuln = true;
        S.An.SetFloat("Speed", 0);
        var (_, t) = Core.Nearest(S.Pos, out _);
        S.Show(true);
        if (t) S.Place(S.Pos, Face(S.Pos, t.position), true);
        Net.Fx(Fx.Rage, 0, 0);
        yield return new WaitForSeconds(0.5f);
        if (S == null || !S.Alive) { _invuln = false; yield break; }
        Wound(8);
        yield return new WaitForSeconds(2.8f);
        if (S != null && S.A) Anim.Set(S.An, "Limping", false);
        _invuln = false;
    }

    static void Wound(byte bit)
    {
        S.Wound((byte)(S.Wounds | bit));
        D.Wounds = S.Wounds;
        Net.Fx(Fx.Rage, 0, 0);
        Net.SnapshotNow();
    }

    public static void StartHunt()
    {
        if (S == null || !S.Alive) return;
        _gen++;
        // Whatever routine was cut off here may have left him untouchable: a new fight always starts clean.
        _invuln = false;
        _immortal = _beastUp = _shieldUp = false;
        _standoff = false;
        TearDown();
        ResetPose();
        D.Stage = Stage.Hunting;
        if (BossMax <= 0)
        {
            BossMax = 4500f * (1 + 0.6f * (Core.Players.Count - 1)) * (1 + 0.25f * D.Defeats);
            BossHp = BossMax;
            Phase = 1;
            // A fresh fight: none of the last fight's rage carries over.
            if (S.Frenzy) { S.Frenzy = false; S.Tint(); }
            S.Beast = false;
            S.Fall = 0;
        }
        if (Phase >= 3 && !S.Beast) S.Beast = true;
        // Resumed in phase 2 (lost them, or reloaded while he stalked): his rage comes back with him.
        else if (Phase >= 2 && !_phaseUp && !S.Frenzy)
        {
            if ((D.Wounds & 3) == 1) _phaseUp = true;
            else { S.Frenzy = true; S.Tint(); }
        }
        Net.SnapshotNow();
        var g = _gen;
        Core.Coro(Life(), () => g == _gen && Core.InGame, Recover).RunCoro();
    }

    // A routine cut off halfway can leave split copies, the orb or a held victim behind: take them all down.
    static void TearDown()
    {
        if (_copies.Count > 0 || Clones.HasOrb)
        {
            foreach (var c in _copies.ToArray()) KillCopy(c, _copies);
            Net.Fx(Fx.Merge, 0, 0);
        }
        Clones.EndOrb();
        Core.Relax(_execVictim);
    }

    // Players currently in his hands: always let them go when the fight is cut short.
    static readonly List<ulong> _holding = new();
    static void LetGo()
    {
        foreach (var id in _holding) Net.Fx(Fx.Release, id, 0);
        _holding.Clear();
    }

    static void ResetPose()
    {
        _watching = false;
        LetGo();
        if (_victim && !_victim.IsDead())
        {
            var van = _victim.GetAnimator();
            Anim.Set(van, "BackAwayScared", false);
            Anim.Set(van, "ScaredFace", false);
        }
        // Whoever he had, alive or dead, goes back to the world's normal care.
        Core.Relax(_victim);
        Core.Relax(_execVictim);
        _victim = null;
        if (S == null || !S.A) return;
        S.Release(); Net.SendCarry(0);
        S.Lift = S.LiftL = false;
        S.Slow = false;
        if (S.A.IsDead()) return;
        var an = S.An;
        an.SetFloat("Speed", 0);
        foreach (var p in new[] { "Attack", "TauntFullbody", "HitBody", "ChargeAttack", "Electrocuted", "HitKnockdown", "DistantYell" }) Anim.Set(an, p, false);
        if (S.Fall != 0) Net.Fx(Fx.Downfall, 0, 0);
    }

    static Quaternion Face(Vector3 from, Vector3 to)
    {
        var d = Core.Flat(to - from);
        return d.sqrMagnitude < 0.001f ? Quaternion.identity : Quaternion.LookRotation(d);
    }

    static bool AnySeeing() => Dread.Seeing || ClientSeeing.Any(id => Core.PlayerById(id));

    static Transform PickTarget()
    {
        if (_firstTarget != 0 || Net.Me == 0)
        {
            var t = Core.PlayerById(_firstTarget);
            _firstTarget = 0;
            if (t && !Core.Underground(t.position)) return t;
        }
        var ok = Core.Players.Where(p => p.t && !Core.Underground(p.t.position)).ToList();
        return ok.Count == 0 ? null : ok[Random.Range(0, ok.Count)].t;
    }

    // ---- the actor ----

    static IEnumerator Ensure(Transform near)
    {
        if (S != null && S.Alive) yield break;
        if (S != null) Slender.Drop();
        RemoveOld();
        Vector3 p;
        D.HasTree = false;
        if (!near || !Core.Spot(near, 70, 110, 90, out p, false)) yield break;
        var a = Spawn(p, Face(p, near.position));
        if (!a) yield break;
        Core.Freeze(a);
        _baseHp = a.GetHealth();
        Slender s;
        try { s = Slender.Take(a); }
        catch (Exception e)
        {
            // A body that could not be dressed must not stay behind frozen.
            Core.Err(e);
            Core.Held.Remove(a.Pointer);
            VailActorManager.RemoveActor(a);
            yield break;
        }
        s.Show(false);
        s.Frenzy = D.Stage == Stage.Hunting && Phase >= 2;
        s.Beast = D.Stage == Stage.Hunting && Phase >= 3;
        s.Wound(D.Wounds, true);
        s.Tint(true);
        if ((D.Wounds & 12) == 4) { Anim.Set(s.An, "Limping", true); _legRegrow = Time.time + 14; }
        // Saved between reaching phase 2 and his rage: the arm still has to grow back.
        if (D.Stage == Stage.Hunting && Phase >= 2 && (D.Wounds & 3) == 1) _phaseUp = true;
        D.ActorUid = a.GetWorldSimActor()?.UniqueId ?? 0;
        Net.SnapshotNow();
        yield return new WaitForSeconds(0.6f);
    }

    static VailActor Spawn(Vector3 p, Quaternion rot, VailActorTypeId type = VailActorTypeId.Andy)
    {
        var before = VailActorManager.GetActiveActors().ToArray().Where(x => x).Select(x => x.Pointer).ToHashSet();
        VailWorldSimulation.InstantSpawnActor(type, p, rot, State.Default, Sons.Areas.AreaMask.None, 0);
        return VailActorManager.GetActiveActors().ToArray().Where(x => x && !before.Contains(x.Pointer)).OrderBy(x => Vector3.Distance(x.transform.position, p)).FirstOrDefault();
    }

    // A Slender actor from an earlier session was saved by the world as a plain cannibal. Take it out.
    // The same goes for split copies saved mid-split.
    static void RemoveOld()
    {
        var uids = new HashSet<int>(D.CopyUids);
        if (D.ActorUid != 0) uids.Add(D.ActorUid);
        D.ActorUid = 0;
        D.CopyUids.Clear();
        foreach (var c in _copies) if (c.A && c.A.GetWorldSimActor() is { } live) { uids.Remove(live.UniqueId); D.CopyUids.Add(live.UniqueId); }
        if (uids.Count == 0) return;
        try
        {
            foreach (var a in VailActorManager.GetActiveActors().ToArray())
                if (a && !Core.Held.Contains(a.Pointer) && a.GetWorldSimActor() is { } ws && uids.Remove(ws.UniqueId)) VailActorManager.RemoveActor(a);
            if (uids.Count == 0) return;
            var sim = VailWorldSimulation.Instance();
            foreach (var ws in sim._actors.ToArray())
                if (ws != null && uids.Remove(ws.UniqueId)) sim.RemoveActor(ws);
        }
        catch (Exception e) { Core.Err(e); }
    }

    static IEnumerator Appear(Vector3 p, Quaternion rot, bool slow = true)
    {
        S.Place(p, rot, true);
        S.Slow = slow;
        if (Net.Online) yield return new WaitForSeconds(0.35f);
        if (S == null || !S.Alive) yield break;
        S.Show(true);
        Net.SnapshotNow();
    }

    static void Hide()
    {
        _watching = false;
        if (S == null) return;
        if (S.Visible) Net.Fx(Fx.Vanish, 0, 0);
        S.Show(false);
        S.Slow = false;
        S.Lift = S.LiftL = false;
        Net.SnapshotNow();
    }

    // ---- the note is taken ----

    static IEnumerator Intro(ulong by)
    {
        _invuln = true;
        var t = Core.PlayerById(by) ?? Core.Nearest(Note.PaperPos, out _).t;
        yield return Ensure(t);
        if (S == null || !S.Alive || !t) { _invuln = false; StartOrStalk(); yield break; }
        yield return new WaitForSeconds(1.2f);
        // Everyone near the note sees him at the same moment, each in a different place.
        Net.Fx(Fx.Flash, 0, 2f);
        yield return new WaitForSeconds(3.2f);
        if (!t) { _invuln = false; StartOrStalk(); yield break; }
        // A cannibal is suddenly standing right behind whoever took it.
        var f = Core.Facing(t);
        if (!Core.Ground(t.position - f * 1.3f, out var vp)) vp = t.position - f * 1.3f;
        var v = Spawn(vp, Face(vp, t.position));
        if (!v) { _invuln = false; StartOrStalk(); yield break; }
        _victim = _execVictim = v;
        Core.Freeze(v);
        v.SetPositionAndRotation(vp, Face(vp, t.position), true);
        yield return new WaitForSeconds(3f);
        if (!v || v.IsDead() || S == null || !S.Alive || !t) { _invuln = false; StartOrStalk(); yield break; }
        // He is behind it.
        var back = Core.Flat(v.transform.position - t.position).normalized;
        if (back.sqrMagnitude < 0.01f) back = -f;
        if (!Core.Ground(v.transform.position + back * 1.6f * K, out var sp)) sp = v.transform.position + back * 1.6f * K;
        yield return Appear(sp, Face(sp, v.transform.position), false);
        Net.Fx(Fx.Sting, 0, 0);
        yield return new WaitForSeconds(0.4f);
        if (!v || v.IsDead()) { _invuln = false; StartOrStalk(); yield break; }
        v.SetPositionAndRotation(v.transform.position, Face(v.transform.position, S.Pos), true);
        var van = v.GetAnimator();
        Anim.Set(van, "BackAwayScared", true);
        Anim.Set(van, "ScaredFace", true);
        Voice(v, "freakout");
        yield return new WaitForSeconds(0.9f);
        if (!v || v.IsDead()) { _invuln = false; StartOrStalk(); yield break; }
        S.Lift = true;
        Net.SnapshotNow();
        yield return new WaitForSeconds(0.5f);
        Anim.Set(van, "BackAwayScared", false);
        var vhead = v.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "C1:C_head0_SC" && !x.GetComponent<Rigidbody>());
        var off = vhead ? S.Hand.position - vhead.position + Vector3.down * 0.15f : Vector3.zero;
        v.SetPositionAndRotation(v.transform.position + off, Face(v.transform.position, S.Pos), true);
        yield return null;
        Core.Held.Remove(v.Pointer);
        v.ForceDeath();
        for (var i = 0; i < 40; i++)
        {
            yield return null;
            if (Carry.HeadOf(v) is { } rb && !rb.isKinematic) break;
        }
        S.Hold(v);
        Net.SendCarry(Net.IdOf(v));
        yield return new WaitForSeconds(1.4f);
        // The hand closes.
        Net.Fx(Fx.HeadPop, Net.IdOf(v), 0);
        yield return new WaitForSeconds(0.9f);
        S.Release(); Net.SendCarry(0);
        Core.Relax(v);
        S.Lift = false;
        Net.SnapshotNow();
        yield return new WaitForSeconds(0.5f);
        Net.Fx(Fx.Morph, 0, 0);
        Hide();
        _victim = null;
        _invuln = false;
        yield return new WaitForSeconds(2f);
        StartHunt();
    }

    static void StartOrStalk()
    {
        if (S != null && S.Alive) StartHunt();
        else Run(true);
    }

    // ---- stalking ----

    static IEnumerator Manifest()
    {
        var t = PickTarget();
        if (!t) yield break;
        yield return Ensure(t);
        if (S == null || !S.Alive || !t) yield break;
        var dr = D.Dread;
        if (!Core.Spot(t, Mathf.Lerp(20, 11, dr), Mathf.Lerp(46, 26, dr), 75, out var p)) yield break;
        yield return Appear(p, Face(p, t.position));
        _watching = true;
        _watchTarget = t;
        _lookTime = 0;
        D.Dread = Mathf.Min(1, D.Dread + 0.03f);
        var until = Time.time + Random.Range(12f, 24f);
        float unseen = 0;
        while (Time.time < until && t && S != null && S.Alive && D.Stage == Stage.Stalking)
        {
            yield return new WaitForSeconds(0.1f);
            var seen = AnySeeing();
            _lookTime = seen ? _lookTime + 0.1f : Mathf.Max(0, _lookTime - 0.2f);
            unseen = seen ? 0 : unseen + 0.1f;
            var (nid, nt) = Core.Nearest(S.Pos, out var nd);
            if (_lookTime > 1.8f)
            {
                D.Dread = Mathf.Min(1, D.Dread + 0.05f);
                break;
            }
            if (nd < 7.5f)
            {
                if (nt && D.Dread > 0.4f && Random.value < 0.65f) yield return Scare(nt, nid);
                break;
            }
            if (unseen > 5 && Vector3.Distance(S.Pos, t.position) > 15 && Random.value < 0.04f)
            {
                unseen = 0;
                Hide();
                yield return new WaitForSeconds(Random.Range(0.5f, 1.5f));
                var d = Vector3.Distance(S.Pos, t.position) * Random.Range(0.5f, 0.7f);
                if (!t || !Core.Spot(t, d * 0.85f, d * 1.15f, 70, out p)) break;
                yield return Appear(p, Face(p, t.position));
                _watching = true;
            }
        }
        if (D.Stage == Stage.Stalking) Hide();
    }

    // He is suddenly right there.
    static IEnumerator Scare(Transform t, ulong id)
    {
        var f = Core.Facing(t);
        if (!Core.Ground(t.position + f * 2.3f, out var p) || !Core.Clear(p, 0.25f))
            if (!Core.Ground(t.position - f * 2.3f, out p) || !Core.Clear(p, 0.25f)) yield break;
        _watching = false;
        S.Place(p, Face(p, t.position), true);
        S.Slow = false;
        S.Show(true);
        Net.SnapshotNow();
        Net.Fx(Fx.Sting, id, 0);
        D.Dread = Mathf.Min(1, D.Dread + 0.08f);
        if (Random.value < 0.5f) yield return Attack(t);
        else yield return Still(t, 1.3f);
        yield return new WaitForSeconds(0.3f);
    }

    // ---- taking a cannibal ----

    static readonly HashSet<IntPtr> Executed = new();

    // The closest living cannibal or mutant within reach of the fight.
    static VailActor Rival()
    {
        if (S == null || !S.A) return null;
        VailActor best = null;
        var bestD = 22f;
        foreach (var a in VailActorManager.GetActiveActors().ToArray())
        {
            if (!a || a.Pointer == S.Ptr || a.IsDead() || Core.Held.Contains(a.Pointer) || Executed.Contains(a.Pointer)) continue;
            if (a.ClassId is not (VailActorClassId.Cannibal or VailActorClassId.Creepy)) continue;
            if (a.TypeId is VailActorTypeId.Virginia or VailActorTypeId.Robby) continue;
            if (Core.Underground(a.transform.position)) continue;
            var d = Vector3.Distance(a.transform.position, S.Pos);
            if (d < bestD) { bestD = d; best = a; }
        }
        return best;
    }

    // He is behind it, lifts it by the head and crushes it. Players see it, nothing interrupts it.
    static IEnumerator Execute(VailActor v)
    {
        Executed.Add(v.Pointer);
        _execVictim = v;
        _invuln = true;
        try
        {
            var vp = v.transform.position;
            var back = -Core.Facing(v.transform);
            if (!Core.Ground(vp + back * 1.6f * K, out var sp)) sp = vp + back * 1.6f * K;
            Hide();
            Core.Freeze(v);
            yield return new WaitForSeconds(0.2f);
            if (S == null || !S.Alive || !v || v.IsDead()) yield break;
            yield return Appear(sp, Face(sp, v.transform.position), false);
            Net.Fx(Fx.Sting, 0, 0);
            v.SetPositionAndRotation(v.transform.position, Face(v.transform.position, S.Pos), true);
            var van = v.GetAnimator();
            Anim.Set(van, "BackAwayScared", true);
            Voice(v, "freakout");
            yield return new WaitForSeconds(0.6f);
            if (S == null || !S.Alive || !v || v.IsDead()) yield break;
            S.Lift = true;
            Net.SnapshotNow();
            yield return new WaitForSeconds(0.45f);
            if (S == null || !S.Alive || !v) yield break;
            Anim.Set(van, "BackAwayScared", false);
            var vhead = v.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "C1:C_head0_SC" && !x.GetComponent<Rigidbody>());
            if (vhead)
            {
                var off = S.Hand.position - vhead.position + Vector3.down * 0.15f;
                v.SetPositionAndRotation(v.transform.position + off, Face(v.transform.position, S.Pos), true);
            }
            yield return null;
            Core.Held.Remove(v.Pointer);
            v.ForceDeath();
            for (var i = 0; i < 40; i++)
            {
                yield return null;
                if (Carry.HeadOf(v) is { } rb && !rb.isKinematic) break;
            }
            if (S == null || !S.Alive) yield break;
            S.Hold(v);
            Net.SendCarry(Net.IdOf(v));
            yield return new WaitForSeconds(0.9f);
            _execVictim = v;
            Net.Fx(Fx.HeadPop, Net.IdOf(v), 0);
            yield return new WaitForSeconds(0.6f);
        }
        finally
        {
            if (S != null && S.A)
            {
                S.Release(); Net.SendCarry(0);
                S.Lift = false;
                Net.SnapshotNow();
            }
            Core.Relax(v);
            _invuln = false;
        }
    }

    static VailActor FindVictim()
    {
        VailActor best = null;
        var bestScore = -1f;
        foreach (var a in VailActorManager.GetActiveActors().ToArray())
        {
            if (!a || a.ClassId != VailActorClassId.Cannibal || a.IsDead() || Core.Held.Contains(a.Pointer) || (S != null && a.Pointer == S.Ptr)) continue;
            if (a.TypeId is VailActorTypeId.FacelessMale or VailActorTypeId.HeavyMale or VailActorTypeId.FatMale or VailActorTypeId.FatFemale) continue;
            var (_, t) = Core.Nearest(a.transform.position, out var d);
            if (!t || d < 18 || d > 85 || Core.Underground(a.transform.position)) continue;
            var score = (Core.Sight(Core.Eye(t), a.transform.position + Vector3.up * 1.4f, a.transform) ? 2 : 0) + Random.value - d / 100;
            if (score > bestScore) { bestScore = score; best = a; }
        }
        return best;
    }

    static IEnumerator Kidnap()
    {
        var v = FindVictim();
        if (!v) yield break;
        var (_, witness) = Core.Nearest(v.transform.position, out _);
        yield return Ensure(witness);
        if (S == null || !S.Alive || !v || v.IsDead()) yield break;
        var vp = v.transform.position;
        var spot = vp - v.transform.forward * 2.2f;
        if (!Core.Ground(spot, out var p) || !Core.Clear(p, 0.28f))
        {
            spot = vp + v.transform.right * (Random.value < 0.5f ? 2.2f : -2.2f);
            if (!Core.Ground(spot, out p) || !Core.Clear(p, 0.28f)) yield break;
        }
        _victim = v;
        Core.Freeze(v);
        yield return Appear(p, Face(p, vp), false);
        yield return new WaitForSeconds(1.0f);
        if (!v || v.IsDead()) { ResetPose(); Hide(); yield break; }
        v.SetPositionAndRotation(v.transform.position, Face(v.transform.position, S.Pos), true);
        var van = v.GetAnimator();
        Anim.Set(van, "BackAwayScared", true);
        Anim.Set(van, "ScaredFace", true);
        Voice(v, "freakout");
        yield return new WaitForSeconds(1.3f);
        if (!v || v.IsDead()) { ResetPose(); Hide(); yield break; }
        S.Lift = true;
        Net.SnapshotNow();
        yield return new WaitForSeconds(0.5f);
        if (!v || v.IsDead()) { ResetPose(); Hide(); yield break; }
        Anim.Set(van, "BackAwayScared", false);
        var vhead = v.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "C1:C_head0_SC" && !x.GetComponent<Rigidbody>());
        var off = vhead ? S.Hand.position - vhead.position + Vector3.down * 0.15f : Vector3.zero;
        v.SetPositionAndRotation(v.transform.position + off, Face(v.transform.position, S.Pos), true);
        yield return null;
        Core.Held.Remove(v.Pointer);
        _victim = null;
        v.ForceDeath();
        for (var i = 0; i < 40; i++)
        {
            yield return null;
            if (Carry.HeadOf(v) is { } rb && !rb.isKinematic) break;
        }
        S.Hold(v);
        Net.SendCarry(Net.IdOf(v));
        D.Dread = Mathf.Min(1, D.Dread + 0.06f);
        yield return new WaitForSeconds(2.2f);
        var (_, nt) = Core.Nearest(S.Pos, out _);
        var away = nt ? Face(nt.position, S.Pos) : S.A.transform.rotation;
        S.Place(S.Pos, away, true);
        S.A._goalRotation = away;
        S.An.SetFloat("Speed", 0.5f);
        yield return new WaitForSeconds(4.5f);
        S.An.SetFloat("Speed", 0);
        var at = S.Pos;
        S.Release(); Net.SendCarry(0);
        S.Lift = false;
        Hide();
        yield return null;
        Hangings.HangNear(v, at);
    }

    static void Voice(VailActor v, string what)
    {
        var who = v._isFemale ? "regular_female_01" : "regular_male_01";
        if (v._isFemale && what == "freakout") what = "scream_at_player_threaten";
        var path = $"event:/mutants/mutant_jack/{who}/{who}_{what}";
        Net.PlayVoice(v, path);
        Net.SendVoice(v, path);
    }

    // ---- the hunt ----

    const float Radius = 150;

    static IEnumerator Hunt()
    {
        while (D.Stage == Stage.Hunting)
        {
            if (S == null || !S.Alive)
            {
                var (_, any) = Core.Nearest(Note.PaperPos, out _);
                yield return Ensure(any);
                if (S == null || !S.Alive) { yield return new WaitForSeconds(2f); continue; }
            }
            if (S.IsTree) yield return Awaken();
            yield return Fight();
        }
    }

    static IEnumerator Awaken()
    {
        var (_, t) = Core.Nearest(S.Pos, out _);
        Net.Fx(Fx.Morph, 0, 0);
        D.HasTree = false;
        S.SetTree(false);
        if (t) S.Place(S.Pos, Face(S.Pos, t.position), true);
        S.Show(true);
        Net.SnapshotNow();
        yield return Still(t, 1.4f);
    }

    // The players he can reach, and the one he wants: whoever is most alone, more often the one who took the note.
    static (ulong id, Transform t) Target(ulong prefer)
    {
        (ulong, Transform) best = default;
        var bestScore = float.MinValue;
        foreach (var p in Core.Players)
        {
            if (!p.t || IsDown(p) || Core.Underground(p.t.position) || Core.InWater(p.t.position) || Vector3.Distance(p.t.position, S.Pos) > Radius) continue;
            var alone = 60f;
            foreach (var o in Core.Players)
                if (o.t && o.id != p.id) alone = Mathf.Min(alone, Vector3.Distance(o.t.position, p.t.position));
            var score = alone + Random.Range(0f, 25f) + (p.id == prefer ? 15 : 0) - Vector3.Distance(p.t.position, S.Pos) * 0.1f;
            if (score > bestScore) { bestScore = score; best = p; }
        }
        return best;
    }

    static IEnumerator Fight()
    {
        var prefer = _firstTarget != 0 ? _firstTarget : _noteTaker;
        _firstTarget = 0;
        Executed.Clear();
        S.Slow = false;
        float nextSplit = Time.time + Random.Range(60f, 90f), nextScream = Time.time + Random.Range(110f, 150f), nextBlink = Time.time + 1.5f, nextGaze = Time.time + 12, nextGrab = Time.time + 6, nextAttack = 0, lastNear = Time.time, nextPick = 0, lastFall = -100, nextShore = 0;
        var shoreTry = 0;
        var lastPos = S.Pos;
        var nextStuck = Time.time + 1.5f;
        var stuck = false;
        var sees = true;
        var nextSight = 0f;
        var nextRival = Time.time + 1f;
        // Phase 2 set pieces: felled trees, the charge, the throw.
        float nextFell = Time.time + 25, nextCharge = Time.time + 12, nextHurl = Time.time + 8;
        (ulong id, Transform t) tgt = default;
        while (D.Stage == Stage.Hunting && S != null && S.Alive && !S.IsTree)
        {
            if (_legRegrow > 0 && Time.time >= _legRegrow && S.Visible)
            {
                yield return RegrowLeg();
                nextAttack = Time.time + 1;
                continue;
            }
            if (_phaseUp)
            {
                _phaseUp = false;
                yield return Downfall();
                nextBlink = Time.time + 1;
                nextFell = Time.time + 25;
                nextCharge = Time.time + 12;
                nextHurl = Time.time + 8;
                _nextShield = Time.time + 20;
                nextScream = Mathf.Max(nextScream, Time.time + 40);
                nextSplit = Mathf.Max(nextSplit, Time.time + 40);
                continue;
            }
            if (_beastUp)
            {
                _beastUp = false;
                _shieldUp = false;
                yield return BeastUp();
                nextAttack = Time.time + 0.5f;
                continue;
            }
            if (_shieldUp && Phase == 2 && S.Visible)
            {
                _shieldUp = false;
                yield return Shield();
                _nextShield = Time.time + 60;
                nextBlink = 0;
                nextAttack = Time.time + 1;
                continue;
            }
            _shieldUp = false;
            // Nothing else hunts in his forest: any cannibal or mutant near the fight dies first.
            if (Phase >= 2 && Time.time >= nextRival)
            {
                nextRival = Time.time + 2f;
                if (Rival() is { } rv)
                {
                    yield return Execute(rv);
                    nextRival = Time.time + 25;
                    nextBlink = Time.time + 1.5f;
                    nextAttack = Time.time + 0.8f;
                    continue;
                }
            }
            if (Time.time >= nextPick || !tgt.t)
            {
                nextPick = Time.time + (Phase == 1 ? 6 : 3);
                tgt = Phase >= 3 ? Nearest() : Target(prefer);
            }
            var (id, t) = tgt;
            if (!t)
            {
                // Nobody he may touch. Swimmers: he waits at the shore, staring, and cannot be hurt either,
                // so the water is a truce, not a turret. Everyone down: he stands over them, then leaves.
                var swimmer = Core.Players.Where(p => p.t && !IsDown(p) && Core.InWater(p.t.position) && Vector3.Distance(p.t.position, S.Pos) < Radius)
                    .OrderBy(p => Vector3.Distance(p.t.position, S.Pos)).FirstOrDefault();
                S.An.SetFloat("Speed", 0);
                if (swimmer.t)
                {
                    _standoff = true;
                    lastNear = Time.time;
                    var want = Face(S.Pos, swimmer.t.position);
                    if (!S.Visible && Time.time >= nextShore)
                    {
                        // Out of sight while they swim: he shows up on the nearest bank, watching.
                        // One direction per beat, so the search never lands in a single frame.
                        var sw = swimmer.t.position;
                        var d0 = (shoreTry++ % 4) switch { 0 => S.Pos - sw, 1 => sw - S.Pos, 2 => Vector3.Cross(Vector3.up, S.Pos - sw), _ => Vector3.Cross(S.Pos - sw, Vector3.up) };
                        nextShore = Time.time + (shoreTry % 4 == 0 ? 3 : 0.5f);
                        var dv = new Vector3(d0.x, 0, d0.z);
                        if (dv.sqrMagnitude > 0.01f)
                        {
                            dv.Normalize();
                            for (var r = 4f; r <= 40f; r += 3f)
                                if (Core.Ground(sw + dv * r, out var bank) && !Core.InWater(bank) && Core.Clear(bank, 0.3f))
                                {
                                    yield return Appear(bank, Face(bank, sw));
                                    shoreTry = 0;
                                    break;
                                }
                        }
                        if (S == null || !S.Alive) yield break;
                        want = Face(S.Pos, swimmer.t.position);
                    }
                    if (S.Visible && Quaternion.Angle(S.A.transform.rotation, want) > 8) S.A.SetPositionAndRotation(S.Pos, Quaternion.RotateTowards(S.A.transform.rotation, want, 20), true);
                }
                else
                {
                    _standoff = false;
                    // Nobody left standing near him: if anyone fell in this fight, it is a wipe.
                    if (Core.Players.Any(p => p.t && IsDown(p) && Vector3.Distance(p.t.position, S.Pos) < Radius)) lastFall = Time.time;
                    var standing = Core.Players.Any(p => p.t && !IsDown(p) && Vector3.Distance(p.t.position, S.Pos) < Radius * 2);
                    if (!standing && Time.time - lastFall < 30 && Time.time - lastNear > 10) { Wipe(); yield break; }
                    if (Time.time - lastNear > 20) { Leash(); yield break; }
                }
                yield return new WaitForSeconds(0.5f);
                continue;
            }
            _standoff = false;
            lastNear = Time.time;
            if (Core.InWater(t.position) || IsDown(tgt)) { tgt = default; S.An.SetFloat("Speed", 0); yield return new WaitForSeconds(0.5f); continue; }
            var d = Vector3.Distance(S.Pos, t.position);
            if (Time.time >= nextSight)
            {
                nextSight = Time.time + 0.2f;
                sees = Core.Sight(S.Pos + Vector3.up * 2.2f * K, Core.Eye(t), t);
            }
            if (Time.time >= nextStuck)
            {
                stuck = d > 3.5f && Vector3.Distance(lastPos, S.Pos) < 0.5f;
                lastPos = S.Pos;
                nextStuck = Time.time + 1.5f;
            }
            if (_force == 1) { _force = 0; nextSplit = 0; nextScream = Time.time + 60; }
            if (_force == 2) { _force = 0; nextScream = 0; nextSplit = Mathf.Max(nextSplit, Time.time + 60); }
            if (_force == 3) { _force = 0; nextBlink = 0; }
            if (_force == 5) { _force = 0; nextFell = 0; nextScream = Mathf.Max(nextScream, Time.time + 30); nextSplit = Mathf.Max(nextSplit, Time.time + 30); }
            if (_force == 6) { _force = 0; yield return Charge(t); nextCharge = Time.time + 20; nextAttack = Time.time + 1; continue; }
            if (_force == 7) { _force = 0; nextHurl = 0; yield return Hurl(t, id, true); nextAttack = Time.time + 2; continue; }
            // Beast: no teleports, no tricks. He walks into them and tears at whoever is nearest.
            if (Phase >= 3)
            {
                // The one he just knocked down: he looms over them while they get up.
                if (S.Visible && d <= 2.9f * K && Knocked(id))
                {
                    S.An.SetFloat("Speed", 0);
                    S.Place(S.Pos, Face(S.Pos, t.position), true);
                    nextAttack = Mathf.Max(nextAttack, Time.time + 0.6f);
                    yield return null;
                    continue;
                }
                if (S.Visible && d <= 2.9f * K && Time.time >= nextAttack)
                {
                    yield return Attack(t, true);
                    if (_hits > 0 && Random.value < 0.6f && S != null && S.Alive && t && Vector3.Distance(S.Pos, t.position) < 3.3f * K) yield return Attack(t, true);
                    if (_hits > 0) { tgt = Nearest(); nextPick = Time.time + 4; }
                    nextAttack = Time.time + (Solo ? 1.1f : 0.7f);
                    continue;
                }
                // He can no longer vanish at will: only when he has lost them or is stuck does he force one through.
                if (!S.Visible || d > 32 || stuck)
                {
                    yield return Blink(t, id, false);
                    stuck = false;
                    lastPos = S != null && S.A ? S.Pos : lastPos;
                    nextStuck = Time.time + 3f;
                    continue;
                }
                Chase(t, d);
                yield return null;
                continue;
            }
            if (Phase == 2 && Time.time >= nextFell && Time.time + 15 < nextScream && Time.time + 15 < nextSplit)
            {
                yield return Timber();
                nextFell = Time.time + Random.Range(70f, 100f);
                nextScream = Mathf.Max(nextScream, Time.time + 30);
                nextSplit = Mathf.Max(nextSplit, Time.time + 30);
                nextCharge = Mathf.Max(nextCharge, Time.time + 10);
                nextBlink = 0;
                nextAttack = Time.time + 1;
                continue;
            }
            if (_force == 4)
            {
                _force = 0;
                var fr = Core.Facing(t);
                if (!Core.Ground(t.position + fr * 1.6f, out var gp)) gp = t.position + fr * 1.6f;
                yield return Appear(gp, Face(gp, t.position), false);
                yield return Grab(t, id);
                nextAttack = Time.time + 2.5f;
                continue;
            }
            if (Time.time >= nextSplit && Time.time + 15 < nextScream)
            {
                yield return Split();
                nextSplit = Time.time + Random.Range(110f, 150f);
                // Breathing room: never two set pieces back to back.
                nextScream = Mathf.Max(nextScream, Time.time + 40);
                nextBlink = Time.time + 3;
                nextAttack = Time.time + 1;
                continue;
            }
            if (Time.time >= nextScream)
            {
                yield return Screamer();
                nextScream = Time.time + Random.Range(140f, 200f);
                nextSplit = Mathf.Max(nextSplit, Time.time + 40);
                nextBlink = Time.time + 3;
                nextAttack = Time.time + 1;
                continue;
            }
            if (S.Visible && d <= 2.9f * K && Time.time >= nextAttack)
            {
                if (Phase == 2 && Time.time >= nextHurl && Random.value < 0.5f)
                {
                    var hurled = false;
                    yield return Hurl(t, id, false, () => hurled = true);
                    nextHurl = Time.time + Random.Range(25f, 35f);
                    if (hurled) { nextAttack = Time.time + 2.5f; nextGrab = Mathf.Max(nextGrab, Time.time + 8); continue; }
                }
                if (Phase >= 2 && Time.time >= nextGrab && Random.value < 0.55f)
                {
                    yield return Grab(t, id);
                    nextGrab = Time.time + (Solo ? Random.Range(20f, 28f) : Random.Range(10f, 15f));
                    // Whoever tore free gets a beat to run before the next blow.
                    nextAttack = Time.time + 2.5f;
                    // Alone, he lets go and fades back: a moment to breathe before he comes again.
                    if (Solo && S != null && S.Alive) { Hide(); yield return new WaitForSeconds(Random.Range(3.5f, 5f)); nextBlink = 0; nextAttack = Time.time + 1.5f; continue; }
                }
                else
                {
                    yield return Attack(t);
                    // Frantic: he is already on the next one.
                    if (Phase >= 2 && Random.value < 0.55f && Core.Players.Any(p => p.t && p.t.Pointer != t.Pointer && !IsDown(p) && !Core.InWater(p.t.position) && Vector3.Distance(p.t.position, S.Pos) < 45))
                    {
                        var other = Core.Players.Where(p => p.t && p.t.Pointer != t.Pointer && !IsDown(p) && !Core.InWater(p.t.position) && Vector3.Distance(p.t.position, S.Pos) < 45).OrderBy(_ => Random.value).First();
                        yield return Blink(other.t, other.id, true);
                        tgt = other;
                        nextPick = Time.time + 3;
                    }
                }
                nextAttack = Time.time + (Phase == 1 ? 2.4f : Solo ? 1.8f : 1.2f);
                continue;
            }
            if (S.Visible && Time.time >= nextGaze && d is > 5 and < 30 && sees)
            {
                yield return Gaze(t);
                nextGaze = Time.time + (Phase == 1 ? 18 : 11) + Random.Range(0f, 4f);
                continue;
            }
            // Limping he cannot blink: the lost leg is the players' window.
            if ((Time.time >= nextBlink && (!Limping || !S.Visible)) || d > 22 || stuck || (!sees && d > 8 && !Limping))
            {
                // Mostly the readable stalking rhythm; sometimes, in phase 2, a sudden blink.
                if (d > 6 && (Phase == 1 || Random.value < 0.6f)) yield return Pattern(t, id);
                else yield return Blink(t, id, Phase >= 2);
                nextBlink = Time.time + (Phase == 1 ? Random.Range(6f, 10f) : Solo ? Random.Range(5f, 8f) : Random.Range(2.5f, 5f));
                stuck = false;
                lastPos = S != null && S.A ? S.Pos : lastPos;
                nextStuck = Time.time + 1.5f;
                continue;
            }
            Chase(t, d);
            yield return null;
        }
        if (S != null && S.A && !S.A.IsDead()) S.An.SetFloat("Speed", 0);
    }

    // He never runs: a slow walk straight at them, the same pace in every phase.
    // Close in, he turns on the spot to face them before stepping again, so he can't orbit them.
    static void Chase(Transform t, float d)
    {
        S.An.SetFloat("Speed", Step(S.A, t.position, d));
    }

    static float Step(VailActor a, Vector3 to, float d)
    {
        var pos = a.transform.position;
        var want = Face(pos, to);
        var ang = Quaternion.Angle(a.transform.rotation, want);
        a._goalRotation = want;
        var close = d < 6 * K;
        if (ang > 50 || close && ang > 4) a.SetPositionAndRotation(pos, Quaternion.RotateTowards(a.transform.rotation, want, close ? 400 * Time.deltaTime : 12), true);
        if (d < 2.4f * K || close && ang > 30) return 0;
        return d < 3.5f * K || Limping ? 0.3f : 0.5f;
    }

    static float Yaw(Vector3 dir) { var y = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg; return y < 0 ? y + 360 : y; }

    static bool Knocked(ulong id) => _knocked.TryGetValue(id, out var t) && Time.time - t < 6;

    // Knocked flat and shoved away along the heading.
    static void KnockDown(ulong id, Vector3 dir, int damage)
    {
        _knocked[id] = Time.time;
        Net.Fx(Fx.Knock, id, damage * 1000 + Mathf.Round(Yaw(dir)) % 360);
    }

    // Beast: whoever is closest and still on their feet.
    static (ulong id, Transform t) Nearest()
    {
        var ok = Core.Players.Where(p => p.t && !IsDown(p) && !Core.InWater(p.t.position) && Vector3.Distance(p.t.position, S.Pos) < Radius * 2).ToList();
        var fresh = ok.Where(p => !Knocked(p.id)).ToList();
        return (fresh.Count > 0 ? fresh : ok).OrderBy(p => Vector3.Distance(p.t.position, S.Pos)).FirstOrDefault();
    }

    static IEnumerator Attack(Transform t, bool knock = false)
    {
        _hits = 0;
        S.An.SetFloat("Speed", 0);
        S.Place(S.Pos, Face(S.Pos, t.position), true);
        S.An.SetInteger("AttackType", Random.value < 0.5f ? 2 : 3);
        Anim.Set(S.An, "Attack", true);
        yield return new WaitForSeconds(0.5f);
        if (S == null || !S.A) yield break;
        // The blow lands on whoever is still in front of him and in reach.
        foreach (var p in Core.Players)
        {
            if (!p.t || IsDown(p) || Core.InWater(p.t.position)) continue;
            var to = p.t.position - S.Pos;
            if (Core.Flat(to).magnitude > 3.1f * K || Vector3.Angle(Core.Flat(S.A.transform.forward), Core.Flat(to)) > 70) continue;
            _hits++;
            // Someone just knocked flat gets time to stand up: a blow, not another knockdown.
            if (knock && !Knocked(p.id)) KnockDown(p.id, Core.Flat(to).normalized, 14);
            else Net.Fx(Fx.Strike, p.id, Phase >= 2 ? 15 : 11);
        }
        yield return new WaitForSeconds(0.45f);
        if (S == null || !S.A) yield break;
        Anim.Set(S.An, "Attack", false);
        yield return new WaitForSeconds(Phase >= 2 ? 0.1f : 0.25f);
    }

    // He just stands and looks, head tilted. No roar: the silence and the static do the work.
    static IEnumerator Still(Transform t, float secs)
    {
        S.An.SetFloat("Speed", 0);
        if (t) S.Place(S.Pos, Face(S.Pos, t.position), true);
        Net.Fx(Fx.Morph, 0, 0);
        yield return new WaitForSeconds(secs);
    }

    // DON'T LOOK AT HIM: static builds, then everyone still looking at him is hurt.
    static IEnumerator Gaze(Transform t)
    {
        S.An.SetFloat("Speed", 0);
        S.Place(S.Pos, Face(S.Pos, t.position), true);
        var charge = Phase == 1 ? 1.9f : 1.4f;
        Net.Fx(Fx.GazeStart, 0, charge);
        yield return new WaitForSeconds(charge);
        if (S == null || !S.Alive) yield break;
        Net.Fx(Fx.GazeHit, 0, Phase == 1 ? 20 : 30);
        yield return new WaitForSeconds(0.5f);
    }

    // He lifts one player by the head, or in phase 2 two at once, one in each hand.
    // He only lets go when the others hurt him enough, or after a while.
    static IEnumerator Grab(Transform t, ulong id)
    {
        S.An.SetFloat("Speed", 0);
        S.Place(S.Pos, Face(S.Pos, t.position), true);
        var second = (S.Wounds & 1) == 0 || (S.Wounds & 2) != 0
            ? Core.Players.Where(p => p.t && p.id != id && !IsDown(p) && !Core.InWater(p.t.position) && Vector3.Distance(p.t.position, t.position) < 10).OrderBy(p => Vector3.Distance(p.t.position, t.position)).FirstOrDefault()
            : default;
        S.Lift = true;
        S.LiftL = second.t;
        Net.SnapshotNow();
        yield return new WaitForSeconds(0.35f);
        // Whoever is held can struggle free (mash E); friends can also free them by hurting him.
        var hold = Solo ? 5f : 6f;
        _freed.Clear();
        var secs = (int)hold + 1;
        Net.Fx(Fx.Grab, id, secs);
        _holding.Add(id);
        if (second.t) { Net.Fx(Fx.Grab, second.id, 100 + secs); _holding.Add(second.id); }
        RedLoader.RLog.Msg($"[Cryptids] grab first={id} second={(second.t ? second.id.ToString() : "none")}");
        _grabDamage = 0;
        var until = Time.time + hold;
        var need = BossMax * (second.t ? 0.017f : 0.01f);
        bool Fell(ulong pid) => !Core.Players.Any(p => p.id == pid && p.t && !IsDown(p));
        while (Time.time < until && _grabDamage < need && !_freed.Contains(id) && !Fell(id) && S != null && S.Alive && D.Stage == Stage.Hunting)
        {
            if (second.t && (_freed.Contains(second.id) || Fell(second.id)))
            {
                Net.Fx(Fx.Release, second.id, 0);
                _holding.Remove(second.id);
                second = default;
                S.LiftL = false;
                Net.SnapshotNow();
            }
            yield return new WaitForSeconds(0.1f);
        }
        var struggled = _freed.Contains(id);
        LetGo();
        if (S == null || !S.A) yield break;
        S.Lift = S.LiftL = false;
        Net.SnapshotNow();
        if ((_grabDamage >= need || struggled) && S.Alive) Anim.Pulse(S.An, "HitBody", 0.3f);
        yield return new WaitForSeconds(0.6f);
    }

    // Gone in a crackle, then right behind (or in front of) the player.
    // His readable rhythm: seen far off, gone, seen closer, gone longer, then right behind you and he strikes.
    // Each step is a warning a player can learn to read and turn around in time.
    static IEnumerator Pattern(Transform t, ulong id)
    {
        bool Ok() => S != null && S.Alive && t && !Core.InWater(t.position) && D.Stage == Stage.Hunting;
        foreach (var (lo, hi, look, gone) in new[] { (18f, 22f, 2.5f, 5f), (9f, 11f, 2f, Random.Range(4f, 7f)) })
        {
            Hide();
            Net.Fx(Fx.Thump, 0, 0);
            yield return new WaitForSeconds(0.6f);
            if (!Ok()) yield break;
            if (!Core.Spot(t, lo, hi, 0, out var p, true) && !Core.Spot(t, lo, hi, 0, out p, false)) continue;
            if (Core.InWater(p)) continue;
            yield return Appear(p, Face(p, t.position), false);
            yield return Still(t, look);
            Hide();
            yield return new WaitForSeconds(gone);
            if (!Ok()) yield break;
        }
        // Behind, three metres: the sting tells you, a beat to turn, then the blow.
        var f = Core.Facing(t);
        if (!Core.Ground(t.position - f * 3f, out var b) || !Core.Clear(b, 0.3f) || Core.InWater(b)) { yield return Blink(t, id, true); yield break; }
        yield return Appear(b, Face(b, t.position), false);
        Net.Fx(Fx.Sting, id, 0);
        yield return new WaitForSeconds(Phase >= 2 ? 0.8f : 0.9f);
        if (Ok() && Vector3.Distance(S.Pos, t.position) < 4.5f * K) yield return Attack(t);
    }

    static readonly HashSet<ulong> _freed = new();
    public static void BreakFree(ulong player) => _freed.Add(player);

    // He is simply gone. Twenty seconds of nothing: no static, no drone, no music, only the forest.
    // Then a face fills every screen at once. Only one of them is really him, and he strikes.
    static IEnumerator Screamer()
    {
        var center = S.Pos;
        RedLoader.RLog.Msg("[Cryptids] screamer: silence");
        Hide();
        Net.Fx(Fx.Hush, 0, 20);
        var end = Time.time + 20;
        while (Time.time < end)
        {
            if (S == null || !S.Alive || D.Stage != Stage.Hunting) { Net.Fx(Fx.Hush, 0, 0); yield break; }
            yield return new WaitForSeconds(0.5f);
        }
        var near = Core.Players.Where(p => p.t && !IsDown(p) && !Core.InWater(p.t.position) && Vector3.Distance(p.t.position, center) < 80).ToList();
        if (near.Count == 0) { Net.Fx(Fx.Hush, 0, 0); yield break; }
        var real = near[Random.Range(0, near.Count)];
        foreach (var p in near) if (p.id != real.id) Net.Fx(Fx.Jump, p.id, 0);
        var f = Core.Facing(real.t);
        if (!Core.Ground(real.t.position + f * 1.3f, out var at) || !Core.Clear(at, 0.3f)) at = real.t.position - f * 1.3f;
        yield return Appear(at, Face(at, real.t.position), false);
        Net.Fx(Fx.Jump, real.id, 1);
        RedLoader.RLog.Msg($"[Cryptids] screamer: behind {real.id}");
        yield return new WaitForSeconds(0.45f);
        if (S != null && S.Alive && real.t) yield return Attack(real.t);
    }

    // He splits: a black orb hangs above where he stood and his copies walk at the players, one each
    // (alone: three on you). They never blink and die quickly; each is dragged up into the orb.
    // When the last one falls, the orb drops him back to the ground and the fight goes on.
    class Copy { public Slender S; public VailActor A; public int I; public (ulong id, Transform t) T; public float Hp = 90, NextAtk, Base; public bool Sent; }

    // A copy's looks go to the clients the moment its body is on the network.
    static void SendCopies(List<Copy> copies)
    {
        foreach (var c in copies)
            if (!c.Sent && c.A && Net.IdOf(c.A) != 0) { Net.Fx(Fx.Copy, Net.IdOf(c.A), c.I); c.Sent = true; }
    }

    static readonly List<Copy> _copies = new();

    public static bool IsCopy(VailActor a)
    {
        foreach (var c in _copies) if (c.A && c.A.Pointer == a.Pointer) return true;
        return false;
    }

    static IEnumerator Split()
    {
        var center = S.Pos;
        var orb = center + Vector3.up * 10;
        Hide();
        _invuln = true;
        Net.Fx(Fx.Split, 0, 0);
        Net.Fx(Fx.Roar, 0, 0);
        var near = Core.Players.Where(p => p.t && !IsDown(p) && !Core.InWater(p.t.position) && Vector3.Distance(p.t.position, center) < 80).ToList();
        if (near.Count == 0) { _invuln = false; Net.Fx(Fx.Merge, 0, 0); yield break; }
        var n = Mathf.Max(3, near.Count);
        var copies = _copies;
        foreach (var c in copies.ToArray()) KillCopy(c, copies);
        for (var i = 0; i < n; i++)
        {
            var tg = near[i % near.Count];
            if (!tg.t || !Core.Spot(tg.t, 9, 15, 0, out var p, false) || Core.InWater(p)) continue;
            var a = Spawn(p, Face(p, tg.t.position));
            if (!a) continue;
            Core.Freeze(a);
            Slender cs = null;
            try { cs = Slender.Copy(a); }
            catch (Exception e)
            {
                Core.Err(e);
                Core.Held.Remove(a.Pointer);
                VailActorManager.RemoveActor(a);
            }
            // The world needs a moment between spawns, failed or not.
            if (cs == null) { yield return new WaitForSeconds(0.2f); continue; }
            if (a.GetWorldSimActor() is { } wsa) D.CopyUids.Add(wsa.UniqueId);
            var c = new Copy { S = cs, A = a, I = i, T = tg, NextAtk = Time.time + 1.5f, Base = a.GetHealth() };
            Clones.Known[i] = c.S;
            copies.Add(c);
            // Not on the network yet: sent below the moment it is, so no client sees the plain cannibal.
            if (Net.IdOf(a) != 0) { Net.Fx(Fx.Copy, Net.IdOf(a), i); c.Sent = true; }
            for (var w = 0f; w < 0.2f; w += Time.deltaTime) { SendCopies(copies); yield return null; }
        }
        RLog.Msg($"[Cryptids] split into {copies.Count}");
        var end = Time.time + 75;
        var nextSync = Time.time + 3;
        while (copies.Count > 0 && Time.time < end && D.Stage == Stage.Hunting && S != null && S.Alive)
        {
            // Someone who joins mid-split still gets the orb and the copies' looks.
            if (Net.Online && Time.time >= nextSync)
            {
                nextSync = Time.time + 3;
                Net.Fx(Fx.SplitSync, 0, 0);
                foreach (var c in copies) if (c.A) Net.Fx(Fx.Copy, Net.IdOf(c.A), c.I);
            }
            SendCopies(copies);
            foreach (var c in copies.ToArray())
            {
                if (!c.A || c.A.IsDead() || c.Hp <= 0) { KillCopy(c, copies); continue; }
                var hp = c.A.GetHealth();
                if (hp < c.Base - 0.5f) { c.A.DamageActor(-(c.Base - hp), true); c.Hp -= c.Base - hp; Net.Fx(Fx.Hurt, 0, 0.1f); if (c.Hp <= 0) { KillCopy(c, copies); continue; } }
                if (!c.T.t || IsDown(c.T) || Core.InWater(c.T.t.position))
                {
                    var alt = Core.Players.Where(p => p.t && !IsDown(p) && !Core.InWater(p.t.position)).OrderBy(p => Vector3.Distance(p.t.position, c.A.transform.position)).FirstOrDefault();
                    if (!alt.t) { c.A.GetAnimator().SetFloat("Speed", 0); continue; }
                    c.T = alt;
                }
                var t = c.T.t;
                var pos = c.A.transform.position;
                var d = Vector3.Distance(pos, t.position);
                var an = c.A.GetAnimator();
                var pace = Step(c.A, t.position, d);
                if (d <= 2.9f * K && Time.time >= c.NextAtk)
                {
                    c.NextAtk = Time.time + 2.4f;
                    var cc = c;
                    Core.Coro(CopyAttack(cc), () => Core.InGame && cc.A && !cc.A.IsDead()).RunCoro();
                }
                else if (Time.time >= c.NextAtk - 1.4f) an.SetFloat("Speed", pace);
            }
            yield return null;
        }
        foreach (var c in copies.ToArray()) KillCopy(c, copies);
        yield return new WaitForSeconds(1.6f);
        // The orb cracks and he drops out of it. Falls never hurt him.
        if (S != null && S.A)
        {
            if (!Core.Ground(center, out var ground)) ground = center;
            S.Place(orb, S.A.transform.rotation);
            S.Show(true);
            Net.Fx(Fx.Merge, 0, 0);
            Net.SnapshotNow();
            for (var t = 0f; t < 1; t += Time.deltaTime / 0.7f)
            {
                if (S == null || !S.A) break;
                S.Place(Vector3.Lerp(orb, ground, t * t), S.A.transform.rotation);
                yield return null;
            }
            if (S != null && S.A) S.Place(ground, S.A.transform.rotation);
            Net.Fx(Fx.Thump, 0, 0);
            Net.Fx(Fx.Roar, 0, 0);
            yield return new WaitForSeconds(2.2f);
        }
        else Net.Fx(Fx.Merge, 0, 0);
        _invuln = false;
    }

    static IEnumerator CopyAttack(Copy c)
    {
        var an = c.A.GetAnimator();
        an.SetFloat("Speed", 0);
        if (c.T.t) c.A.SetPositionAndRotation(c.A.transform.position, Face(c.A.transform.position, c.T.t.position), true);
        an.SetInteger("AttackType", Random.value < 0.5f ? 2 : 3);
        Anim.Set(an, "Attack", true);
        yield return new WaitForSeconds(0.55f);
        if (!c.A || c.A.IsDead()) yield break;
        foreach (var p in Core.Players)
        {
            if (!p.t || IsDown(p) || Core.InWater(p.t.position)) continue;
            var to = p.t.position - c.A.transform.position;
            if (Core.Flat(to).magnitude > 3.1f * K || Vector3.Angle(Core.Flat(c.A.transform.forward), Core.Flat(to)) > 70) continue;
            Net.Fx(Fx.Strike, p.id, 8);
        }
        yield return new WaitForSeconds(0.45f);
        if (c.A) Anim.Set(an, "Attack", false);
    }

    static void KillCopy(Copy c, List<Copy> copies)
    {
        copies.Remove(c);
        if (c.A && c.A.GetWorldSimActor() is { } w) D.CopyUids.Remove(w.UniqueId);
        Net.Fx(Fx.CopyDie, 0, c.I);
        if (c.A) Core.Held.Remove(c.A.Pointer);
        if (c.A) VailActorManager.RemoveActor(c.A);
    }

    static bool Solo => Core.Players.Count(p => p.t) <= 1;

    static IEnumerator Blink(Transform t, ulong id, bool strike)
    {
        Hide();
        Net.Fx(Fx.Thump, 0, 0);
        yield return new WaitForSeconds(Phase >= 2 ? Random.Range(0.25f, 0.5f) : Random.Range(0.5f, 0.9f));
        if (S == null || !S.Alive || !t) yield break;
        var f = Core.Facing(t);
        var near = (Phase >= 2 ? 2.0f : 2.6f) * K;
        var first = Random.value < 0.7f ? -f : f;
        Vector3 p = default;
        var ok = false;
        foreach (var dir in new[] { first, -first, Quaternion.Euler(0, 90, 0) * f, Quaternion.Euler(0, -90, 0) * f })
            if (Core.Ground(t.position + dir * near, out p) && Core.Clear(p, 0.3f) && !Core.InWater(p)) { ok = true; break; }
        if (!ok && (!Core.Spot(t, 4, 9, 0, out p, false) || Core.InWater(p))) p = S.Pos;
        yield return Appear(p, Face(p, t.position), false);
        if (Vector3.Distance(p, t.position) < 5) Net.Fx(Fx.Sting, id, 0);
        // A beat to react, then he strikes.
        yield return new WaitForSeconds(Solo ? (Phase >= 2 ? 0.8f : 1.0f) : Phase >= 2 ? 0.65f : 0.8f);
        if ((strike || Phase >= 2) && S != null && S.Alive && t && Vector3.Distance(S.Pos, t.position) < 4 * K) yield return Attack(t);
    }

    static void Later(IEnumerator r)
    {
        var g = _gen;
        Core.Coro(r, () => g == _gen && Core.InGame).RunCoro();
    }

    // Phase 2 begins: he goes down, lies there convulsing while the blood takes him over and he swells,
    // then gets up taller than before and roars. Blows draw blood but take nothing while it plays.
    static IEnumerator Downfall()
    {
        _immortal = true;
        ResetPose();
        var (_, t) = Core.Nearest(S.Pos, out _);
        S.Show(true);
        if (t) S.Place(S.Pos, Face(S.Pos, t.position), true);
        S.An.SetFloat("Speed", 0);
        Net.SnapshotNow();
        Net.Fx(Fx.Rage, 0, 0);
        Net.Fx(Fx.Downfall, 0, 1);
        Anim.Pulse(S.An, "HitKnockdown", 0.4f);
        yield return new WaitForSeconds(1.1f);
        if (S == null || !S.Alive) { _immortal = false; yield break; }
        Net.Fx(Fx.Thump, 0, 0);
        Net.Fx(Fx.Downfall, 0, 2);
        for (var i = 0; i < 6; i++)
        {
            yield return new WaitForSeconds(0.65f);
            if (S == null || !S.Alive) { _immortal = false; yield break; }
            Net.Fx(Fx.Hurt, 0, 0.5f);
            if (i == 3) Net.Fx(Fx.Rage, 0, 0);
        }
        // He gets up, and keeps growing as he does.
        S.Frenzy = true;
        Net.Fx(Fx.Downfall, 0, 0);
        Net.SnapshotNow();
        if ((S.Wounds & 1) != 0) Wound(2);
        yield return new WaitForSeconds(1.8f);
        if (S == null || !S.Alive) { _immortal = false; yield break; }
        (_, t) = Core.Nearest(S.Pos, out _);
        if (t) S.Place(S.Pos, Face(S.Pos, t.position), true);
        Anim.Set(S.An, "TauntFullbody", true);
        Net.Fx(Fx.Roar, 0, 0);
        yield return new WaitForSeconds(2.4f);
        if (S != null && S.A) Anim.Set(S.An, "TauntFullbody", false);
        _immortal = false;
    }

    // Below the last third he tries to vanish and cannot: he flickers, the static tears through him, he stays.
    // From then on he is a beast.
    static IEnumerator BeastUp()
    {
        _immortal = true;
        ResetPose();
        S.Show(true);
        S.An.SetFloat("Speed", 0);
        var (_, t) = Core.Nearest(S.Pos, out _);
        if (t) S.Place(S.Pos, Face(S.Pos, t.position), true);
        Net.SnapshotNow();
        yield return new WaitForSeconds(0.3f);
        for (var i = 0; i < 4; i++)
        {
            if (S == null || !S.Alive) { _immortal = false; yield break; }
            Net.Fx(Fx.Thump, 0, 0);
            Net.Fx(Fx.Vanish, 0, 0);
            S.Show(false);
            Net.SnapshotNow();
            yield return new WaitForSeconds(0.1f + i * 0.04f);
            if (S == null || !S.Alive) { _immortal = false; yield break; }
            S.Show(true);
            Net.SnapshotNow();
            yield return new WaitForSeconds(0.35f);
        }
        Anim.Set(S.An, "Electrocuted", true);
        Net.Fx(Fx.Rage, 0, 0);
        yield return new WaitForSeconds(1.8f);
        if (S == null || !S.Alive) { _immortal = false; yield break; }
        Anim.Set(S.An, "Electrocuted", false);
        S.Beast = true;
        Net.SnapshotNow();
        Net.Fx(Fx.Roar, 0, 0);
        yield return new WaitForSeconds(0.6f);
        _immortal = false;
        RLog.Msg("[Cryptids] beast");
    }

    // Gone for twenty seconds, and the forest comes down on them: tree after tree cut through, falling their way.
    static IEnumerator Timber()
    {
        var center = S.Pos;
        Hide();
        RLog.Msg("[Cryptids] timber");
        var end = Time.time + 20;
        var used = new HashSet<IntPtr>();
        yield return new WaitForSeconds(1.5f);
        while (Time.time < end)
        {
            if (S == null || !S.Alive || D.Stage != Stage.Hunting) yield break;
            var near = Core.Players.Where(p => p.t && !IsDown(p) && !Core.InWater(p.t.position) && Vector3.Distance(p.t.position, center) < 90).ToList();
            if (near.Count == 0) yield break;
            var pl = near[Random.Range(0, near.Count)];
            var pos = pl.t.position;
            // One that can reach them: the trunk comes down across where they stand.
            var tree = Trees.Around(pos, 16).Where(x => !used.Contains(x.Pointer))
                .Select(x => (x, d: Core.Flat(pos - x.position).magnitude, h: Trees.Height(x)))
                .Where(x => x.d > 3.5f && x.d < x.h - 2).OrderBy(_ => Random.value).FirstOrDefault();
            if (tree.x)
            {
                used.Add(tree.x.Pointer);
                var dir = Quaternion.Euler(0, Random.Range(-8f, 8f), 0) * Core.Flat(pos - tree.x.position).normalized;
                Fell(tree.x.position, dir, tree.h, true, 0);
            }
            yield return new WaitForSeconds(Solo ? Random.Range(3f, 4.5f) : Random.Range(2f, 3f));
        }
    }

    static void Fell(Vector3 at, Vector3 dir, float h, bool chops, ulong spare)
    {
        Net.Fx(Fx.Fell, Trees.Pack(at), Yaw(dir));
        Later(Crush(at, dir, h, Trees.FallSecs(chops) - 0.25f, spare));
    }

    // Whoever is still under the trunk when it lands is knocked flat and shoved out from under it.
    static IEnumerator Crush(Vector3 at, Vector3 dir, float h, float delay, ulong spare)
    {
        yield return new WaitForSeconds(delay);
        foreach (var p in Core.Players)
        {
            if (!p.t || p.id == spare || IsDown(p) || Knocked(p.id)) continue;
            var rel = Core.Flat(p.t.position - at);
            var along = Vector3.Dot(rel, dir);
            if (along < 0.8f || along > h) continue;
            var side = rel - dir * along;
            if (side.magnitude > 1.7f) continue;
            KnockDown(p.id, side.sqrMagnitude > 0.01f ? side.normalized : Vector3.Cross(Vector3.up, dir), 30);
        }
    }

    // Thirty metres off he lowers his head and runs at one of them, faster than anyone can run.
    // Trees in his way snap and go down.
    static float _lastCharge = -99;

    // Never more than one charge every 10 seconds, whatever asks for it.
    static IEnumerator Charge(Transform t)
    {
        if (Time.time - _lastCharge < 10) yield break;
        _lastCharge = Time.time;
        Hide();
        Net.Fx(Fx.Thump, 0, 0);
        yield return new WaitForSeconds(0.5f);
        if (S == null || !S.Alive || !t) yield break;
        if (!Core.Spot(t, 24, 32, 0, out var p, true) && !Core.Spot(t, 24, 32, 0, out p, false)) yield break;
        if (Core.InWater(p)) yield break;
        RLog.Msg("[Cryptids] charge");
        yield return Appear(p, Face(p, t.position), false);
        if (S == null || !S.Alive) yield break;
        Net.Fx(Fx.Roar, 0, 0);
        Anim.Set(S.An, "ChargeAttack", true);
        S.An.SetFloat("Speed", 1);
        yield return new WaitForSeconds(0.9f);
        if (S == null || !S.Alive || !t) yield break;
        var dir = Core.Flat(t.position - S.Pos).normalized;
        var hit = new HashSet<ulong>();
        var run = 0f;
        var pastAt = -1f;
        var turned = 0f;
        var start = Time.time;
        while (S != null && S.Alive && run < 48 && Time.time - start < 4 && (pastAt < 0 || run - pastAt < 5))
        {
            // A bull, not a missile: he only corrects a little while they are still ahead of him and far.
            // Once they slip out of his line he runs straight on past them, never circling back.
            if (t && pastAt < 0)
            {
                var to = Core.Flat(t.position - S.Pos);
                var off = Vector3.Angle(dir, to);
                if (to.magnitude < 1.5f || off > 50) pastAt = run;
                else if (to.magnitude > 7 && off < 30 && turned < 25)
                {
                    var nd = Vector3.RotateTowards(dir, to.normalized, 0.5f * Time.deltaTime, 0);
                    turned += Vector3.Angle(dir, nd);
                    dir = nd;
                }
            }
            var step = 15f * Time.deltaTime;
            if (Physics.Raycast(S.Pos + Vector3.up * 1.2f, dir, out var wall, step + 0.9f, ~0, QueryTriggerInteraction.Ignore)
                && !Core.IsPlayer(wall.transform) && !wall.transform.IsChildOf(S.A.transform))
            {
                if (Trees.TreeOf(wall.collider) is { } tree) { Fell(tree.position, dir, Trees.Height(tree), false, 0); Net.Fx(Fx.Thump, 0, 0); }
                else break;
            }
            var next = S.Pos + dir * step;
            if (!Core.GroundNear(next + Vector3.up * 0.5f, out var g) || Core.InWater(g)) break;
            S.Place(g, Quaternion.LookRotation(dir), true);
            run += step;
            foreach (var pl in Core.Players)
            {
                if (!pl.t || hit.Contains(pl.id) || IsDown(pl)) continue;
                if (Core.Flat(pl.t.position - S.Pos).magnitude > 1.9f * K) continue;
                hit.Add(pl.id);
                KnockDown(pl.id, dir, 25);
            }
            yield return null;
        }
        if (S == null || !S.A) yield break;
        Anim.Set(S.An, "ChargeAttack", false);
        S.An.SetFloat("Speed", 0);
        yield return new WaitForSeconds(0.8f);
    }

    // Hurt too much too fast, he plants himself and trees burst up around him. Twenty seconds later
    // they are cut all at once and fall outward on everyone close, and he is gone.
    static IEnumerator Shield()
    {
        ResetPose();
        S.An.SetFloat("Speed", 0);
        var (_, t) = Core.Nearest(S.Pos, out _);
        if (t) S.Place(S.Pos, Face(S.Pos, t.position), true);
        var center = S.Pos;
        var r = 1.5f * K;
        var src = Trees.Find(center, 40);
        var h = src ? Trees.Height(src) * 0.8f : 12;
        RLog.Msg("[Cryptids] shield");
        Net.Fx(Fx.Ring, Trees.Pack(center), r);
        Net.Fx(Fx.Roar, 0, 0);
        Anim.Pulse(S.An, "TauntFullbody", 1.5f);
        var end = Time.time + 20;
        while (Time.time < end && !_beastUp)
        {
            if (S == null || !S.Alive || D.Stage != Stage.Hunting) break;
            (_, t) = Core.Nearest(S.Pos, out _);
            if (t && S.Visible)
            {
                var want = Face(S.Pos, t.position);
                if (Quaternion.Angle(S.A.transform.rotation, want) > 10) S.Place(S.Pos, Quaternion.RotateTowards(S.A.transform.rotation, want, 15), true);
            }
            yield return new WaitForSeconds(0.25f);
        }
        Net.Fx(Fx.RingFall, Trees.Pack(center), 0);
        for (var i = 0; i < 10; i++)
        {
            var dir = Quaternion.Euler(0, i * 36f, 0) * Vector3.forward;
            Later(Crush(center + dir * r, dir, h, Trees.FallSecs(false) + i * 0.08f - 0.2f, 0));
        }
        if (S == null || !S.Alive || _beastUp) yield break;
        yield return new WaitForSeconds(0.5f);
        Hide();
        yield return new WaitForSeconds(3.5f);
    }

    // He grabs one of them and throws them into a tree. The trunk breaks where they hit and comes down.
    static IEnumerator Hurl(Transform t, ulong id, bool forced, Action found = null)
    {
        if (!t) yield break;
        var tree = HurlTree(t.position);
        if (!tree) { if (forced) RLog.Msg("[Cryptids] hurl: no tree in reach"); yield break; }
        found?.Invoke();
        RLog.Msg("[Cryptids] hurl");
        if (!S.Visible || Vector3.Distance(S.Pos, t.position) > 3.5f * K)
        {
            Hide();
            yield return new WaitForSeconds(0.4f);
            if (S == null || !S.Alive || !t) yield break;
            var fr = Core.Facing(t);
            if (!Core.Ground(t.position + fr * 1.6f, out var gp)) gp = t.position + fr * 1.6f;
            yield return Appear(gp, Face(gp, t.position), false);
        }
        if (S == null || !S.Alive || !t) yield break;
        S.An.SetFloat("Speed", 0);
        S.Place(S.Pos, Face(S.Pos, t.position), true);
        S.Lift = true;
        Net.SnapshotNow();
        yield return new WaitForSeconds(0.35f);
        _freed.Clear();
        Net.Fx(Fx.Grab, id, 3);
        _holding.Add(id);
        // He turns with them held up, toward the tree.
        var until = Time.time + 1.4f;
        while (Time.time < until && !_freed.Contains(id) && S != null && S.Alive && tree)
        {
            S.Place(S.Pos, Quaternion.RotateTowards(S.A.transform.rotation, Face(S.Pos, tree.position), 150 * Time.deltaTime), true);
            yield return null;
        }
        var freed = _freed.Contains(id);
        LetGo();
        if (S == null || !S.A) yield break;
        S.Lift = false;
        Net.SnapshotNow();
        if (freed) { Anim.Pulse(S.An, "HitBody", 0.3f); yield break; }
        if (!S.Alive || !t) yield break;
        // Held up and swung around, they may have ended right beside it: a throw needs room to fly.
        if (!tree || Core.Flat(tree.position - t.position).magnitude < 4) tree = HurlTree(t.position);
        if (!tree) { KnockDown(id, Core.Flat(t.position - S.Pos).normalized, 20); yield break; }
        var rel = Core.Flat(tree.position - t.position);
        if (rel.magnitude > 24) yield break;
        var ix = Mathf.Clamp(Mathf.RoundToInt(rel.x * 10) + 250, 0, 500);
        var iz = Mathf.Clamp(Mathf.RoundToInt(rel.z * 10) + 250, 0, 500);
        Net.Fx(Fx.Throw, id, ix * 1000 + iz);
        Net.Fx(Fx.Roar, 0, 0);
        yield return new WaitForSeconds(Mathf.Clamp((rel.magnitude - 0.7f) / 17f, 0.3f, 1.1f));
        if (tree) Fell(tree.position, rel.normalized, Trees.Height(tree), false, id);
        yield return new WaitForSeconds(0.8f);
    }

    // The nearest tree 4 to 16 m away with a clear line to it.
    static Transform HurlTree(Vector3 at)
    {
        foreach (var x in Trees.Around(at, 16))
        {
            var to = Core.Flat(x.position - at);
            if (to.magnitude < 4) continue;
            var from = at + Vector3.up * 1.2f + to.normalized * 0.6f;
            var aim = x.position + Vector3.up * 1.2f - from;
            if (Physics.Raycast(from, aim, out var hh, aim.magnitude + 1, ~0, QueryTriggerInteraction.Ignore) && Trees.TreeOf(hh.collider) == x) return x;
        }
        return null;
    }

    static void Leash()
    {
        D.Stage = Stage.Stalking;
        BossHp = Mathf.Min(BossMax, BossHp + BossMax * 0.1f);
        ResetPose();
        Hide();
        if (S != null) S.SetTree(false);
        _nextManifest = Time.time + 40;
        _nextKidnap = Time.time + Random.Range(150f, 260f);
    }

    static void Die()
    {
        _gen++;
        _invuln = false;
        ResetPose();
        D.Stage = Stage.Defeated;
        D.Defeats++;
        D.ReturnHour = Core.Hour + 24;
        D.Dread = 0;
        BossMax = 0;
        Phase = 0;
        D.Wounds = 0;
        S.Beast = false;
        _legRegrow = -1;
        Looted.Clear();
        S.Show(true);
        Anim.Set(S.An, "Limping", false);
        // The bolt leaves a husk that keels over and crumbles (every machine, Slender.Crumble). The body itself never
        // dies by the game's hand, so there is no ragdoll: it stays held and hidden until it is taken away below.
        Net.Fx(Fx.Death, 0, 0);
        S.Show(false);
        Net.SnapshotNow();
        // Everyone who fought him gets the spoils.
        // (Not tied to the fight's generation: the body must always be taken away.)
        Core.Coro(Burn(), () => Core.InGame).RunCoro();
    }

    static IEnumerator Burn()
    {
        var at = S != null && S.A ? S.Pos : Vector3.zero;
        yield return new WaitForSeconds(1.2f);
        if (S != null && S.A)
        {
            Net.Fx(Fx.Trophy, 0, 0);
            Net.SnapshotNow();
        }
        foreach (var p in Core.Players) if (p.t && Vector3.Distance(p.t.position, at) < 150) Loot(p.id);
        yield return new WaitForSeconds(3f);
        if (S != null && S.A)
        {
            Core.Held.Remove(S.Ptr);
            if (!S.A.IsDead()) VailActorManager.RemoveActor(S.A);
        }
        Slender.Drop();
        Net.SnapshotNow();
    }

    public static readonly (int id, int count)[] Reward =
    {
        (ItemTools.Identifiers.GoldenArmour, 4),
        (ItemTools.Identifiers.RifleAmmo, 12),
        (ItemTools.Identifiers.SlugAmmo, 8),
        (ItemTools.Identifiers.Flare, 3),
    };

    public static void Loot(ulong player)
    {
        if (D.Stage != Stage.Defeated || !Looted.Add(player)) { RedLoader.RLog.Msg($"[Cryptids] loot refused stage={D.Stage}"); return; }
        RedLoader.RLog.Msg($"[Cryptids] loot given to {player}");
        foreach (var (id, count) in Reward) Net.GiveTo(player, id, count);
    }

    public static readonly HashSet<ulong> ClientDown = new();
    public static void SetDown(ulong player, bool on)
    {
        if (on ? ClientDown.Add(player) : ClientDown.Remove(player)) RedLoader.RLog.Msg($"[Cryptids] player {player} down={on}");
    }
    static bool IsDown((ulong id, Transform t) p) => p.id == Net.Me ? Dread.Down : ClientDown.Contains(p.id);

    public static void SetSeeing(ulong player, bool on)
    {
        if (on) ClientSeeing.Add(player);
        else ClientSeeing.Remove(player);
    }

    public static string Status() => $"stage={D.Stage} night={Core.Night} hour={Core.Hour % 24:0.0} dread={D.Dread:0.00} defeats={D.Defeats} boss={Mathf.Max(0, BossHp):0}/{BossMax:0} phase={Phase} standoff={_standoff} invuln={_invuln} watching={_watching} | {S?.Describe() ?? "no slender"}";

    public static void Debug(string what)
    {
        switch (what)
        {
            case "wake": Wake(Net.Me); break;
            case "manifest": _nextManifest = 0; break;
            case "kidnap": _nextKidnap = 0; break;
            case "stalk": if (D.Stage == Stage.Hunting && S != null && S.Alive) { Leash(); Run(false); _nextManifest = Time.time + 2; } break;
            case "hunt":
                Core.Coro(HuntNow(), () => Core.InGame).RunCoro();
                break;
            case "phase": if (D.Stage == Stage.Hunting) { BossHp = Mathf.Min(BossHp, BossMax * P2 - 1); Hit(0); } break;
            case "wound": if (D.Stage == Stage.Hunting) { BossHp = Mathf.Min(BossHp, BossMax * 0.8f); Hit(0); } break;
            case "low": if (D.Stage == Stage.Hunting) { BossHp = Mathf.Min(BossHp, BossMax * 0.45f); Hit(0); } break;
            case "beast":
                if (D.Stage != Stage.Hunting) break;
                if (Phase < 2) { Phase = 2; if (S != null && !S.Frenzy) { S.Frenzy = true; S.Tint(); } }
                BossHp = BossMax * P3;
                if (Phase == 2) { Phase = 3; _phaseUp = false; _beastUp = true; }
                break;
            case "fell": _force = 5; break;
            case "charge": _force = 6; break;
            case "shield": _shieldUp = true; break;
            case "throw": _force = 7; break;
            case "kill":
                if (D.Stage != Stage.Hunting) break;
                if (_copies.Count > 0) { foreach (var c in _copies.ToArray()) KillCopy(c, _copies); Net.Fx(Fx.Merge, 0, 0); Clones.EndOrb(); }
                _invuln = _standoff = _immortal = _phaseUp = _beastUp = _shieldUp = false;
                Phase = 3;
                if (S != null && !S.Visible) S.Show(true);
                BossHp = 0;
                Hit(1);
                break;
            case "spawn":
                Core.Coro(SpawnNow(), () => Core.InGame).RunCoro();
                break;
            case "reset": Reset(); break;
            case "split": _force = 1; break;
            case "screamer": _force = 2; break;
            case "pattern": _force = 3; break;
            case "grab": _force = 4; break;
        }
    }

    // Stands him a few metres in front of the player who asked, and the fight is on.
    static IEnumerator SpawnNow()
    {
        if (D.Stage == Stage.Dormant) D.Stage = Stage.Stalking;
        var (_, t) = Core.Nearest(LocalPlayer.Transform.position, out _);
        yield return Ensure(t);
        if (S == null || !S.Alive) yield break;
        var f = Core.Flat(LocalPlayer.MainCamTr ? LocalPlayer.MainCamTr.forward : t.forward).normalized;
        if (!Core.Ground(t.position + f * 8f, out var p)) p = t.position + f * 8f;
        _gen++;
        S.SetTree(false);
        S.Place(p, Face(p, t.position), true);
        S.Show(true);
        StartHunt();
    }

    static IEnumerator HuntNow()
    {
        if (D.Stage == Stage.Dormant) D.Stage = Stage.Stalking;
        var (_, t) = Core.Nearest(LocalPlayer.Transform.position, out _);
        yield return Ensure(t);
        if (S == null || !S.Alive) yield break;
        if (Core.Spot(t, 10, 16, 0, out var p)) S.Place(p, Face(p, t.position), true);
        S.Show(true);
        StartHunt();
    }
}

public enum Fx : byte { Vanish, Sting, Roar, GazeStart, GazeHit, Grab, Death, Thump, Release, Flash, HeadPop, Hurt, Rage, Morph, Strike, Trophy, Hush, Jump, Split, Copy, CopyDie, Merge, Shrug, SplitSync, Downfall, Knock, Throw, Fell, Ring, RingFall }

public static class Anim
{
    static readonly Dictionary<(IntPtr, string), AnimatorControllerParameterType> Types = new();

    static AnimatorControllerParameterType? Type(Animator an, string name)
    {
        var key = (an.Pointer, name);
        if (Types.TryGetValue(key, out var t)) return t;
        foreach (var p in an.parameters)
            if (p.name == name) return Types[key] = p.type;
        return null;
    }

    public static void Set(Animator an, string name, bool on)
    {
        if (!an) return;
        switch (Type(an, name))
        {
            case AnimatorControllerParameterType.Bool: an.SetBool(name, on); break;
            case AnimatorControllerParameterType.Int: an.SetInteger(name, on ? 1 : 0); break;
            case AnimatorControllerParameterType.Trigger: if (on) an.SetTrigger(name); else an.ResetTrigger(name); break;
        }
    }

    public static void Pulse(Animator an, string name, float secs)
    {
        Set(an, name, true);
        Core.Coro(Off(an, name, secs), () => Core.InGame).RunCoro();
    }

    static IEnumerator Off(Animator an, string name, float secs)
    {
        yield return new WaitForSeconds(secs);
        Set(an, name, false);
    }
}
