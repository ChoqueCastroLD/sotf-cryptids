using Bolt;
using Sons.Ai.Vail;
using SonsSdk.Networking;
using TheForest.Utils;
using UdpKit;
using UnityEngine;

namespace Cryptids;

// The host runs the Slender Man. Everyone else gets his state (stage, actor, pose) and one-off effects,
// and tells the host what they do (take the note, search the body) and whether they are looking at him.
public class Net : Packets.NetEvent
{
    public enum Req : byte { Note, Loot, Free, Knock }

    const byte Snapshot = 1, Effect = 2, CarryMsg = 3, HangMsg = 4, VoiceMsg = 5, Give = 6, Request = 7, Seeing = 8;

    public static readonly Net Event = new();
    public override string Id => "Cryptids_Net";

    public static bool Online => BoltNetwork.isRunning;
    public static bool Client => BoltNetwork.isClient;
    // (A dedicated server plays no one: 0, like no player at all.)
    public static ulong Me => !Core.Ds && Online && LocalPlayer.Transform && LocalPlayer.Transform.GetComponent<BoltEntity>() is { } e ? e.networkId.PackedValue : 0;

    public static ulong IdOf(Component c) => c && c.GetComponent<BoltEntity>() is { } e && e.isAttached ? e.networkId.PackedValue : 0;

    public static T Find<T>(ulong id) where T : Component
    {
        if (id == 0 || !Online) return null;
        var e = BoltNetwork.FindEntity(new NetworkId(id));
        return e ? e.GetComponent<T>() : null;
    }

    static Stage _stage;
    // A client only trusts the stage once the host has spoken: a host without the mod never does.
    public static bool HeardHost => !Client || _heard;
    static bool _heard;
    public static byte ClientFlags;
    public static Stage Stage => Client ? _stage : Core.D.Stage;

    static float _nextSnap;
    static byte _lastFlags;
    static ulong _lastId;
    static Stage _lastStage;
    static ulong _pendingCarry;
    static float _pendingUntil;

    public static void Clear()
    {
        _stage = Stage.Dormant;
        _heard = false;
        Slender.NetId = 0;
        _pendingCarry = 0;
        _lastFlags = 0;
        _lastId = 0;
        ClientWounds = _lastWounds = 0;
    }

    public static byte ClientWounds;
    static byte _lastWounds;

    static byte Flags()
    {
        var s = Slender.Local;
        if (s == null || !s.A) return 0;
        return (byte)(s.Flags | (Brain.Limping ? 8 : 0));
    }

    static byte Wounds() => Slender.Local is { } s ? s.Wounds : (byte)0;

    public static void Tick()
    {
        if (!Online) return;
        if (Client)
        {
            if (_pendingCarry != 0)
            {
                var v = Find<VailActor>(_pendingCarry);
                if (Time.time > _pendingUntil) _pendingCarry = 0;
                else if (v && Slender.Local != null && Carry.HeadOf(v) is { } rb && !rb.isKinematic)
                {
                    Slender.Local.Hold(v);
                    _pendingCarry = 0;
                }
            }
            return;
        }
        var id = Slender.Local != null && Slender.Local.A ? IdOf(Slender.Local.A) : 0;
        var flags = Flags();
        var changed = flags != _lastFlags || id != _lastId || Core.D.Stage != _lastStage || Wounds() != _lastWounds;
        if (!changed && Time.time < _nextSnap) return;
        SendSnapshot(id, flags);
    }

    public static void SnapshotNow()
    {
        if (!Online || Client) return;
        SendSnapshot(Slender.Local != null && Slender.Local.A ? IdOf(Slender.Local.A) : 0, Flags());
    }

    static void SendSnapshot(ulong id, byte flags)
    {
        _lastFlags = flags;
        _lastId = id;
        _lastStage = Core.D.Stage;
        _lastWounds = Wounds();
        _nextSnap = Time.time + (Core.D.Stage == Stage.Dormant ? 2f : 0.25f);
        var p = Event.NewPacket(16, GlobalTargets.Others);
        p.Packet.WriteByte(Snapshot);
        p.Packet.WriteByte((byte)Core.D.Stage);
        p.Packet.WriteULong(id);
        p.Packet.WriteByte(flags);
        p.Packet.WriteByte(_lastWounds);
        Event.Send(p);
    }

