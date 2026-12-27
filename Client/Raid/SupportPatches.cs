using System;
using System.Reflection;
using Diz.LanguageExtensions;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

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

/// <summary>"Have her search it" on a body's menu (not her own), "Have her take it" on something lying on the ground.</summary>
public class SupportSearchBodyPatch : ModulePatch
{
    private static bool _sawBodyOnHer;

    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(LootItem) });

    [PatchPostfix]
    public static void Postfix(GamePlayerOwner owner, LootItem lootItem, ref AvailableInteractionState __result)
    {
        try
        {
            if (__result == null || !Along.Active || lootItem == null || owner?.Player == null)
            {
                return;
            }

            if (!(lootItem is Corpse body))
            {
                // Something lying on the ground: she can pick it up
                var why = Support.PickUpRefusal(lootItem);
                if (why == "no")
                {
                    return;
                }

                __result.Actions.Add(new InteractionAction
                {
                    Name = why == null ? $"Have {Along.Name} take it" : $"Have {Along.Name} take it ({why})",
                    Disabled = why != null,
                    Action = () => Support.PickUp(lootItem),
                });
                return;
            }

            if (Along.IsHerBody(body))
            {
                return;
            }

            // A body left on the object her living bot now wears (see Along.NoOldBody): not loot
            if (Along.IsHer(body.GetComponent<Player>()))
            {
                __result = null;
                if (!_sawBodyOnHer)
                {
                    _sawBodyOnHer = true;
                    CompanionsPlugin.Log.LogWarning("Rhea in raid: you looked at her and the game saw a body; its menu is left out.");
                }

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

/// <summary>
/// Her gear, open to the player: the game hides what is inside a live player's gear from everyone else, and treats
/// the containers of anyone else as still to be searched. For her, nothing is hidden and everything is searched.
/// </summary>
public class SupportHerGearSearchedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(SearchController), nameof(SearchController.TryFindChangedContainer));

    [PatchPrefix]
    public static bool Prefix(ItemAddress address, ref ItemInfo changedContainer, ref bool __result)
    {
        if (!Along.Active || !Support.IsHers(address))
        {
            return true;
        }

        changedContainer = null;
        __result = false;
        return false;
    }
}

/// <summary>Everything in her gear is known to the player, as their own is.</summary>
public class SupportHerGearKnownPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ActiveSearchController), nameof(ActiveSearchController.IsItemKnown));

    [PatchPostfix]
    public static void Postfix(Item item, ItemAddress itemAddress, ref bool __result)
    {
        if (!__result && Along.Active && Support.IsHers(itemAddress ?? item?.Parent))
        {
            __result = true;
        }
    }
}

/// <summary>Every container in her gear counts as searched.</summary>
public class SupportHerContainersSearchedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PlayerSearchController), nameof(PlayerSearchController.IsSearched));

    [PatchPostfix]
    public static void Postfix(SearchableItem item, ref bool __result)
    {
        if (!__result && Along.Active && Support.IsHers(item?.Parent))
        {
            __result = true;
        }
    }
}

/// <summary>Nothing in her gear is "unexamined" to the player: she would tell them what it is.</summary>
public class SupportHerGearExaminedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(InventoryController), nameof(InventoryController.Examined), new[] { typeof(Item) });

    [PatchPostfix]
    public static void Postfix(Item item, ref bool __result)
    {
        if (!__result && Along.Active && Support.IsHers(item?.Parent))
        {
            __result = true;
        }
    }
}
