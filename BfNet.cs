using RedLoader;
using SonsSdk;
using Bolt;
using Sons.Ai.Vail;
using SonsSdk.Networking;
using TheForest.Utils;
using UdpKit;
using UnityEngine;

namespace Cryptids;

public enum BfStage : byte { Dormant, Fight, Defeated }

public enum BfFx : byte { Anim, Hold, Throw, Quake, Knock, Strike, Roar, Chop, LairFell, Smash, Grab, Release, Hurl, Death, Stagger, Wound, Flinch, Pull }

// The Bigfoot's own channel. The host runs him; everyone gets his state and his moves, and plays them on their own machine.
// Each machine checks only its own player for hits and moves only that player.
public class BfNet : Packets.NetEvent
{
    public enum Req : byte { Chop }

    const byte Snapshot = 1, Effect = 2, Request = 3;

    public static readonly BfNet Event = new();
    public override string Id => "Cryptids_Bigfoot";

    static BfStage _stage;
    static ulong _held, _heldActor;
    // The last body seen in his fist: a throw that arrives after the snapshot that let go of it still finds it.
    static ulong _recentHeld;
    public static BfStage Stage => Net.Client ? _stage : Core.D.BfStage;
    static float _nextSnap;
    static ulong _lastId, _lastHeld, _lastHeldActor;
    static BfStage _lastStage;
    // Host: which way the lair tree went over, sent in every snapshot so a client that missed it still sees it fall.
    static float _lairYaw;
    // Client: a snapshot came (the hello is answered).
    public static bool Heard { get; private set; }

    public static void Clear()
    {
        _stage = BfStage.Dormant;
        Heard = false;
        _held = _heldActor = _recentHeld = 0;
        Bigfoot.NetId = 0;
        _lastId = _lastHeld = _lastHeldActor = 0;
    }

    static float _nextLook;

    public static void Tick()
    {
        if (!Net.Online) return;
        if (Net.Client) { ClientTick(); return; }
        // Ten looks a second are plenty to notice a change.
        if (Time.time < _nextLook) return;
        _nextLook = Time.time + 0.1f;
        var b = Bigfoot.Local;
        var id = b != null && b.A ? Net.IdOf(b.A) : 0;
        var held = b?.HeldPlayer ?? 0;
        var ha = b != null && b.HeldActor ? Net.IdOf(b.HeldActor) : 0;
        var changed = id != _lastId || held != _lastHeld || ha != _lastHeldActor || Core.D.BfStage != _lastStage;
        if (!changed && Time.time < _nextSnap) return;
        SnapshotNow();
    }

    public static void SnapshotNow()
    {
        if (!Net.Online || Net.Client) return;
        var b = Bigfoot.Local;
        _lastId = b != null && b.A ? Net.IdOf(b.A) : 0;
        _lastHeld = b?.HeldPlayer ?? 0;
        _lastHeldActor = b != null && b.HeldActor ? Net.IdOf(b.HeldActor) : 0;
        _lastStage = Core.D.BfStage;
        _nextSnap = Time.time + (_lastStage == BfStage.Fight ? 0.5f : 3f);
        Write(Event.NewPacket(40, GlobalTargets.Others), _lastStage, _lastId, _lastHeld, _lastHeldActor);
    }

    // Host: the snapshot for one client only (the answer to its hello).
    public static void SnapshotTo(BoltConnection to)
    {
        if (!Net.Online || Net.Client || to == null) return;
        var b = Bigfoot.Local;
        Write(Event.NewPacket(40, to), Core.D.BfStage, b != null && b.A ? Net.IdOf(b.A) : 0, b?.HeldPlayer ?? 0, b != null && b.HeldActor ? Net.IdOf(b.HeldActor) : 0);
    }

    static void Write(Packets.EventPacket p, BfStage stage, ulong id, ulong held, ulong heldActor)
    {
        p.Packet.WriteByte(Snapshot);
        p.Packet.WriteByte((byte)stage);
        p.Packet.WriteULong(id);
        p.Packet.WriteULong(held);
        p.Packet.WriteULong(heldActor);
        p.Packet.WriteByte((byte)BfModel.WoundCount);
        p.Packet.WriteFloat(_lairYaw);
        Event.Send(p);
    }

    // Client, just before the frame is drawn: a body that arrived over the network this frame is dressed before anyone
    // sees the plain cannibal.
    public static void Catch()
    {
        if (Bigfoot.NetId == 0 || Bigfoot.Local != null && Bigfoot.Local.A) return;
        if (Net.Find<VailActor>(Bigfoot.NetId) is { } a && a) Bigfoot.Take(a);
    }

