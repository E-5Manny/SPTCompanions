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

/// <summary>
/// The menu of whatever the player looks at: "Patch her up" first on her own body, "Have her search it" on another's and
/// on a container, "Have her take it" on something lying on the ground. On the game's one way in for all of them: its
/// menus for each kind are copied into that on 5.0, so a patch on those never runs.
/// </summary>
public class SupportMenusPatch : ModulePatch
{
    private static bool _sawBodyOnHer;

    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions), new[] { typeof(GamePlayerOwner), typeof(IInteractive) });

    [PatchPostfix]
    public static void Postfix(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result)
    {
        try
        {
            if (!Along.Active || interactive == null || owner?.Player == null || !Along.IsMain(owner.Player))
            {
                return;
            }

            if (interactive.As<Corpse>() is { } body)
            {
                Body(owner.Player, body, ref __result);
            }
            else if (__result != null && interactive.As<LootItem>() is { } loose)
            {
                // Something lying on the ground: she can pick it up
                var why = Support.PickUpRefusal(loose);
                if (why != "no")
                {
                    Add(__result, $"Have {Along.Name} take it", why, () => Support.PickUp(loose));
                }
            }
            else if (__result != null && interactive.As<LootableContainer>() is { } container)
            {
                Add(__result, $"Have {Along.Name} search it", Support.SearchRefusal(container, null), () => Support.Search(container, null));
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: the menu of what you look at: {ex.Message}");
        }
    }

    private static void Body(Player player, Corpse body, ref AvailableInteractionState state)
    {
        if (Along.IsHerBody(body))
        {
            var kit = Along.FindKit(player);
            state ??= new AvailableInteractionState();
            Add(state, $"Patch {Along.Name} up", kit == null ? "you need a med kit" : null, () => Along.PatchUp(player), first: true);
            return;
        }

        // A body left on the object her living bot now wears (see Along.NoOldBody): not loot
        if (Along.IsHer(body.GetComponent<Player>()))
        {
            state = null;
            if (!_sawBodyOnHer)
            {
                _sawBodyOnHer = true;
                CompanionsPlugin.Log.LogWarning("Rhea in raid: you looked at her and the game saw a body; its menu is left out.");
            }

            return;
        }

        var refusal = Support.SearchRefusal(null, body);
        if (state != null && refusal != "no")
        {
            Add(state, $"Have {Along.Name} search it", refusal, () => Support.Search(null, body));
        }
    }

    private static void Add(AvailableInteractionState state, string name, string refusal, Action action, bool first = false)
    {
        state.Actions ??= new Il2CppSystem.Collections.Generic.List<InteractionAction>();
        var entry = new InteractionAction { Name = refusal == null ? name : $"{name} ({refusal})", Disabled = refusal != null, Action = action };
        if (first)
        {
            state.Actions.Insert(0, entry);
            state.InitSelected();
        }
        else
        {
            state.Actions.Add(entry);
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
