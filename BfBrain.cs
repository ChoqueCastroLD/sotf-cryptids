using System.Collections;
using RedLoader;
using Sons.Ai.Vail;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Cryptids;

// Host only: what the Bigfoot does.
// Twelve blows on his lair tree bring it down, and he comes out of the forest 30 m away, circling in.
// Then rounds, one after another, until he falls or they run:
//   stalk   - he melts into the trees, waits for someone to look away, and tears into them;
//   barrage - he circles them at a run, hurling rocks, earth, logs and whole trees;
//   leap    - huge jumps from one player to the next, each landing a small earthquake;
//   brute   - charges, slams, heavy swipes, a grab and a throw into a tree;
//   shield  - he lifts someone (a player, or Kelvin/Virginia alone) and fights with them in his fist.
public static class BfBrain
{
    static Bigfoot B => Bigfoot.Local;
    static Data D => Core.D;

    public const int ChopsToFell = 12;
    static int _chops;
    static float _lastChop;
    static int _gen;
    static float _hp, _max, _baseHp;
    static bool _dying, _spawning;
    // Bodies he has left behind (a body that died under him): never picked up and thrown as a cannibal.
    public static readonly HashSet<IntPtr> Retired = new();
    static float _lastRebody = -10;
    static float _nextStagger, _awaySince = -1;
    static readonly HashSet<ulong> _freed = new();
    // Whoever hangs from his fist (offline the local player's id is 0, so a flag says whether anyone does).
    static bool _holdsPlayer;
    static ulong _heldId;

    static void HoldPlayer(ulong id)
    {
        _holdsPlayer = true;
        _heldId = id;
        B.HeldPlayer = id;
    }

    static void DropPlayer()
    {
        _holdsPlayer = false;
        if (B != null) B.HeldPlayer = 0;
    }
    static int _force = -1;

    public static float Hp => _hp;
    public static float Max => _max;
    static bool Fighting => D.BfStage == BfStage.Fight && B != null && B.Alive && !_dying;

    // ---------------------------------------------------------------- lair

    // A blow on the lair tree (from any machine, counted here).
    public static void Chop(ulong player)
    {
        if (D.BfStage != BfStage.Dormant || _spawning) return;
        if (Time.time - _lastChop > 120) _chops = 0;
        _lastChop = Time.time;
        _chops++;
        BfNet.Fx(BfFx.Chop, 0, _chops);
        if (_chops >= ChopsToFell) Wake(player);
    }

    // The tree goes over and he comes for them.
    static void Wake(ulong by)
    {
        _chops = 0;
        _spawning = true;
        D.BfStage = BfStage.Fight;
        var p = Core.PlayerById(by) ?? (Core.Ds ? Core.Nearest(BfLair.Pos, out _).t : LocalPlayer.Transform);
        var away = p ? Core.Flat(BfLair.Pos - p.position) : Vector3.zero;
        BfNet.Fx(BfFx.LairFell, 0, away.sqrMagnitude > 0.01f ? Yaw(away) : Random.Range(0, 360f));
        BfNet.SnapshotNow();
        var g = ++_gen;
        Core.Coro(Arrive(g), () => g == _gen && Core.InGame, () => { _spawning = false; }).RunCoro();
    }

    static IEnumerator Arrive(int g)
    {
        yield return new WaitForSeconds(3.5f);
        var center = Center();
        var at = Vector3.zero;
        var found = false;
        for (var i = 0; i < 24 && !found; i++)
        {
            var dir = Quaternion.Euler(0, Random.Range(0, 360f), 0) * Vector3.forward;
            var q = center + dir * 30;
            q.y = Core.TerrainY(q);
            if (!Core.InWater(q)) { at = q; found = true; }
        }
        if (!found) { at = center + Vector3.forward * 30; at.y = Core.TerrainY(at); }
        if (!_cleaned) { _nextTry = 0; RemoveOld(); }
        var a = Spawn(at, Face(at, center));
        _spawning = false;
        if (!a) { Core.Log("bigfoot: spawn failed"); D.BfStage = BfStage.Dormant; yield break; }
        Core.Freeze(a);
        Bigfoot.Take(a);
        D.BfUid = a.GetWorldSimActor()?.UniqueId ?? 0;
        _cleaned = true;
        _baseHp = a.GetHealth();
        var n = Mathf.Max(1, Core.Players.Count(x => x.t));
        _max = _hp = 300f * (1 + 0.6f * (n - 1)) * (1 + 0.25f * D.BfDefeats);
        _hurt = 0;
        _dying = false;
        _awaySince = -1;
        BfNet.Fx(BfFx.Wound, 0, 0);
        BfNet.SnapshotNow();
        Core.Log($"bigfoot out at {at} hp={_max:0}");
        Run(g, false);
    }

    // A body from an earlier session (a save made mid-fight) was kept by the world as a plain cannibal: taken out.
    // (Looked for a few times after loading, in case the world is still bringing its actors in.)
    static bool _cleaned;
    static int _tries;
    static float _nextTry;
    static void RemoveOld()
    {
        if (Time.time < _nextTry) return;
        _nextTry = Time.time + 5;
        var uid = D.BfUid;
        if (uid == 0 || ++_tries > 6) { _cleaned = true; return; }
        try
        {
            foreach (var a in VailActorManager.GetActiveActors().ToArray())
                if (a && !Core.Held.Contains(a.Pointer) && a.GetWorldSimActor() is { } ws && ws.UniqueId == uid) { VailActorManager.RemoveActor(a); Done("bigfoot: old body taken out"); return; }
            var sim = VailWorldSimulation.Instance();
            foreach (var ws in sim._actors.ToArray())
                if (ws != null && ws.UniqueId == uid) { sim.RemoveActor(ws); Done("bigfoot: old body taken out of the world"); return; }
        }
        catch (Exception e) { Core.Err(e); _cleaned = true; }

        static void Done(string what)
        {
            Core.Log(what);
            D.BfUid = 0;
            _cleaned = true;
        }
    }