    // The client's body follows the host's: found by its network id, dressed once.
    static void ClientTick()
    {
        if (Bigfoot.NetId == 0) { if (Bigfoot.Local != null) Bigfoot.Drop(); return; }
        if (Bigfoot.Local == null || !Bigfoot.Local.A || Net.IdOf(Bigfoot.Local.A) != Bigfoot.NetId)
        {
            var a = Net.Find<VailActor>(Bigfoot.NetId);
            if (a) Bigfoot.Take(a);
            else if (Bigfoot.Local != null) Bigfoot.Drop();
        }
        if (Bigfoot.Local is { } b)
        {
            b.HeldPlayer = _held;
            b.HeldActor = _heldActor != 0 ? Net.Find<VailActor>(_heldActor) : null;
        }
    }

    public static void Fx(BfFx kind, ulong player, float arg)
    {
        if (kind == BfFx.LairFell && !Net.Client) _lairYaw = arg;
        try { Run(kind, player, arg); } catch (Exception e) { Core.Err(e); }
        if (!Net.Online || Net.Client) return;
        var p = Event.NewPacket(16, GlobalTargets.Others);
        p.Packet.WriteByte(Effect);
        p.Packet.WriteByte((byte)kind);
        p.Packet.WriteULong(player);
        p.Packet.WriteFloat(arg);
        Event.Send(p);
    }

    static float Near(Vector3 at) => Core.Self is { } me && me ? 1 - Mathf.Clamp01(Vector3.Distance(me.position, at) / 120f) : 0;

