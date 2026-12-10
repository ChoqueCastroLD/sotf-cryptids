using SonsSdk;
using SonsSdk.Attributes;
using TheForest.Utils;
using UnityEngine;

namespace Cryptids;

public class CryptidsMod : SonsMod, ICustomSaveable<Data>, IOnBeforeLoadSaveReceiver
{
    public string Name => "CryptidsOfTheForest";
    public bool IncludeInPlayerSave => false;
    public Data Save() => Core.D;
    public void Load(Data data) => Core.Load(data);
    public void OnBeforeLoadSave()
    {
        Setup();
        NoteItem.Register();
        SlenderHead.Register();
    }

    bool _setup;

    protected override void OnSdkInitialized() => Setup();

    // (A dedicated server never calls OnSdkInitialized: it sets up here, and runs the cryptids once its ground is in.)
    protected override void OnGameStart()
    {
        Setup();
        Core.Started = true;
    }

    void Setup()
    {
        if (_setup) return;
        _setup = true;
        SonsSaveTools.Register(this);
        NoteItem.Register();
        SlenderHead.Register();
        Core.Boot();
        // (A server plays no sound: nothing to synthesise.)
        if (!Core.Ds) Audio.Prepare();
    }

    // One command per action, no arguments: cryptids_slender_spawn, cryptids_slender_reset, ...
    static void Run(string a)
    {
        if (a == "note_location")
        {
            if (!Core.Self) return;
            LocalPlayer.Transform.position = Note.Tree + Vector3.up * 0.5f + new Vector3(0.8f, 0, 3.5f);
            return;
        }
        if (a != "status")
        {
            if (!Core.Host) { Core.Log("only the host can do that"); return; }
            Brain.Debug(a);
        }
        Core.Log(Core.Host ? Brain.Status() : $"client stage={Net.Stage} {Slender.Local?.Describe() ?? "no slender"}");
    }

    [DebugCommand("cryptids_slender_spawn")] static void CSpawn(string _) => Run("spawn");
    [DebugCommand("cryptids_slender_reset")] static void CReset(string _) => Run("reset");
    [DebugCommand("cryptids_slender_status")] static void CStatus(string _) => Run("status");
    [DebugCommand("cryptids_slender_wake")] static void CWake(string _) => Run("wake");
    [DebugCommand("cryptids_slender_manifest")] static void CManifest(string _) => Run("manifest");
    [DebugCommand("cryptids_slender_kidnap")] static void CKidnap(string _) => Run("kidnap");
    [DebugCommand("cryptids_slender_stalk")] static void CStalk(string _) => Run("stalk");
    [DebugCommand("cryptids_slender_hunt")] static void CHunt(string _) => Run("hunt");
    [DebugCommand("cryptids_slender_phase")] static void CPhase(string _) => Run("phase");
    [DebugCommand("cryptids_slender_wound")] static void CWound(string _) => Run("wound");
    [DebugCommand("cryptids_slender_low")] static void CLow(string _) => Run("low");
    [DebugCommand("cryptids_slender_kill")] static void CKill(string _) => Run("kill");
    [DebugCommand("cryptids_slender_split")] static void CSplit(string _) => Run("split");
    [DebugCommand("cryptids_slender_screamer")] static void CScreamer(string _) => Run("screamer");
    [DebugCommand("cryptids_slender_pattern")] static void CPattern(string _) => Run("pattern");
    [DebugCommand("cryptids_slender_grab")] static void CGrab(string _) => Run("grab");
    [DebugCommand("cryptids_slender_beast")] static void CBeast(string _) => Run("beast");
    [DebugCommand("cryptids_slender_fell")] static void CFell(string _) => Run("fell");
    [DebugCommand("cryptids_slender_charge")] static void CCharge(string _) => Run("charge");
    [DebugCommand("cryptids_slender_shield")] static void CShield(string _) => Run("shield");
    [DebugCommand("cryptids_slender_throw")] static void CThrow(string _) => Run("throw");
    // The Bigfoot: cryptids_bigfoot_spawn, cryptids_bigfoot_chop, cryptids_bigfoot_stalk, ...
    static void RunBf(string a)
    {
        if (a == "lair_location")
        {
            if (!Core.Self) return;
            var at = BfLair.Pos;
            var p = at + new Vector3(0, 0, 9);
            p.y = Core.TerrainY(p) + 0.5f;
            LocalPlayer.Transform.position = p;
            return;
        }
        if (a != "status")
        {
            if (!Core.Host) { Core.Log("only the host can do that"); return; }
            BfBrain.Debug(a);
        }
        Core.Log(Core.Host ? BfBrain.Status() : $"client bigfoot stage={BfNet.Stage} {Bigfoot.Local?.Describe() ?? "no bigfoot"}");
    }

    [DebugCommand("cryptids_bigfoot_spawn")] static void BSpawn(string _) => RunBf("spawn");
    [DebugCommand("cryptids_bigfoot_chop")] static void BChop(string _) => RunBf("chop");
    [DebugCommand("cryptids_bigfoot_stalk")] static void BStalk(string _) => RunBf("stalk");
    [DebugCommand("cryptids_bigfoot_barrage")] static void BBarrage(string _) => RunBf("barrage");
    [DebugCommand("cryptids_bigfoot_leap")] static void BLeap(string _) => RunBf("leap");
    [DebugCommand("cryptids_bigfoot_brute")] static void BBrute(string _) => RunBf("brute");
    [DebugCommand("cryptids_bigfoot_shield")] static void BShield(string _) => RunBf("shield");
    [DebugCommand("cryptids_bigfoot_roar")] static void BRoar(string _) => RunBf("roar");
    [DebugCommand("cryptids_bigfoot_low")] static void BLow(string _) => RunBf("low");
    [DebugCommand("cryptids_bigfoot_kill")] static void BKill(string _) => RunBf("kill");
    [DebugCommand("cryptids_bigfoot_reset")] static void BReset(string _) => RunBf("reset");
    [DebugCommand("cryptids_bigfoot_status")] static void BStatus(string _) => RunBf("status");
    [DebugCommand("cryptids_bigfoot_lair_location")] static void BLair(string _) => RunBf("lair_location");

    [DebugCommand("cryptids_slender_note_location")] static void CNoteLocation(string _) => Run("note_location");
}
