using System.Collections;
using HarmonyLib;
using RedLoader;
using RedLoader.Utils;
using Sons.Ai.Vail;
using SonsSdk;
using SonsSdk.Networking;
using TheForest.Utils;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Cryptids;

public enum Stage : byte { Dormant, Stalking, Hunting, Defeated }

public class Data
{
    public int Version = 1;
    public Stage Stage;
    public int Defeats;
    public float ReturnHour;
    public float Dread;
    public int ActorUid;
    public float BossHp, BossMax;
    public int Phase;
    public byte Wounds;
    public List<int> CopyUids = new();
    // Where his day tree stands, so a reload puts it back in the same place.
    public bool HasTree;
    public float TreeX, TreeY, TreeZ;
    // The Bigfoot: asleep in his lair tree, fighting, or beaten (back in his tree some days later).
    public BfStage BfStage;
    public float BfReturnHour;
    public int BfDefeats;
    // His hidden body, so a save made mid-fight does not leave it behind as a plain cannibal.
    public int BfUid;
}

public static class Core
{
    public static Data D = new();
    public static bool InGame;
    public static bool Host => !Net.Client;
    // A dedicated server: no player, no camera, no screen, no sound. It runs the cryptids for the players.
    public static bool Ds => LoaderEnvironment.IsDedicatedServer;
    // Set when a world has started (the server has no player to wait for).
    public static bool Started;
    // The local player's body: none on a server (its hidden player is no one).
    public static Transform Self => Ds ? null : LocalPlayer.Transform;
    public static readonly HashSet<IntPtr> Held = new();
    public static readonly List<(ulong id, Transform t)> Players = new();
    static HarmonyLib.Harmony _h;
    static RedLoader.LemonAction _upd, _late;
    static RedLoader.LemonAction<ESonsScene> _scene;
    static float _nextPlayers;
    static readonly HashSet<string> Seen = new();

    public static void Boot()
    {
        if (AppDomain.CurrentDomain.GetData("cryptids.stop") is Action old) try { old(); } catch (Exception e) { RLog.Error(e); }
        _h = new HarmonyLib.Harmony("cryptids");
        _h.PatchAll(typeof(Core).Assembly);
        Packets.Register(Net.Event);
        Packets.Register(BfNet.Event);
        _upd = () => Safe(Tick);
        _late = () => Safe(Late);
        // Title or a loading screen (dying and loading another save goes straight there): drop everything.
        _scene = s => { if (s != ESonsScene.Game) { Started = false; Leave(); D = new Data(); } };
        GlobalEvents.OnUpdate.Subscribe(_upd);
        GlobalEvents.OnLateUpdate.Subscribe(_late);
        SdkEvents.OnSonsSceneInitialized.Subscribe(_scene);
        AppDomain.CurrentDomain.SetData("cryptids.stop", (Action)Stop);
    }

    static void Stop()
    {
        if (Host && Slender.Local is { A: var a } && a && !a.IsDead()) VailActorManager.RemoveActor(a);
        if (Host && Bigfoot.Local is { A: var bf } && bf && !bf.IsDead()) VailActorManager.RemoveActor(bf);
        Leave();
        GlobalEvents.OnUpdate.Unsubscribe(_upd);
        GlobalEvents.OnLateUpdate.Unsubscribe(_late);
        SdkEvents.OnSonsSceneInitialized.Unsubscribe(_scene);
        Packets.Unregister(Net.Event);
        Packets.Unregister(BfNet.Event);
        _h?.UnpatchSelf();
    }

    public static void Log(object o) => RLog.Msg("[Cryptids] " + o);

    public static void Err(Exception e)
    {
        if (Seen.Add(e.Message)) RLog.Error("[Cryptids] " + e);
    }

    static void Safe(Action a)
    {
        try { a(); }
        catch (Exception e) { Err(e); }
    }

    public static void Load(Data d)
    {
        if (Net.Client || d == null) return;
        D = d;
        Log($"save loaded: defeats={d.Defeats} scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}");
    }

    static void Enter()
    {
        InGame = true;
        RefreshPlayers();
        // (A server has no one to frighten and nothing to show: the note, the dread and the sounds are each player's own.)
        if (!Ds)
        {
            Audio.Init();
            Dread.Create();
            Note.Create();
        }
        if (Host) Brain.Begin();
        else Net.Hello();
    }