    // An effect for everyone (player 0) or for one player, played here too.
    public static void Fx(Fx kind, ulong player, float arg)
    {
        // A broken effect must not take the host's AI down with it.
        try { Run(kind, player, arg); } catch (System.Exception e) { Core.Err(e); }
        if (!Online || Client) return;
        var p = Event.NewPacket(16, GlobalTargets.Others);
        p.Packet.WriteByte(Effect);
        p.Packet.WriteByte((byte)kind);
        p.Packet.WriteULong(player);
        p.Packet.WriteFloat(arg);
        Event.Send(p);
    }

    static void Run(Fx kind, ulong player, float arg)
    {
        if (Core.Ds) { RunServer(kind, player, arg); return; }
        var mine = player == 0 || player == Me;
        var s = Slender.Local;
        var near = s != null && s.A ? 1 - Mathf.Clamp01(Vector3.Distance(LocalPlayer.Transform.position, s.Pos) / 150f) : 0.5f;
        switch (kind)
        {
            case Cryptids.Fx.Vanish:
                if (Dread.SeenFor > 0.3f || Dread.LookTime > 0.5f) { Dread.Burst(0.75f); Audio.Play(Audio.Thump, 0.5f); }
                break;
            case Cryptids.Fx.Sting:
                if (mine) { Dread.Burst(1f); Audio.Play(Audio.Sting, 1f); }
                break;
            case Cryptids.Fx.Roar:
                Audio.Play(Audio.Scream, 0.2f + 0.8f * near, Audio.Toward(s));
                Dread.Burst(0.6f * near);
                if (near > 0.75f) LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.5f);
                break;
            case Cryptids.Fx.GazeStart:
                Dread.Gaze(arg);
                Audio.Play(Audio.Tilt, 0.3f + 0.7f * near, Audio.Toward(s));
                break;
            case Cryptids.Fx.GazeHit:
                Dread.GazeHit(arg);
                break;
            case Cryptids.Fx.Grab:
                if (mine) Dread.Grabbed(arg % 100, 6, arg >= 100 ? 1 : 0);
                break;
            case Cryptids.Fx.Release:
                if (mine) Dread.Released();
                break;
            case Cryptids.Fx.Flash:
                Dread.Flash(arg);
                break;
            case Cryptids.Fx.HeadPop:
            {
                var v = Find<VailActor>(player) ?? Brain.LocalVictim(player);
                Carry.PopHead(v);
                Audio.Play(Audio.Thump, 1f);
                Audio.Play(Audio.Sting, 0.8f * near + 0.2f);
                Dread.Burst(0.9f);
                if (v && Vector3.Distance(LocalPlayer.Transform.position, v.transform.position) < 12) LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.6f);
                break;
            }
            case Cryptids.Fx.Hurt:
                if (near > 0.85f) Dread.Burst(Mathf.Min(0.5f, arg));
                break;
            case Cryptids.Fx.Shrug:
                Audio.Play(Audio.Thump, 0.25f + 0.35f * near, Audio.Toward(s));
                if (near > 0.85f) Dread.Burst(0.2f);
                break;
            case Cryptids.Fx.Rage:
                Audio.Play(Audio.Scream, 0.3f + 0.7f * near, Audio.Toward(s));
                Audio.Play(Audio.Horror, 0.4f + 0.6f * near);
                Dread.Burst(1.4f * near + 0.2f);
                LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.3f + near);
                break;
            case Cryptids.Fx.Morph:
                Audio.Play(Audio.Thump, 0.4f + 0.6f * near, Audio.Toward(s));
                Dread.Burst(0.9f * near);
                break;
            case Cryptids.Fx.Split:
                if (s != null && s.A) Clones.Orb(s.Pos + Vector3.up * 10);
                Dread.Burst(0.8f);
                Audio.Play(Audio.Horror, 0.4f + 0.6f * near);
                break;
            case Cryptids.Fx.Copy:
                Clones.Add((int)arg, player);
                break;
            case Cryptids.Fx.SplitSync:
                if (Client && !Clones.HasOrb && s != null && s.A) Clones.Orb(s.Pos + Vector3.up * 10);
                break;
            case Cryptids.Fx.CopyDie:
                Clones.Die((int)arg);
                break;
            case Cryptids.Fx.Merge:
                Clones.EndOrb();
                Dread.Burst(1f);
                Audio.Play(Audio.Sting, 0.8f, Audio.Toward(s));
                break;
            case Cryptids.Fx.Hush:
                Dread.Hush(arg);
                break;
            case Cryptids.Fx.Jump:
                if (mine) Dread.Jumpscare(arg > 0.5f);
                break;
            case Cryptids.Fx.Trophy:
                if (s != null && s.A) SlenderHead.Drop(s.Pos);
                break;
            case Cryptids.Fx.Death:
                if (s != null && s.A) { Lightning.Strike(s.Pos); s.Crumble(); }
                Audio.Play(Audio.Scream, 0.3f + 0.7f * near, Audio.Toward(s));
                Dread.Burst(1.3f * near);
                break;
            case Cryptids.Fx.Strike:
                if (!mine || !LocalPlayer.Vitals || Dread.Down) break;
                Dread.Hurt(arg);
                LocalPlayer.CameraShakeRadius(LocalPlayer.Transform.position, 5, 0.7f);
                Audio.Play(Audio.Thump, 0.9f);
                Dread.Burst(0.5f);
                break;
            case Cryptids.Fx.Thump:
                if (near > 0.6f) Audio.Play(Audio.Thump, near);
                break;
            case Cryptids.Fx.Downfall:
                if (s != null) { s.Fall = (byte)arg; if (arg >= 1) Audio.Play(Audio.Horror, 0.3f + 0.7f * near); }
                break;
            case Cryptids.Fx.Knock:
                // arg: damage * 1000 + heading of the shove in degrees.
                if (mine) { var dmg = (int)(arg / 1000); Fling.Knock(arg - dmg * 1000, 4, dmg); }
                break;
            case Cryptids.Fx.Throw:
            {
                // arg: where the tree stands, relative to the thrown player, in tenths of a metre.
                if (!mine || !LocalPlayer.Transform) break;
                Dread.Released();
                var a = (int)arg;
                var at = LocalPlayer.Transform.position + new Vector3(a / 1000 - 250, 0, a % 1000 - 250) * 0.1f;
                if (Trees.Find(at, 3) is { } tr) at = tr.position;
                Fling.Throw(at, 20);
                break;
            }
            case Cryptids.Fx.Fell:
                Trees.Fell(Trees.Unpack(player), arg);
                break;
            case Cryptids.Fx.Ring:
                Trees.Ring(Trees.Unpack(player), arg, 10);
                Dread.Burst(0.8f * near);
                break;
            case Cryptids.Fx.RingFall:
                Trees.EndRing(true, Trees.Unpack(player));
                break;
        }
    }

    // A dedicated server has no player, screen or sound: it only keeps what changes the world and the actor.
    static void RunServer(Fx kind, ulong player, float arg)
    {
        var s = Slender.Local;
        switch (kind)
        {
            case Cryptids.Fx.Death:
                if (s != null && s.A) s.Crumble();
                break;
            case Cryptids.Fx.Downfall:
                if (s != null) s.Fall = (byte)arg;
                break;
            case Cryptids.Fx.CopyDie:
                Clones.Die((int)arg);
                break;
            case Cryptids.Fx.Merge:
                Clones.EndOrb();
                break;
            case Cryptids.Fx.Fell:
                Trees.Fell(Trees.Unpack(player), arg);
                break;
            case Cryptids.Fx.Ring:
                Trees.Ring(Trees.Unpack(player), arg, 10);
                break;
            case Cryptids.Fx.RingFall:
                Trees.EndRing(true, Trees.Unpack(player));
                break;
        }
    }

    public static void SendCarry(ulong victim)
    {
        if (!Online || Client) return;
        var p = Event.NewPacket(12, GlobalTargets.Others);
        p.Packet.WriteByte(CarryMsg);
        p.Packet.WriteULong(victim);
        Event.Send(p);
    }

    public static void SendHang(ulong victim, Vector3 anchor, Vector3 tie)
    {
        if (!Online || Client || victim == 0) return;
        var p = Event.NewPacket(36, GlobalTargets.Others);
        p.Packet.WriteByte(HangMsg);
        p.Packet.WriteULong(victim);
        WriteV(p.Packet, anchor);
        WriteV(p.Packet, tie);
        Event.Send(p);
    }

    public static void PlayVoice(VailActor a, string path)
    {
        if (a && a.GetComponentInChildren<FMOD.FMOD_AnimationEventHandler>() is { } h) h.playFMODEvent(path);
    }

    public static void SendVoice(VailActor a, string path)
    {
        if (!Online || Client || IdOf(a) is not (var id and > 0)) return;
        var p = Event.NewPacket(16 + path.Length * 2, GlobalTargets.Others);
        p.Packet.WriteByte(VoiceMsg);
        p.Packet.WriteULong(id);
        p.Packet.WriteString(path);
        Event.Send(p);
    }

    // Only what fits: a full pouch just takes nothing instead of flashing "can't carry" lines.
    static void AddCapped(int item, int count)
    {
        if (Core.Ds) return;
        var inv = LocalPlayer.Inventory;
        if (!inv) return;
        var n = Mathf.Min(count, inv.GetMaxAmountOf(item) - inv.AmountOf(item, true, false));
        if (n > 0) inv.AddItem(item, n, true, false, null);
    }

    public static void GiveTo(ulong player, int item, int count)
    {
        if (player == 0 || player == Me || !Online) { AddCapped(item, count); return; }
        var p = Event.NewPacket(24, GlobalTargets.Others);
        p.Packet.WriteByte(Give);
        p.Packet.WriteULong(player);
        p.Packet.WriteInt(item);
        p.Packet.WriteInt(count);
        Event.Send(p);
    }

    public static void Ask(Req req)
    {
        if (!Client) { Handle(req, Me); return; }
        var p = Event.NewPacket(4, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(Request);
        p.Packet.WriteByte((byte)req);
        Event.Send(p);
    }

    public static void SendDown(bool on)
    {
        if (!Client) return;
        var p = Event.NewPacket(4, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(Seeing);
        p.Packet.WriteByte((byte)(on ? 3 : 2));
        Event.Send(p);
    }

    public static void SendSeeing(bool on)
    {
        if (!Client) return;
        var p = Event.NewPacket(4, GlobalTargets.OnlyServer);
        p.Packet.WriteByte(Seeing);
        p.Packet.WriteByte((byte)(on ? 1 : 0));
        Event.Send(p);
    }

    static void Handle(Req req, ulong player)
    {
        switch (req)
        {
            case Req.Note: Brain.Wake(player); break;
            case Req.Loot: Brain.Loot(player); break;
            case Req.Free: Brain.BreakFree(player); BfBrain.BreakFree(player); break;
            case Req.Knock: Brain.Knock(); break;
        }
    }

    public override void Read(UdpPacket packet, BoltConnection from)
    {
        if (!Core.InGame) return;
        switch (packet.ReadByte())
        {
            case Snapshot when Client:
            {
                _stage = (Stage)packet.ReadByte();
                _heard = true;
                Slender.NetId = packet.ReadULong();
                ClientFlags = packet.ReadByte();
                ClientWounds = packet.ReadByte();
                Slender.ClientTick();
                break;
            }
            case Effect when Client:
            {
                var kind = (Fx)packet.ReadByte();
                var player = packet.ReadULong();
                Run(kind, player, packet.ReadFloat());
                break;
            }
            case CarryMsg when Client:
                _pendingCarry = packet.ReadULong();
                _pendingUntil = Time.time + 3;
                // Zero: the body left his hand.
                if (_pendingCarry == 0) Slender.Local?.Release();
                break;
            case HangMsg when Client:
            {
                var v = Find<VailActor>(packet.ReadULong());
                var anchor = ReadV(packet);
                var tie = ReadV(packet);
                Slender.Local?.Release();
                if (v) Hangings.Apply(v, anchor, tie);
                break;
            }
            case VoiceMsg when Client:
            {
                var a = Find<VailActor>(packet.ReadULong());
                PlayVoice(a, packet.ReadString());
                break;
            }
            case Give:
            {
                var to = packet.ReadULong();
                var item = packet.ReadInt();
                var count = packet.ReadInt();
                if (to == Me && LocalPlayer.Inventory) AddCapped(item, count);
                break;
            }
            case Request when !Client:
            {
                var req = (Req)packet.ReadByte();
                if (PlayerOf(from) is var player and > 0) Handle(req, player);
                break;
            }
            case Seeing when !Client:
            {
                var v = packet.ReadByte();
                if (PlayerOf(from) is var player and > 0)
                {
                    if (v >= 2) Brain.SetDown(player, v == 3);
                    else Brain.SetSeeing(player, v != 0);
                }
                break;
            }
        }
    }

    public static ulong PlayerOf(BoltConnection c)
    {
        if (c == null) return 0;
        foreach (var p in PlayerTracker.Instance.AllPlayers)
            if (p && p.GetComponent<BoltEntity>() is { } e && e.isAttached && (e.source?.ConnectionId == c.ConnectionId || e.controller?.ConnectionId == c.ConnectionId)) return e.networkId.PackedValue;
        return 0;
    }

    static void WriteV(UdpPacket w, Vector3 v)
    {
        w.WriteFloat(v.x);
        w.WriteFloat(v.y);
        w.WriteFloat(v.z);
    }

    static Vector3 ReadV(UdpPacket r) => new(r.ReadFloat(), r.ReadFloat(), r.ReadFloat());
}