    static VailActor Spawn(Vector3 p, Quaternion rot)
    {
        var before = VailActorManager.GetActiveActors().ToArray().Where(x => x).Select(x => x.Pointer).ToHashSet();
        VailWorldSimulation.InstantSpawnActor(VailActorTypeId.HeavyMale, p, rot, State.Default, Sons.Areas.AreaMask.None, 0);
        return VailActorManager.GetActiveActors().ToArray().Where(x => x && !before.Contains(x.Pointer)).OrderBy(x => Vector3.Distance(x.transform.position, p)).FirstOrDefault();
    }

    // A round broke on an error: drop whoever he holds and carry on with the next one.
    static void Recover()
    {
        LetGo(false);
        if (!Fighting) return;
        Run(_gen, true);
    }

    // The fight on the host. Every frame it runs counts as a heartbeat for the watchdog in Tick.
    static float _beat;

    static void Run(int g, bool resumed)
    {
        _air = false;
        _beat = Time.time;
        Core.Coro(Fight(g, resumed), () =>
        {
            var ok = g == _gen && Core.InGame && Fighting;
            if (ok) _beat = Time.time;
            return ok;
        }, Recover).RunCoro();
    }

    // The hidden body died behind his back (a fall, fire, a blow the absorb missed): he is not dead, so a fresh
    // body takes its place right where he stands and the fight goes on. Clients follow the new id in the snapshot.
    static void Rebody()
    {
        var old = B.A;
        LetGo(false);
        var pos = old.transform.position;
        // Whatever killed it may still be there (fallen under the ground, a fire): the new body stands on the ground,
        // and a body that keeps dying sends him back to the forest instead of piling up corpses.
        var ty = Core.TerrainY(pos);
        if (pos.y < ty - 1 || pos.y > ty + 30) pos.y = ty;
        if (Time.time - _lastRebody < 5) { Core.Log("bigfoot: bodies keep dying, back to the forest"); End(); return; }
        _lastRebody = Time.time;
        Retired.Add(old.Pointer);
        var rot = Quaternion.Euler(0, old.transform.eulerAngles.y, 0);
        Core.Held.Remove(old.Pointer);
        var a = Spawn(pos, rot);
        if (!a) { Core.Log("bigfoot: body lost and no new one, back to the forest"); End(); return; }
        Core.Freeze(a);
        Bigfoot.Take(a);
        D.BfUid = a.GetWorldSimActor()?.UniqueId ?? 0;
        _baseHp = a.GetHealth();
        Core.Log($"bigfoot: body died (hp {_hp:0}/{_max:0} left), new body at {pos}");
        BfNet.SnapshotNow();
        Run(++_gen, true);
    }

    // ---------------------------------------------------------------- host tick

    public static void Tick()
    {
        if (!_cleaned && B == null && !_spawning) RemoveOld();
        if (D.BfStage == BfStage.Defeated && Core.Hour >= D.BfReturnHour) D.BfStage = BfStage.Dormant;
        // A reload in the middle of the fight: he is back in his tree.
        if (D.BfStage == BfStage.Fight && !_spawning && (B == null || !B.A)) { Core.Log("bigfoot: body gone, back to the forest"); End(); return; }
        var b = B;
        if (b == null || !b.A || _dying) return;
        if (D.BfStage == BfStage.Fight && !_spawning)
        {
            if (b.A.IsDead()) { Rebody(); return; }
            // The fight never just stops: nothing has driven him for a while (the longest wait is a roar), so the next round starts.
            if (Time.time - _beat > 10 && !_paused) { Core.Log($"bigfoot: fight stalled, next round | {b.Describe()}"); LetGo(false); Run(++_gen, true); }
        }
        if (!Core.Held.Contains(b.Ptr)) Core.Freeze(b.A);
        // The hidden body never really gets hurt: what it loses comes off his own health.
        var hp = b.A.GetHealth();
        var full = _baseHp > 1 ? _baseHp : 100;
        if (hp < full - 0.5f)
        {
            b.A.DamageActor(-(full - hp), true);
            Hit(full - hp);
        }
        // Everyone gone (fled, dead, left): he goes back into the forest.
        // Plain loop: this runs every frame of the fight.
        var near = false;
        var players = Core.Players;
        for (var i = 0; i < players.Count; i++)
            if (players[i].t && Vector3.Distance(players[i].t.position, b.Pos) < 250) { near = true; break; }
        if (near) _awaySince = -1;
        else if (_awaySince < 0) _awaySince = Time.time;
        else if (Time.time - _awaySince > 10) { Core.Log("bigfoot: nobody left, back to the forest"); End(); }
    }

