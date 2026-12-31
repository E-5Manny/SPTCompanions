using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace SPTCompanions.Client.Raid;

/// <summary>"Patch her up" first on her body's menu, greyed when the player carries no med kit.</summary>
public class AlongPatchUpPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(LootItem) });

    [PatchPostfix]
    public static void Postfix(GamePlayerOwner owner, LootItem lootItem, ref AvailableInteractionState __result)
    {
        try
        {
            if (!(lootItem is Corpse body) || !Along.IsHerBody(body) || owner?.Player == null)
            {
                return;
            }

            var player = owner.Player;
            var kit = Along.FindKit(player);
            __result ??= new AvailableInteractionState();
            __result.Actions.Insert(0, new InteractionAction
            {
                Name = kit != null ? $"Patch {Along.Name} up" : $"Patch {Along.Name} up (you need a med kit)",
                Disabled = kit == null || Along.Reviving,
                Action = () => Along.PatchUp(player),
            });
            __result.InitSelected();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: her body's menu: {ex.Message}");
        }
    }
}