    // A server has no player to wait for, but the world it starts with has no ground for a while yet: what it puts back
    // would fall through. (Asked twice a second, only until it is there.)
    static float _groundAt;
    static bool GroundReady()
    {
        if (Time.time < _groundAt) return false;
        _groundAt = Time.time + 0.5f;
        return Terrain.activeTerrain && Physics.Raycast(new Vector3(0, 1000, 0), Vector3.down, 2000, ~0, QueryTriggerInteraction.Ignore);
    }

    static void Leave()
    {
        if (!InGame) return;
        InGame = false;
        Brain.End();
        Slender.Drop();
        Slender.Sweep(true);
        Hangings.Clear();
        Clones.EndOrb();
        Note.Destroy();
        Dread.Destroy();
        BfBrain.Clear();
        Bigfoot.Drop();
        Ragdolls.Clear();
        Cloak.Sweep(true);
        BfLair.Clear();
        Boulders.Clear();
        BfNet.Clear();
        Trees.Clear();
        Fling.Clear();
        Audio.StopAll();
        Net.Clear();
        Held.Clear();
    }

    static void Tick()
    {
        if (!InGame)
        {
            if (Ds ? Started && GroundReady() : LocalPlayer.IsInWorld && LocalPlayer.Transform) Enter();
            return;
        }
        if (Ds)
        {
            if (Time.time >= _nextPlayers) RefreshPlayers();
            Net.Tick();
            BfNet.Tick();
            Cloak.Sweep();
            Brain.Tick();
            BfBrain.Tick();
            Hangings.Tick();
            return;
        }
        if (!LocalPlayer.Transform || !LocalPlayer.IsInWorld) { Dread.Silence(); return; }
        if (Time.time >= _nextPlayers) RefreshPlayers();
        Net.Tick();
        BfNet.Tick();
        Cloak.Sweep();
        if (Host) { Brain.Tick(); BfBrain.Tick(); }
        else Slender.ClientTick();
        BfLair.Tick();
        Dread.Tick();
        Note.Tick();
        Hangings.Tick();
        SlenderHead.Tick();
    }

    static void Late()
    {
        if (!InGame) return;
        if (Net.Client) { BfNet.Catch(); Slender.Catch(); }
        Slender.Local?.Late();
        Bigfoot.Local?.Late();
        Clones.Late();
    }

    static void RefreshPlayers()
    {
        _nextPlayers = Time.time + 0.25f;
        Players.Clear();
        var me = Self;
        if (me) Players.Add((Net.Me, me));
        if (!Net.Online || !PlayerTracker.Instance) return;
        foreach (var p in PlayerTracker.Instance.AllPlayers)
            if (p && (!me || p.transform.Pointer != me.Pointer) && Net.IdOf(p.transform) is var pid && pid != 0) Players.Add((pid, p.transform));
    }

    public static Transform PlayerById(ulong id)
    {
        foreach (var p in Players) if (p.id == id && p.t) return p.t;
        return null;
    }

    public static (ulong id, Transform t) Nearest(Vector3 at, out float dist)
    {
        (ulong, Transform) best = default;
        dist = float.MaxValue;
        foreach (var p in Players)
        {
            if (!p.t) continue;
            var d = Vector3.Distance(p.t.position, at);
            if (d < dist) { dist = d; best = p; }
        }
        return best;
    }

    public static float Hour => VailWorldSimulation.Instance() is { } s ? s.TimeInHours : 0;
    public static bool Night => Hour % 24 is < 5.5f or > 20.5f;

    // A body he is done with goes back to the world's normal care, so dead ones can be cleared away again.
    public static void Relax(VailActor a)
    {
        if (!a) return;
        Held.Remove(a.Pointer);
        if (a.GetWorldSimActor() is { } ws) ws._alwaysRelevant = false;
    }

    public static void Freeze(VailActor a)
    {
        Held.Add(a.Pointer);
        a.InterruptCurrentAction(InterruptReason.Unknown);
        a.ClearActiveAction();
        a.SetCurrentState(State.World, false);
        if (a.GetWorldSimActor() is { } ws) ws._alwaysRelevant = true;
        a.GetAnimator().SetFloat("Speed", 0);
    }

    public static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

    public static float TerrainY(Vector3 p) => Terrain.activeTerrain is { } t ? t.SampleHeight(p) + t.transform.position.y : p.y;