    // Every blow on the hidden body comes straight off his own health: the body itself never loses any, so it can't die.
    public static bool Absorb(VailActor a, float dmg)
    {
        if (B == null || !B.A || B.Ptr != a.Pointer) return false;
        if (dmg > 0 && D.BfStage == BfStage.Fight && !_dying)
        {
            // Everyone sees him jolt: the part and the side of the blow if it was struck on this machine, else the chest
            // toward the nearest player.
            var recent = Time.time - BfHitbox.LastAt < 0.3f;
            var part = recent ? BfHitbox.LastPart : -1;
            var near = Target().t;
            var dir = recent ? BfHitbox.LastDir : near ? Core.Flat(B.Pos - near.position).normalized : -Core.Flat(B.A.transform.forward).normalized;
            var heavy = recent && BfHitbox.LastHeavy || dmg >= 30;
            var yaw = Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, 360));
            BfNet.Fx(BfFx.Flinch, (ulong)(part + 1), (heavy ? 1000000 : 0) + Mathf.Min(999, Mathf.RoundToInt(dmg)) * 1000 + yaw % 360);
            if (!recent) B.Kick(part, dir, dmg, heavy, false);
        }
        Hit(dmg);
        return true;
    }

    static float _nextFlinch, _hurt, _burst, _burstAt;
    static bool _air, _paused;

    static void Hit(float dmg)
    {
        var b = B;
        if (b == null || D.BfStage != BfStage.Fight || _dying || dmg <= 0) return;
        // A living shield: whoever hangs from his fist takes it.
        if (_holdsPlayer) { BfNet.Fx(BfFx.Strike, _heldId, Mathf.Min(dmg, 25)); return; }
        if (b.HeldActor && !b.HeldActor.IsDead()) { b.HeldActor.DamageActor(Mathf.Min(dmg, 40), false); return; }
        _hp -= dmg;
        // Each heavy loss of health opens one more wound, on every machine.
        var w = Mathf.FloorToInt((1 - Mathf.Max(0, _hp) / _max) * BfModel.Wounds);
        if (w > BfModel.WoundCount) BfNet.Fx(BfFx.Wound, 0, w);
        if (_hp <= 0) { Die(); return; }
        // He reels: every fifth of his health, or a hard burst (a shotgun blast, an explosion, a power swing).
        if (Time.time - _burstAt > 0.3f) _burst = 0;
        _burst += dmg;
        _burstAt = Time.time;
        _hurt += dmg;
        if ((_hurt >= _max * 0.2f || _burst >= 45) && Time.time >= _nextStagger)
        {
            _blastHit = _burst >= 45;
            _hurt = 0;
            _burst = 0;
            _nextStagger = Time.time + 7;
            _force = 100;
            // Cut short whatever he was doing (not in the middle of a leap: that lands first, then he reels).
            if (_paused) Core.Coro(Staggered(), () => Core.InGame).RunCoro();
            else if (!_air && Fighting) { LetGo(false); Run(++_gen, true); }
        }
    }

    public static void BreakFree(ulong player) => _freed.Add(player);

    // ---------------------------------------------------------------- the fight

    enum Round { Stalk, Barrage, Leap, Brute, Shield }

    static IEnumerator Fight(int g, bool resumed = false)
    {
        if (!resumed)
        {
            // Out of the trees: he circles them at a run, closing from 30 m to 14 m, then roars.
            yield return Circle(30, 14, 9, 6.5f, null);
            yield return Roar();
        }
        var last = (Round)(-1);
        var count = 0;
        while (Fighting)
        {
            if (Stagger()) { yield return Staggered(); if (!Fighting) yield break; }
            var r = PickRound(last);
            if (_force >= 0 && _force < 100) { r = (Round)_force; _force = -1; }
            last = r;
            Core.Log($"bigfoot round {r} hp={_hp:0}/{_max:0}");
            switch (r)
            {
                case Round.Stalk: yield return Stalk(); break;
                case Round.Barrage: yield return Barrage(); break;
                case Round.Leap: yield return Leap(); break;
                case Round.Brute: yield return Brute(); break;
                case Round.Shield: yield return Shield(); break;
            }
            if (!Fighting) yield break;
            yield return Pressure(Random.Range(3f, 5f));
            if (++count % 2 == 0) yield return Roar();
        }
    }

    static Round PickRound(Round last)
    {
        var all = new List<Round> { Round.Stalk, Round.Barrage, Round.Leap, Round.Brute, Round.Brute, Round.Shield };
        if (Solo && !Companion(35)) all.Remove(Round.Shield);
        all.RemoveAll(x => x == last);
        return all[Random.Range(0, all.Count)];
    }

    // Between rounds: he walks straight at the nearest one and swings.
    static IEnumerator Pressure(float secs)
    {
        var until = Time.time + secs;
        while (Fighting && Time.time < until)
        {
            if (Stagger()) yield return Staggered();
            var t = Target();
            if (!t.t) { yield return new WaitForSeconds(0.5f); continue; }
            var d = Dist(t.t);
            if (d < 4f)
            {
                yield return Swipe(t, Random.value < 0.5f ? BfAnim.SwipeL : BfAnim.SwipeR, 14, 0);
                // A beat between swipes: room to dodge or hit back.
                var rest = Time.time + Random.Range(0.8f, 1.5f);
                while (Fighting && Time.time < rest) { if (t.t) Face(t.t.position, false); yield return null; }
                continue;
            }
            Step(t.t.position, d > 15 ? 6 : 4);
            yield return null;
        }
    }

    // ---- stalk: gone into the trees, then out of nowhere on someone who is not looking.
    static IEnumerator Stalk()
    {
        var times = Random.Range(2, 4);
        for (var i = 0; i < times && Fighting; i++)
        {
            var center = Center();
            // Back into the forest, 45 m off.
            var away = Core.Flat(B.Pos - center);
            if (away.sqrMagnitude < 1) away = Vector3.forward;
            var hide = center + away.normalized * 45;
            var until = Time.time + 5;
            while (Fighting && Time.time < until && Core.Flat(hide - B.Pos).magnitude > 2) { Step(hide, 7); yield return null; }
            // Prowling around them, slowly, until someone turns their back.
            (ulong id, Transform t) prey = default;
            var yaw = Yaw(Core.Flat(B.Pos - center));
            until = Time.time + Random.Range(6f, 12f);
            while (Fighting && Time.time < until)
            {
                center = Center();
                yaw += 9 * Time.deltaTime;
                var spot = center + Quaternion.Euler(0, yaw, 0) * Vector3.forward * 42;
                Step(spot, 4);
                prey = Up().Where(p => Vector3.Angle(Core.Facing(p.t), Core.Flat(B.Pos - p.t.position)) > 110).OrderBy(_ => Random.value).FirstOrDefault();
                if (prey.t) break;
                yield return null;
            }
            if (!Fighting) yield break;
            if (!prey.t) prey = Target();
            if (!prey.t) continue;
            // The rush.
            var rush = Time.time + 8;
            while (Fighting && prey.t && Time.time < rush && Dist(prey.t) > 3.2f) { Step(prey.t.position, 8); yield return null; }
            if (!Fighting || !prey.t || Dist(prey.t) > 4.5f) continue;
            yield return Savage(prey, Random.Range(4, 7));
            // And gone again, at a run, throwing whatever dead thing he finds at them.
            yield return Circle(Dist(prey.t) + 20, 38, 4, 7, null);
            if (Fighting && Random.value < 0.7f) yield return ThrowAt(Target(), Random.value < 0.5f ? Chunk.Deer : Chunk.Cannibal);
        }
    }

    // 4-6 feral blows on one player, following them as they stagger back.
    static IEnumerator Savage((ulong id, Transform t) p, int hits)
    {
        Face(p.t.position, true);
        Anim(BfAnim.Combo);
        var len = Bigfoot.Length(BfAnim.Combo);
        var start = Time.time;
        var done = 0;
        while (Fighting && Time.time - start < len && done < hits)
        {
            var k = (Time.time - start) / len;
            if (p.t)
            {
                Face(p.t.position, false);
                if (Dist(p.t) > 2.5f) Step(p.t.position, 4, false);
            }
            if (k >= 0.15f + 0.7f * done / hits)
            {
                done++;
                foreach (var q in Up()) if (Dist(q.t) < 4f && InFront(q.t, 80)) BfNet.Fx(BfFx.Strike, q.id, 9);
            }
            yield return null;
        }
        while (Fighting && Time.time - start < len) yield return null;
    }

    // ---- barrage: he runs a wide circle and throws at them, never letting anyone hide.
    static IEnumerator Barrage()
    {
        var throws = Random.Range(4, 6);
        var yaw = Yaw(Core.Flat(B.Pos - Center()));
        var dirSign = Random.value < 0.5f ? 1 : -1;
        for (var i = 0; i < throws && Fighting; i++)
        {
            var run = Time.time + 2.2f;
            while (Fighting && Time.time < run)
            {
                yaw += dirSign * 30 * Time.deltaTime;
                Step(Center() + Quaternion.Euler(0, yaw, 0) * Vector3.forward * 24, 6.5f);
                yield return null;
            }
            var t = Up().OrderBy(_ => Random.value).FirstOrDefault();
            if (!t.t) continue;
            // Mostly rocks and clods; a log or a whole tree now and then (they cost the most to throw).
            var roll = Random.value;
            var kind = roll < 0.45f ? Chunk.Rock : roll < 0.8f ? Chunk.Earth : roll < 0.93f ? Chunk.Log : Chunk.Tree;
            yield return ThrowAt(t, kind);
        }
    }

    // Picks it up (or tears it out of the ground) and hurls it where they will be.
    static IEnumerator ThrowAt((ulong id, Transform t) p, Chunk kind)
    {
        if (!p.t) yield break;
        Face(p.t.position, true);
        // Bodies are real: a dead cannibal or deer, picked up off the ground at his feet and thrown as a ragdoll.
        VailActor body = null;
        if (kind is Chunk.Deer or Chunk.Cannibal)
        {
            var spot = B.Pos + Core.Flat(p.t.position - B.Pos).normalized * 2.2f;
            spot.y = Core.TerrainY(spot);
            yield return Ragdolls.Fetch(kind, spot, a => body = a);
            if (B == null || !Fighting) yield break;
            if (body)
            {
                Core.Held.Add(body.Pointer);
                if (body.GetWorldSimActor() is { } ws) ws._alwaysRelevant = true;
                B.HeldActor = body;
                BfNet.SnapshotNow();
            }
        }
        var heavy = kind is Chunk.Tree or Chunk.Log;
        var anim = heavy || body ? BfAnim.Lift : kind is Chunk.Rock ? BfAnim.Hurl : BfAnim.Toss;
        Anim(anim);
        var len = Bigfoot.Length(anim);
        var release = Mathf.Clamp(len * 0.5f, 0.5f, 1.6f);
        // Rocks, earth and trees are torn out of the ground in front of him and rise into his hand before the throw.
        if (!body)
        {
            var from = B.Pos + Core.Flat(p.t.position - B.Pos).normalized * (heavy ? 3.2f : 2.2f);
            BfNet.Fx(BfFx.Pull, Trees.Pack(from), (int)kind * 100 + Mathf.RoundToInt(release * 0.85f * 10));
        }
        var t0 = Time.time;
        while (Fighting && Time.time - t0 < release) { if (p.t) Face(p.t.position, false); yield return null; }
        if (!Fighting || !p.t) { Unhold(body); yield break; }
        var d = Dist(p.t);
        var secs = Mathf.Clamp(d / 24f, 0.7f, 2.2f);
        // Leads them a little: where they are heading, not where they stood.
        var lead = p.id == Net.Me && LocalPlayer.FpCharacter && LocalPlayer.FpCharacter.GetComponent<Rigidbody>() is { } rb ? Core.Flat(rb.velocity) * secs * 0.5f : Vector3.zero;
        var to = p.t.position + lead;
        BfNet.Fx(BfFx.Throw, Trees.Pack(to), (body ? 10000 : 0) + (int)kind * 100 + Mathf.RoundToInt(secs * 10));
        Unhold(body);
        while (Fighting && Time.time - t0 < len) yield return null;
    }

    // A thrown or dropped body is no longer his: it lies where it lands, like any other.
    static void Unhold(VailActor body)
    {
        if (!body) return;
        Ragdolls.Release(body);
        Core.Relax(body);
        if (B != null && B.HeldActor && B.HeldActor.Pointer == body.Pointer) { B.HeldActor = null; BfNet.SnapshotNow(); }
    }

    // ---- leap: big high jumps from one player to the next; every landing knocks down whoever is close.
    static ulong _lastLeap = ulong.MaxValue;

    static IEnumerator Leap()
    {
        var jumps = Random.Range(3, 5);
        for (var i = 0; i < jumps && Fighting; i++)
        {
            // From one of them to the next: never the same one twice in a row while there is another.
            var t = Up().OrderBy(p => p.id == _lastLeap ? 1 : 0).ThenBy(_ => Random.value).FirstOrDefault();
            if (!t.t) yield break;
            _lastLeap = t.id;
            Face(t.t.position, true);
            Anim(BfAnim.JumpUp);
            yield return new WaitForSeconds(Mathf.Min(0.5f, Bigfoot.Length(BfAnim.JumpUp) * 0.6f));
            if (!Fighting || !t.t) yield break;
            var from = B.Pos;
            var to = t.t.position + Core.Flat(from - t.t.position).normalized * 1.5f;
            to.y = Core.TerrainY(to);
            const float flight = 1.3f, peak = 10f;
            Anim(BfAnim.JumpLoop, true);
            var rot = Face(from, to);
            _air = true;
            for (var k = 0f; k < 1 && Fighting; k += Time.deltaTime / flight)
            {
                var p = Vector3.Lerp(from, to, k) + Vector3.up * (4 * peak * k * (1 - k));
                B.A.SetPositionAndRotation(p, rot, true);
                yield return null;
            }
            _air = false;
            if (!Fighting) yield break;
            B.A.SetPositionAndRotation(to, rot, true);
            Anim(BfAnim.Land);
            BfNet.Fx(BfFx.Quake, Trees.Pack(to), 5 * 1000 + 20);
            SmashAround(to, 4);
            yield return new WaitForSeconds(Mathf.Clamp(Bigfoot.Length(BfAnim.Land) * 0.6f, 0.6f, 1.4f));
        }
    }

    // ---- brute: up close and heavy.
    static IEnumerator Brute()
    {
        var moves = Random.Range(3, 5);
        for (var i = 0; i < moves && Fighting; i++)
        {
            var t = Target();
            if (!t.t) yield break;
            var d = Dist(t.t);
            var pick = Random.value;
            if (d > 12 && pick < 0.5f) { yield return Charge(t); continue; }
            // Walk up to them first.
            var walk = Time.time + 6;
            while (Fighting && t.t && Dist(t.t) > 3.5f && Time.time < walk) { Step(t.t.position, 6); yield return null; }
            if (!Fighting || !t.t) yield break;
            if (pick < 0.3f) yield return Swipe(t, BfAnim.Heavy, 30, 5);
            else if (pick < 0.55f) yield return Slam();
            else if (pick < 0.8f) yield return GrabThrow(t);
            else yield return Savage(t, Random.Range(3, 5));
        }
    }

    // He lowers his head and runs through where they stand. Trees in the way snap.
    static IEnumerator Charge((ulong id, Transform t) p)
    {
        yield return Roar(0.6f);
        if (!Fighting || !p.t) yield break;
        var dir = Core.Flat(p.t.position - B.Pos).normalized;
        var end = p.t.position + dir * 10;
        var hit = new HashSet<ulong>();
        var until = Time.time + 4.5f;
        while (Fighting && Time.time < until && Core.Flat(end - B.Pos).magnitude > 1)
        {
            if (!Step(B.Pos + dir * 5, 10)) break;
            foreach (var q in Up())
            {
                if (hit.Contains(q.id) || Core.Flat(q.t.position - B.Pos).magnitude > 3.5f) continue;
                hit.Add(q.id);
                Knock(q.id, dir, 5, 25);
            }
            yield return null;
        }
    }

    // A one-arm blow. heavy: slow, knocks flat and shoves (5 m).
    static IEnumerator Swipe((ulong id, Transform t) p, BfAnim anim, int damage, float shove)
    {
        if (p.t) Face(p.t.position, true);
        Anim(anim);
        var len = Bigfoot.Length(anim);
        var at = len * (anim == BfAnim.Heavy ? 0.5f : 0.4f);
        var t0 = Time.time;
        while (Fighting && Time.time - t0 < at) { if (p.t && Time.time - t0 < at * 0.6f) Face(p.t.position, false); yield return null; }
        if (!Fighting) yield break;
        foreach (var q in Up())
        {
            if (Dist(q.t) > (anim == BfAnim.Heavy ? 4.5f : 4f) || !InFront(q.t, 70)) continue;
            if (shove > 0) Knock(q.id, Core.Flat(q.t.position - B.Pos).normalized, shove, damage);
            else BfNet.Fx(BfFx.Strike, q.id, damage);
        }
        if (anim == BfAnim.Heavy) SmashAround(B.Pos + B.A.transform.forward * 3, 2.5f);
        while (Fighting && Time.time - t0 < len) yield return null;
    }

    // Both fists into the ground: a quake, everyone close goes down.
    static IEnumerator Slam()
    {
        Anim(BfAnim.Slam);
        var len = Bigfoot.Length(BfAnim.Slam);
        yield return new WaitForSeconds(len * 0.45f);
        if (!Fighting) yield break;
        var at = B.Pos + B.A.transform.forward * 2.5f;
        BfNet.Fx(BfFx.Quake, Trees.Pack(at), 8 * 1000 + 22);
        yield return new WaitForSeconds(len * 0.55f);
    }

    // Grabs one and throws them into the nearest tree (or a long way, if there is none).
    static IEnumerator GrabThrow((ulong id, Transform t) p)
    {
        Face(p.t.position, true);
        Anim(BfAnim.Lift);
        yield return new WaitForSeconds(0.45f);
        if (!Fighting || !p.t || Dist(p.t) > 4.5f || Down(p)) yield break;
        HoldPlayer(p.id);
        BfNet.Fx(BfFx.Hold, 0, 1);
        BfNet.Fx(BfFx.Grab, p.id, 3 * 100 + 4);
        BfNet.SnapshotNow();
        yield return new WaitForSeconds(1.3f);
        if (B == null) yield break;
        Hurl(p);
    }

    // He lets go with a throw: into a tree 8-22 m away if there is one, else far along his facing.
    static void Hurl((ulong id, Transform t) p)
    {
        if (B == null) return;
        Anim(BfAnim.Hurl);
        var from = p.t ? p.t.position : B.Pos;
        var tree = Trees.Around(from, 22).Where(x => x && Core.Flat(x.position - from).magnitude > 8).OrderBy(x => Vector3.Angle(B.A.transform.forward, Core.Flat(x.position - B.Pos))).FirstOrDefault();
        var to = tree ? tree.position : from + B.A.transform.forward * 16;
        var rel = Core.Flat(to - from) * 10;
        var x = Mathf.Clamp(Mathf.RoundToInt(rel.x) + 250, 0, 499);
        var z = Mathf.Clamp(Mathf.RoundToInt(rel.z) + 250, 0, 499);
        BfNet.Fx(BfFx.Hurl, p.id, x * 1000 + z);
        DropPlayer();
        BfNet.Fx(BfFx.Hold, 0, 0);
        BfNet.SnapshotNow();
    }

    // ---- shield: someone in his fist while he fights.
    static IEnumerator Shield()
    {
        _freed.Clear();
        (ulong id, Transform t) held = default;
        VailActor buddy = null;
        if (!Solo)
        {
            held = Target();
            if (!held.t) yield break;
            var walk = Time.time + 7;
            while (Fighting && held.t && Dist(held.t) > 3.5f && Time.time < walk) { Step(held.t.position, 6.5f); yield return null; }
            if (!Fighting || !held.t || Dist(held.t) > 4.5f || Down(held)) yield break;
            Face(held.t.position, true);
            Anim(BfAnim.Lift);
            yield return new WaitForSeconds(0.45f);
            if (!Fighting || !held.t || Dist(held.t) > 5) yield break;
            HoldPlayer(held.id);
            BfNet.Fx(BfFx.Grab, held.id, 20 * 100 + 1);
        }
        else
        {
            buddy = Companion(35);
            if (!buddy) yield break;
            var walk = Time.time + 9;
            while (Fighting && buddy && Vector3.Distance(buddy.transform.position, B.Pos) > 3.5f && Time.time < walk) { Step(buddy.transform.position, 6.5f); yield return null; }
            if (!Fighting || !buddy || buddy.IsDead() || Vector3.Distance(buddy.transform.position, B.Pos) > 7) yield break;
            Face(buddy.transform.position, true);
            Anim(BfAnim.Lift);
            yield return new WaitForSeconds(0.45f);
            if (!Fighting || !buddy) yield break;
            Core.Freeze(buddy);
            // Nobody can talk to them or give them orders while they are in his fist.
            Ragdolls.Mute(buddy, true);
            B.HeldActor = buddy;
        }
        B.Holding = true;
        Core.Log($"shield holds {(held.t ? "player " + held.id : buddy ? "companion " + buddy.TypeId : "-")}");
        var t0 = Time.time;
        BfNet.Fx(BfFx.Hold, 0, 1);
        BfNet.SnapshotNow();
        // Twenty seconds at most; a held player can tear free (the struggle), and dying ends it.
        var until = Time.time + 20;
        var nextSwing = Time.time + 2;
        while (Fighting && Time.time < until)
        {
            if (held.t && (_freed.Contains(held.id) || Down(held))) break;
            if (buddy && buddy.IsDead()) break;
            // He walks to someone else and beats them with the body in his hand: both get hurt.
            var other = Up().OrderBy(p => Dist(p.t)).FirstOrDefault();
            if (other.t)
            {
                if (Dist(other.t) > 4f) Step(other.t.position, 5);
                else if (Time.time >= nextSwing)
                {
                    nextSwing = Time.time + 4f;
                    Face(other.t.position, true);
                    Anim(BfAnim.HoldSwing);
                    yield return new WaitForSeconds(Bigfoot.Length(BfAnim.HoldSwing) * 0.45f);
                    if (!Fighting) break;
                    if (other.t && Dist(other.t) < 4.5f && InFront(other.t, 80))
                    {
                        Knock(other.id, Core.Flat(other.t.position - B.Pos).normalized, 4, 20);
                        Core.Log($"shield swing hits player {other.id}, held one hurt too");
                        if (held.t) BfNet.Fx(BfFx.Strike, held.id, 10);
                        if (buddy) buddy.DamageActor(15, false);
                    }
                    continue;
                }
                else Face(other.t.position, false);
            }
            yield return null;
        }
        Core.Log($"shield ends after {Time.time - t0:0.0} s: {(held.t && _freed.Contains(held.id) ? "broke free" : held.t && Fighting && !Down(held) ? "hurled" : buddy && !buddy.IsDead() && Fighting ? "companion thrown" : "let go")}");
        if (held.t && !_freed.Contains(held.id) && Fighting) Hurl(held);
        else if (buddy && B != null && B.HeldActor && B.HeldActor.Pointer == buddy.Pointer && !buddy.IsDead() && Fighting) Fling(buddy);
        else LetGo(true);
    }

    // Kelvin or Virginia thrown at the nearest player (or far ahead): they fly limp, then get up a few seconds later.
    static void Fling(VailActor buddy)
    {
        Anim(BfAnim.Hurl);
        var other = Up().OrderBy(p => Dist(p.t)).FirstOrDefault();
        var to = other.t && Dist(other.t) < 22 ? other.t.position : B.Pos + B.A.transform.forward * 14;
        var secs = Mathf.Clamp(Vector3.Distance(B.Pos, to) / 16f, 0.6f, 1.6f);
        BfNet.Fx(BfFx.Throw, Trees.Pack(to), 10000 + (int)Chunk.Cannibal * 100 + Mathf.RoundToInt(secs * 10));
        Ragdolls.Release(buddy);
        B.HeldActor = null;
        B.Holding = false;
        BfNet.Fx(BfFx.Hold, 0, 0);
        BfNet.SnapshotNow();
        Core.Coro(GetUp(buddy, secs + 1.5f), () => Core.InGame, () => { Ragdolls.Mute(buddy, false); Core.Relax(buddy); }).RunCoro();
    }

    // A companion he threw lies where it landed for a moment, then is theirs again.
    static IEnumerator GetUp(VailActor a, float wait)
    {
        yield return new WaitForSeconds(wait);
        if (!a) yield break;
        Ragdolls.Mute(a, false);
        Core.Relax(a);
    }

    // Whoever he holds drops where they are.
    static void LetGo(bool anim)
    {
        var b = B;
        if (b == null) return;
        if (_holdsPlayer) BfNet.Fx(BfFx.Release, _heldId, 0);
        _holdsPlayer = false;
        if (b.HeldActor)
        {
            var a = b.HeldActor;
            Ragdolls.Release(a);
            if (!Ragdolls.Limp(a))
            {
                // A living companion is set down in front of him.
                var p = b.Pos + b.A.transform.forward * 3;
                p.y = Core.TerrainY(p);
                a.SetPositionAndRotation(p, Quaternion.Euler(0, a.transform.eulerAngles.y, 0), true);
            }
            Ragdolls.Mute(a, false);
            Core.Relax(a);
        }
        b.HeldPlayer = 0;
        b.HeldActor = null;
        if (b.Holding) BfNet.Fx(BfFx.Hold, 0, 0);
        if (anim && Fighting) Anim(BfAnim.Stagger);
        BfNet.SnapshotNow();
    }

    // Kelvin or Virginia close to him (or to the player).
    static VailActor Companion(float r)
    {
        if (B == null) return null;
        foreach (var a in VailActorManager.GetActiveActors().ToArray())
        {
            if (!a || a.IsDead() || a.TypeId is not (VailActorTypeId.Robby or VailActorTypeId.Virginia)) continue;
            if (Vector3.Distance(a.transform.position, B.Pos) < r || Core.Self && Vector3.Distance(a.transform.position, LocalPlayer.Transform.position) < r) return a;
        }
        return null;
    }

    // ---- roar: everything else goes quiet within 100 m.
    static IEnumerator Roar(float frac = 1)
    {
        Anim(BfAnim.Roar);
        BfNet.Fx(BfFx.Roar, 0, 0);
        yield return new WaitForSeconds(Bigfoot.Length(BfAnim.Roar) * frac);
    }

    // A big hit makes him rock back for a moment.
    static bool Stagger() => _force == 100;

    // How he reels: a blast doubles him over behind his arms, a hit on the run trips him to one knee,
    // otherwise he staggers back or shakes off the pain. (Cut a little short: the fight goes on from the blend.)
    static bool _blastHit;

    static IEnumerator Staggered()
    {
        _force = -1;
        LetGo(false);
        var b = B;
        var running = b != null && b.Speed > 4;
        BfAnim a;
        float secs;
        if (_blastHit) { a = BfAnim.Blast; secs = 3.4f; }
        else if (running) { a = BfAnim.Reel; secs = 2.6f; }
        else if (Random.value < 0.5f) { a = BfAnim.Stagger; secs = 2.4f; }
        else { a = BfAnim.Pain; secs = 2.8f; }
        _blastHit = false;
        Anim(a);
        BfNet.Fx(BfFx.Stagger, 0, 0);
        Core.Log($"bigfoot reels: {a}");
        var until = Time.time + Mathf.Min(secs, Bigfoot.Length(a));
        // He stays where he is while he reels.
        while (Time.time < until && Fighting) yield return null;
    }

    // He runs a circle around them from one radius to another.
    static IEnumerator Circle(float r0, float r1, float secs, float speed, Func<bool> stop)
    {
        var yaw = Yaw(Core.Flat(B.Pos - Center()));
        var sign = Random.value < 0.5f ? 1 : -1;
        var t0 = Time.time;
        while (Fighting && Time.time - t0 < secs && (stop == null || !stop()))
        {
            var k = (Time.time - t0) / secs;
            var r = Mathf.Lerp(r0, r1, k);
            yaw += sign * speed / Mathf.Max(r, 5) * Mathf.Rad2Deg * Time.deltaTime;
            Step(Center() + Quaternion.Euler(0, yaw, 0) * Vector3.forward * r, speed);
            yield return null;
        }
    }

    // ---------------------------------------------------------------- death and leaving

    static void Die()
    {
        if (_dying) return;
        _dying = true;
        LetGo(false);
        Anim(BfAnim.Die);
        BfNet.Fx(BfFx.Death, 0, 0);
        D.BfStage = BfStage.Defeated;
        D.BfDefeats++;
        D.BfReturnHour = Core.Hour + 72;
        BfNet.SnapshotNow();
        Core.Log("bigfoot defeated");
        var g = ++_gen;
        var a = B.A;
        Core.Coro(Remove(a, 45), () => Core.InGame).RunCoro();
    }

    static IEnumerator Remove(VailActor a, float after)
    {
        yield return new WaitForSeconds(after);
        if (B != null && B.A && a && B.Ptr == a.Pointer) Bigfoot.Drop();
        if (a) { Core.Held.Remove(a.Pointer); if (!a.IsDead()) VailActorManager.RemoveActor(a); }
        if (B == null) D.BfUid = 0;
        BfNet.SnapshotNow();
    }

    // Back into the forest (nobody left, or a reset): the tree stands again.
    public static void End()
    {
        _gen++;
        _paused = false;
        LetGo(false);
        var a = B?.A;
        Bigfoot.Drop();
        if (a) { Core.Held.Remove(a.Pointer); if (!a.IsDead()) VailActorManager.RemoveActor(a); }
        if (a) D.BfUid = 0;
        if (D.BfStage == BfStage.Fight) D.BfStage = BfStage.Dormant;
        _dying = _spawning = false;
        _chops = 0;
        _force = -1;
        BfNet.SnapshotNow();
    }

    // Leaving the world: nothing of him stays.
    public static void Clear()
    {
        _gen++;
        _chops = 0;
        _dying = _spawning = _paused = _air = false;
        _force = -1;
        _freed.Clear();
        Retired.Clear();
        _cleaned = false;
        _tries = 0;
        _nextTry = 0;
        _holdsPlayer = false;
        if (D.BfStage == BfStage.Fight) D.BfStage = BfStage.Dormant;
    }

    // ---------------------------------------------------------------- helpers

    static bool Solo => Core.Players.Count(p => p.t) <= 1;

    static bool Down((ulong id, Transform t) p) => p.id == Net.Me ? Dread.Down : Brain.ClientDown.Contains(p.id);

    // Players he can go for: on their feet, on land, not the one in his fist.
    static List<(ulong id, Transform t)> Up() => Core.Players.Where(p => p.t && !Down(p) && !Core.InWater(p.t.position) && !(_holdsPlayer && p.id == _heldId)).ToList();

    static (ulong id, Transform t) Target() => B == null ? default : Up().OrderBy(p => Dist(p.t)).FirstOrDefault();

    static Vector3 Center()
    {
        var ps = Core.Players.Where(p => p.t && (B == null || Vector3.Distance(p.t.position, B.Pos) < 200)).ToList();
        if (ps.Count == 0) return B != null ? B.Pos : Core.Self ? LocalPlayer.Transform.position : BfLair.Pos;
        var c = Vector3.zero;
        foreach (var p in ps) c += p.t.position;
        return c / ps.Count;
    }

    static float Dist(Transform t) => t && B != null ? Core.Flat(t.position - B.Pos).magnitude : 999;

    static bool InFront(Transform t, float ang) => Vector3.Angle(B.A.transform.forward, Core.Flat(t.position - B.Pos)) < ang;

    static float Yaw(Vector3 dir) { var y = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg; return y < 0 ? y + 360 : y; }

    static Quaternion Face(Vector3 from, Vector3 to)
    {
        var d = Core.Flat(to - from);
        return d.sqrMagnitude < 0.001f ? Quaternion.identity : Quaternion.LookRotation(d);
    }

    // Turns toward a point (at once, or a step at a time).
    static void Face(Vector3 to, bool now)
    {
        if (B == null || !B.A) return;
        var want = Face(B.Pos, to);
        var rot = now ? want : Quaternion.RotateTowards(B.A.transform.rotation, want, 240 * Time.deltaTime);
        B.A.SetPositionAndRotation(B.Pos, rot, true);
    }

    static float _nextSmash;
    static readonly Trees.Budget SmashBudget = new();

    // (The host's own budget: what he knocks down by running, leaping and swiping.)
    static bool SmashToken() => SmashBudget.Take();

    // One frame of walking/running toward a point on the ground. False when water or a cliff stops him.
    static float _stuckSince, _lastRefused = -9;

    // He is a tank: a heavy walk to a lumbering run (a sprinting player keeps ahead); only the charge is a real burst.
    static bool Step(Vector3 to, float speed, bool turn = true)
    {
        var b = B;
        if (b == null || !b.A) return false;
        var p = b.Pos;
        var d = Core.Flat(to - p);
        var dist = d.magnitude;
        if (dist < 0.3f) return true;
        var dir = d / dist;
        var next = p + dir * Mathf.Min(dist, speed * Time.deltaTime);
        next.y = Core.TerrainY(next);
        // He keeps out of the water and off cliffs, but never freezes in place: already wet, or stuck for a second, he goes anyway.
        if (Core.InWater(next) && !Core.InWater(p) || Mathf.Abs(next.y - p.y) > 3)
        {
            // A fresh run of refusals starts the clock.
            if (Time.time - _lastRefused > 0.3f) _stuckSince = Time.time;
            _lastRefused = Time.time;
            if (Time.time - _stuckSince < 1) return false;
        }
        var rot = turn ? Quaternion.RotateTowards(b.A.transform.rotation, Quaternion.LookRotation(dir), 300 * Time.deltaTime) : b.A.transform.rotation;
        b.A.SetPositionAndRotation(next, rot, true);
        // Nothing stops him: trees he runs into break and fall.
        if (speed > 6.5f && Time.time >= _nextSmash)
        {
            _nextSmash = Time.time + 0.5f;
            if (Physics.SphereCast(next + Vector3.up * 2, 1.2f, dir, out var h, 2.5f, ~0, QueryTriggerInteraction.Ignore) && Trees.TreeOf(h.collider) is { } tree && SmashToken())
                BfNet.Fx(BfFx.Smash, Trees.Pack(tree.position), Yaw(dir));
        }
        return true;
    }

    // Trees right around a landing or a blow go down.
    static void SmashAround(Vector3 at, float r)
    {
        foreach (var t in Trees.Around(at, r).Where(x => x && Core.Flat(x.position - at).magnitude <= r).Take(2))
        {
            if (!SmashToken()) return;
            var away = Core.Flat(t.position - at);
            BfNet.Fx(BfFx.Smash, Trees.Pack(t.position), away.sqrMagnitude > 0.01f ? Yaw(away) : Random.Range(0, 360f));
        }
    }

    static void Anim(BfAnim a, bool loop = false) => BfNet.Fx(BfFx.Anim, loop ? 1UL : 0UL, (int)a);

    // arg: metres * 100000 + damage * 1000 + heading.
    static void Knock(ulong id, Vector3 dir, float metres, int damage) =>
        BfNet.Fx(BfFx.Knock, id, Mathf.RoundToInt(metres) * 100000 + damage * 1000 + Mathf.RoundToInt(Yaw(dir)) % 360);

    // ---------------------------------------------------------------- debug

    public static string Status() => $"bigfoot stage={D.BfStage} chops={_chops}/{ChopsToFell} hp={Mathf.Max(0, _hp):0}/{_max:0} defeats={D.BfDefeats} lair={BfLair.Pos} | {B?.Describe() ?? "no bigfoot"}";

    // Testing: that round now, cutting the current one short.
    static void Force(Round r)
    {
        if (!Fighting) return;
        LetGo(false);
        _force = (int)r;
        Run(++_gen, true);
    }

    public static void Debug(string what)
    {
        switch (what)
        {
            case "spawn":
                if (D.BfStage == BfStage.Fight) break;
                D.BfStage = BfStage.Dormant;
                Wake(Net.Me);
                break;
            case "chop": Chop(Net.Me); break;
            case "stalk": Force(Round.Stalk); break;
            case "barrage": Force(Round.Barrage); break;
            case "leap": Force(Round.Leap); break;
            case "brute": Force(Round.Brute); break;
            case "shield": Force(Round.Shield); break;
            case "roar": if (Fighting) { Anim(BfAnim.Roar); BfNet.Fx(BfFx.Roar, 0, 0); } break;
            case "low": if (Fighting) _hp = Mathf.Min(_hp, _max * 0.1f); break;
            case "kill": if (Fighting) Die(); break;
            // Tests: he stands still (no rounds) until resumed.
            case "pause": if (Fighting) { _gen++; LetGo(false); _paused = true; } break;
            case "resume": if (Fighting) { _paused = false; Run(++_gen, true); } break;
            // One move on its own, with the fight loop paused (for tests).
            case "throwrock": case "throwtree": case "throwlog": case "throwearth": case "throwbody": case "throwdeer": case "holdbuddy":
            {
                if (!Fighting || B == null) break;
                _gen++;
                LetGo(false);
                _beat = Time.time + 60;
                var g = _gen;
                IEnumerator move = what switch
                {
                    "throwrock" => ThrowAt(Target(), Chunk.Rock),
                    "throwtree" => ThrowAt(Target(), Chunk.Tree),
                    "throwlog" => ThrowAt(Target(), Chunk.Log),
                    "throwearth" => ThrowAt(Target(), Chunk.Earth),
                    "throwbody" => ThrowAt(Target(), Chunk.Cannibal),
                    "throwdeer" => ThrowAt(Target(), Chunk.Deer),
                    _ => Shield(),
                };
                Core.Coro(move, () => Core.InGame && g == _gen).RunCoro();
                break;
            }
            case "reset":
                End();
                D.BfStage = BfStage.Dormant;
                D.BfReturnHour = 0;
                BfNet.SnapshotNow();
                break;
        }
    }
}
