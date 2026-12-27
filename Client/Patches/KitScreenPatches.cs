using System;
using System.Reflection;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using SPTCompanions.Client.UI;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// Tells <see cref="KitScreen"/> when the game's equipment screen closes, and whether it closed for
/// good or only to let another screen (the presets) in front of it. Enabled the first time the kit
/// screen is opened.
/// </summary>
public class KitScreenClosePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutMannequinEquipmentScreen.HideoutMannequinEquipmentScreenController),
        nameof(HideoutMannequinEquipmentScreen.HideoutMannequinEquipmentScreenController.CloseAction));

    [PatchPostfix]
    public static void Postfix(HideoutMannequinEquipmentScreen.HideoutMannequinEquipmentScreenController __instance, bool __0)
    {
        try
        {
            KitScreen.OnClosed(__instance, movingOn: __0);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Kit screen close: {ex}");
        }
    }
}

/// <summary>
/// Lets <see cref="KitScreen"/> put a name on the equipment screen's tab once the game has labelled
/// it "MANNEQUIN 1". Enabled the first time the kit screen is opened.
/// </summary>
public class KitScreenTabsPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutMannequinEquipmentScreen), nameof(HideoutMannequinEquipmentScreen.UpdateTabGroup));

    [PatchPostfix]
    public static void Postfix(HideoutMannequinEquipmentScreen __instance)
    {
        try
        {
            KitScreen.OnTabs(__instance);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Kit screen tabs: {ex}");
        }
    }
}