    // Swimming, wading deep or out at sea: he never follows into water.
    public static bool InWater(Vector3 p) => Sons.Physics.WaterUtilities.WorldPositionDepthInWater(p + Vector3.up * 0.3f, false) > 0.5f;

    public static bool Underground(Vector3 p) => p.y < TerrainY(p) - 2.5f;

    public static bool Ground(Vector3 p, out Vector3 g)
    {
        g = p;
        var hits = Physics.RaycastAll(p + Vector3.up * 40, Vector3.down, 80, ~0, QueryTriggerInteraction.Ignore);
        var best = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.distance >= best || h.collider.GetComponentInParent<VailActor>() || IsPlayer(h.collider.transform)) continue;
            best = h.distance;
            g = h.point;
        }
        return best < float.MaxValue && g.y > 1.5f && Mathf.Abs(g.y - TerrainY(g)) < 3f;
    }

    // Ground right under a point, for places with a roof (caves): never jumps up to the terrain above.
    public static bool GroundNear(Vector3 p, out Vector3 g)
    {
        g = p;
        var hits = Physics.RaycastAll(p + Vector3.up * 1.5f, Vector3.down, 8, ~0, QueryTriggerInteraction.Ignore);
        var best = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.distance >= best || h.collider.GetComponentInParent<VailActor>() || IsPlayer(h.collider.transform)) continue;
            best = h.distance;
            g = h.point;
        }
        return best < float.MaxValue;
    }

    public static bool IsPlayer(Transform t)
    {
        foreach (var p in Players) if (p.t && t.IsChildOf(p.t)) return true;
        return false;
    }

    public static bool Clear(Vector3 g, float r = 0.32f) => !Physics.CheckCapsule(g + Vector3.up * 0.95f, g + Vector3.up * 2.7f, r, ~0, QueryTriggerInteraction.Ignore);

    public static bool Sight(Vector3 eye, Vector3 at, Transform target = null)
    {
        if (!Physics.Linecast(eye, at, out var hit, ~0, QueryTriggerInteraction.Ignore)) return true;
        if (hit.distance > Vector3.Distance(eye, at) - 0.4f || target && hit.collider.transform.IsChildOf(target)) return true;
        return hit.collider.GetComponentInParent<VailActor>() is { } a && Slender.Local != null && a.Pointer == Slender.Local.Ptr;
    }

    static bool Mine(Transform p) => Self is { } me && me && p.Pointer == me.Pointer && LocalPlayer.MainCamTr;

    public static Vector3 Eye(Transform p) => Mine(p) ? LocalPlayer.MainCamTr.position : p.position + Vector3.up * 1.65f;

    public static Vector3 Facing(Transform p) => Flat(Mine(p) ? LocalPlayer.MainCamTr.forward : p.forward).normalized;

    // Where the one at the console stands (on a server: the first player), for the debug commands.
    public static Vector3 Here => Self is { } me && me ? me.position : Players.Count > 0 && Players[0].t ? Players[0].t.position : Vector3.zero;

    // A spot dmin..dmax away from the player, out of their view, standing room, with a clear line to their eyes.
    public static bool Spot(Transform p, float dmin, float dmax, float minAngle, out Vector3 at, bool needSight = true)
    {
        var eye = Eye(p);
        var fwd = Facing(p);
        for (var i = 0; i < 30; i++)
        {
            var yaw = Random.Range(minAngle, 180f) * (Random.value < 0.5f ? -1 : 1);
            var dir = Quaternion.Euler(0, yaw, 0) * fwd;
            if (!Ground(p.position + dir * Random.Range(dmin, dmax), out at) || !Clear(at)) continue;
            if (needSight && !Sight(eye, at + Vector3.up * 2.1f)) continue;
            return true;
        }
        at = default;
        return false;
    }

    public static IEnumerator Coro(IEnumerator root, Func<bool> alive, Action onError = null)
    {
        var st = new Stack<IEnumerator>();
        st.Push(root);
        while (st.Count > 0 && alive())
        {
            object cur;
            try
            {
                if (!st.Peek().MoveNext()) { st.Pop(); continue; }
                cur = st.Peek().Current;
            }
            catch (Exception e)
            {
                Err(e);
                if (onError != null) try { onError(); } catch (Exception e2) { Err(e2); }
                yield break;
            }
            if (cur is IEnumerator sub) { st.Push(sub); continue; }
            yield return cur;
        }
    }
}
