using HarmonyLib;
using Sons.Ai.Vail;

namespace Cryptids;

// The Slender Man and anyone he has taken hold of don't think for themselves.
[HarmonyPatch(typeof(VailActor), nameof(VailActor.ChooseNextAction))]
static class NoThink
{
    static bool Prefix(VailActor __instance, ref bool __result)
    {
        if (!Core.Held.Contains(__instance.Pointer)) return true;
        __result = false;
        return false;
    }
}

// Only the players can hurt him: a mutant or an animal that wanders into the fight bounces off.
// Anything without a creature behind it (players, their traps, fire, explosions) still lands.
[HarmonyPatch(typeof(VailActor), nameof(VailActor.ServerProcessImpact))]
static class OnlyPlayersHurt
{
    static bool Prefix(VailActor __instance, MonoBehaviourStimuli sourceStimuli, bool fromPlayer, bool fromPlayerTrap, ref float damage)
    {
        if (!Core.Held.Contains(__instance.Pointer)) return true;
        // The Bigfoot only answers to the players: his own falling trees and thrown rocks don't hurt him.
        if (!fromPlayer && !fromPlayerTrap && Bigfoot.Local != null && Bigfoot.Local.Ptr == __instance.Pointer) return false;
        if (!fromPlayer && !fromPlayerTrap)
        {
            var by = sourceStimuli ? sourceStimuli.ParentActor : null;
            if (by && !Core.Held.Contains(by.Pointer)) return false;
        }
        if (Brain.Absorb(__instance, damage) || BfBrain.Absorb(__instance, damage)) damage = 0;
        return true;
    }
}

// By day he is a dead gray tree. A blade that strikes it does nothing, but it does not sound like wood:
// a dull, hollow knock that everyone nearby hears.
[HarmonyPatch(typeof(weaponInfo), nameof(weaponInfo.OnTriggerEnter))]
static class TreeKnock
{
    static float _next;

    static void Postfix(UnityEngine.Collider other)
    {
        if (!other || UnityEngine.Time.time < _next) return;
        var s = Slender.Local;
        var tree = s?.TreeObject;
        if (!tree || !other.transform.IsChildOf(tree.transform)) return;
        _next = UnityEngine.Time.time + 0.4f;
        Net.Ask(Net.Req.Knock);
    }
}
