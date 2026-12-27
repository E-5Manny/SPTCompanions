using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using SPTCompanions.Client.World;

namespace SPTCompanions.Client.Patches;

/// <summary>Things of her story laid into a map once its raid has started (the map's scenes are loaded by then).</summary>
public class RaidStartedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), "OnGameStarted");

    [PatchPostfix]
    public static void Postfix(GameWorld __instance)
    {
        try
        {
            if (string.Equals(__instance.LocationId, "woods", StringComparison.OrdinalIgnoreCase))
            {
                BunkerTarp.Place();
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Raid start: {ex}");
        }

        Raid.CampBuffs.RaidStarted(__instance);

#if RHEA_IN_RAID
        try
        {
            Raid.SoftHooks.EnsureHooked();
            Raid.Along.RaidStarted(__instance);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Raid start (Rhea in raid): {ex}");
        }
#endif
    }
}
