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
        // On an error the hit lands as the game would have it.
        try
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
        catch (System.Exception e) { Core.Err(e); return true; }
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
        try
        {
            // (A server holds no blade: the players' own machines report their knocks.)
            if (Core.Ds || !other || UnityEngine.Time.time < _next) return;
            var s = Slender.Local;
            var tree = s?.TreeObject;
            if (!tree || !other.transform.IsChildOf(tree.transform)) return;
            _next = UnityEngine.Time.time + 0.4f;
            Net.Ask(Net.Req.Knock);
        }
        catch (System.Exception e) { Core.Err(e); }
    }
}

// The hidden bodies under the Slender Man and the Bigfoot can never die by the game's own hand (pellets in one frame,
// fire, falls, drain): their lives are kept by Brain and BfBrain, and they only go down through their own deaths there
// (the Slender Man's lets go of the body before killing it; the Bigfoot's only removes it). A dead body would lie on the ground as a corpse anyone could pick up.
static class Bodies
{
    // Only while held: the Slender Man's real death lets go of the body first, then kills it (ForceDeath).
    public static bool Ours(VailActor a) =>
        a && Core.Held.Contains(a.Pointer) && (Slender.Local is { A: var s } && s && s.Pointer == a.Pointer || Bigfoot.Local is { A: var b } && b && b.Pointer == a.Pointer || Brain.IsCopy(a));
}

// A boss never goes limp: no ragdoll for the bodies under the Slender Man, his copies or the Bigfoot (a shotgun blast
// or a knockdown used to throw the body around, and a ragdolled actor counts as dead for good).
[HarmonyPatch(typeof(VailActor), nameof(VailActor.SetRagdoll), typeof(bool))]
static class BodiesNoRagdoll
{
    static bool Prefix(VailActor __instance, bool setValue) => !setValue || !Bodies.Ours(__instance);
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.SetRagdoll), typeof(bool), typeof(Sons.Ragdoll.RagdollManager.RagdollState))]
static class BodiesNoRagdollState
{
    static bool Prefix(VailActor __instance, bool setValue) => !setValue || !Bodies.Ours(__instance);
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.CheckRagdollImpact))]
static class BodiesNoRagdollImpact
{
    static bool Prefix(VailActor __instance) => !Bodies.Ours(__instance);
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.SetDead))]
static class BodiesNeverDie
{
    static bool Prefix(VailActor __instance, bool dead)
    {
        if (!dead || !Bodies.Ours(__instance)) return true;
        __instance.DamageActor(-(__instance.GetMaxHealth() - __instance.GetHealth()), true);
        return false;
    }
}

[HarmonyPatch(typeof(VailActor), nameof(VailActor.DrainHealth))]
static class BodiesNoDrain
{
    static bool Prefix(VailActor __instance) => !Bodies.Ours(__instance);
}
