using System;
using System.Reflection;
using Diz.LanguageExtensions;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Her menu: when the player looks at her up close (the game finds a player under the crosshair and keeps it as
/// <see cref="Player.InteractablePlayer"/>, but offers nothing for one), "Heal me" and "Open her bag".
/// </summary>
public class SupportMenuOnHerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GamePlayerOwner), nameof(GamePlayerOwner.InteractionsChangedHandler));

    [PatchPostfix]
    public static void Postfix(GamePlayerOwner __instance)
    {
        try
        {
            var player = __instance?.Player;
            if (!Along.Active || player == null || __instance.AvailableInteractionState.Value != null || player.InteractableObject != null
                || !Along.IsHer(player.InteractablePlayer) || !Along.IsMain(player))
            {
                return;
            }

            var state = Support.MenuOnHer(player);
            if (state != null)
            {
                state.InitSelected();
                __instance.AvailableInteractionState.Value = state;
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: her menu: {ex.Message}");
        }
    }
}

/// <summary>"Have her search it" on a body's menu (not her own).</summary>
public class SupportSearchBodyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(LootItem) });

    [PatchPostfix]
    public static void Postfix(GamePlayerOwner owner, LootItem lootItem, ref AvailableInteractionState __result)
    {
        try
        {
            if (__result == null || !Along.Active || !(lootItem is Corpse body) || Along.IsHerBody(body) || owner?.Player == null)
            {
                return;
            }

            var refusal = Support.SearchRefusal(null, body);
            if (refusal == "no")
            {
                return;
            }

            __result.Actions.Add(new InteractionAction
            {
                Name = refusal == null ? $"Have {Along.Name} search it" : $"Have {Along.Name} search it ({refusal})",
                Disabled = refusal != null,
                Action = () => Support.Search(null, body),
            });
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: a body's menu: {ex.Message}");
        }
    }
}

/// <summary>"Have her search it" on a container's menu, shut or open.</summary>
public class SupportSearchContainerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(LootableContainer) });

    [PatchPostfix]
    public static void Postfix(GamePlayerOwner owner, LootableContainer container, ref AvailableInteractionState __result)
    {
        try
        {
            if (__result == null || !Along.Active || container == null || owner?.Player == null)
            {
                return;
            }

            var refusal = Support.SearchRefusal(container, null);
            __result.Actions ??= new System.Collections.Generic.List<InteractionAction>();
            __result.Actions.Add(new InteractionAction
            {
                Name = refusal == null ? $"Have {Along.Name} search it" : $"Have {Along.Name} search it ({refusal})",
                Disabled = refusal != null,
                Action = () => Support.Search(container, null),
            });
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: a container's menu: {ex.Message}");
        }
    }
}

/// <summary>While her bag is open: the gun in her hands, and what is on it, can't be taken.</summary>
public class SupportHandsGuardPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(ItemController), nameof(ItemController.CheckItemAction), new[] { typeof(Item), typeof(ItemAddress) });

    [PatchPrefix]
    public static bool Prefix(ItemController __instance, Item item, ref Option __result)
    {
        try
        {
            if (!Along.Active || !Support.InHerHands(__instance, item))
            {
                return true;
            }

            __result = new PlayerIsBusyError(item, item);
            return false;
        }
        catch
        {
            return true;
        }
    }
}