    static void Run(BfFx kind, ulong player, float arg)
    {
        // (A server has no player of its own: nothing is ever its own to feel.)
        var mine = !Core.Ds && (player == 0 || player == Net.Me);
        var b = Bigfoot.Local;
        var at = b != null && b.A ? b.Pos : BfLair.Pos;
        var near = Near(at);
        switch (kind)
        {
            case BfFx.Anim:
                b?.Act((BfAnim)(int)arg, player == 1);
                break;
            case BfFx.Hold:
                if (b != null) { b.Holding = arg > 0; if (arg <= 0) b.StopAct(); }
                break;
            case BfFx.Throw:
            {
                // player: where it lands; arg: 10000 if it is the body in his hand + what it is * 100 + flight time in tenths.
                if (b == null || !b.A) break;
                var k = (int)arg;
                var real = k >= 10000;
                k %= 10000;
                var to = Trees.Unpack(player);
                var held = b.HeldActor ? b.HeldActor : real && Net.Client && _recentHeld != 0 ? Net.Find<VailActor>(_recentHeld) : null;
                if (real && held)
                {
                    if (Ragdolls.Throw(held, to + Vector3.up, k % 100 / 10f, (Chunk)(k / 100))) break;
                    // Kelvin or Virginia: thrown whole.
                    if (!held.IsDead()) { Ragdolls.FlingWhole(held, to, k % 100 / 10f, (Chunk)(k / 100)); break; }
                }
                Boulders.Throw(b.Grip, to, (Chunk)(k / 100), k % 100 / 10f);
                break;
            }
            case BfFx.Pull:
            {
                // player: the ground it comes out of; arg: what it is * 100 + time to the hand in tenths.
                if (b == null || !b.A) break;
                var k = (int)arg;
                var fallback = b.Grip;
                Boulders.Pull(Trees.Unpack(player), (Chunk)(k / 100), k % 100 / 10f, () => Bigfoot.Local != null && Bigfoot.Local.A ? Bigfoot.Local.Grip : fallback);
                break;
            }
            case BfFx.Quake:
            {
                var k = (int)arg;
                Boulders.Quake(Trees.Unpack(player), k / 1000, k % 1000);
                break;
            }
            case BfFx.Knock:
            {
                // arg: metres * 100000 + damage * 1000 + heading.
                if (!mine) break;
                var k = (int)arg;
                Boulders.Hit(k % 1000, k / 100000, k / 1000 % 100);
                break;
            }
            case BfFx.Strike:
                if (!mine || !LocalPlayer.Vitals || Dread.Down) break;
                Dread.Hurt(arg);
                LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.8f);
                Audio.Play(Audio.Thump, 1f);
                break;
            case BfFx.Roar:
                Roar(at);
                break;
            case BfFx.Chop:
                BfLair.Chopped((int)arg);
                break;
            case BfFx.LairFell:
                BfLair.Fall(arg);
                break;
            case BfFx.Smash:
                if (Trees.Find(Trees.Unpack(player), 3) is { } tr) Trees.Smash(tr, arg);
                break;
            case BfFx.Grab:
                // arg: seconds * 100 + damage per second.
                if (mine) Dread.Grabbed((int)arg / 100, (int)arg % 100, 0, false);
                Audio.Play(Audio.Scream, 0.3f + 0.7f * near, at);
                break;
            case BfFx.Release:
                if (mine) Dread.Released();
                break;
            case BfFx.Hurl:
            {
                // Thrown into a tree: where it stands, relative to the thrown player, in tenths of a metre.
                if (!mine || !LocalPlayer.Transform) break;
                Dread.Released();
                var a = (int)arg;
                var to = LocalPlayer.Transform.position + new Vector3(a / 1000 - 250, 0, a % 1000 - 250) * 0.1f;
                if (Trees.Find(to, 3) is { } t) to = t.position;
                Fling.Throw(to, 24, false);
                break;
            }
            case BfFx.Flinch:
            {
                // player: the hit box + 1 (0: none); arg: heavy * 1000000 + damage * 1000 + heading of the blow.
                var k = (int)arg;
                b?.Kick((int)player - 1, FromYaw(k % 1000), k / 1000 % 1000, k >= 1000000, false);
                break;
            }
            case BfFx.Wound:
                BfModel.Bleed((int)arg);
                break;
            case BfFx.Stagger:
                Boulders.Crumble();
                Audio.Play(Audio.Pain, 0.5f + 0.7f * near, at);
                Audio.Play(Audio.Thump, 0.4f + 0.6f * near, at);
                break;
            case BfFx.Death:
                Audio.Play(Audio.Scream, 0.4f + 0.6f * near, at);
                Audio.Play(Audio.Horror, 0.3f + 0.7f * near);
                if (near > 0.6f) LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 1.2f);
                break;
        }
    }

    static int _roarGen;

    // His roar drowns everything within 100 m: the forest goes silent around it, the ground shakes close by.
    static void Roar(Vector3 at)
    {
        if (!Core.Self) return;
        var d = Vector3.Distance(LocalPlayer.Transform.position, at);
        if (d > 100) return;
        var k = 1 - d / 100;
        Audio.Silence(true);
        Audio.Play(Audio.Scream, 1.2f + k * 0.8f, at);
        Audio.Play(Audio.Thunder, 0.3f + k * 0.5f, at);
        LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.3f + k * 1.4f);
        var g = ++_roarGen;
        Core.Coro(Unsilence(g), () => Core.InGame).RunCoro();
    }

    static System.Collections.IEnumerator Unsilence(int g)
    {
        yield return new WaitForSeconds(4f);
        if (g == _roarGen) Audio.Silence(false);
    }

    public static void Ask(Req req)
    {
        if (!Net.Client) { Handle(req, Net.Me); return; }
        var p = Event.NewPacket(4, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(Request);
        p.Packet.WriteByte((byte)req);
        Event.Send(p);
    }

    public static Vector3 FromYaw(float yaw) => Quaternion.Euler(0, yaw, 0) * Vector3.forward;

    static void Handle(Req req, ulong player)
    {
        if (req == Req.Chop) BfBrain.Chop(player);
    }

    public override void Read(UdpPacket packet, BoltConnection from)
    {
        if (!Core.InGame) return;
        switch (packet.ReadByte())
        {
            case Snapshot when Net.Client:
                _stage = (BfStage)packet.ReadByte();
                Bigfoot.NetId = packet.ReadULong();
                _held = packet.ReadULong();
                _heldActor = packet.ReadULong();
                if (_heldActor != 0) _recentHeld = _heldActor;
                BfModel.Bleed(packet.ReadByte());
                var lairYaw = packet.ReadFloat();
                Heard = true;
                ClientTick();
                // He is out: a lair tree still standing here missed its fall (the effect got lost). It goes over now.
                if (_stage != BfStage.Dormant) BfLair.Fall(lairYaw);
                break;
            case Effect when Net.Client:
            {
                var kind = (BfFx)packet.ReadByte();
                var player = packet.ReadULong();
                try { Run(kind, player, packet.ReadFloat()); } catch (Exception e) { Core.Err(e); }
                break;
            }
            case Request when !Net.Client:
            {
                var req = (Req)packet.ReadByte();
                if (Net.PlayerOf(from) is var player and > 0) Handle(req, player);
                break;
            }
        }
    }
}
