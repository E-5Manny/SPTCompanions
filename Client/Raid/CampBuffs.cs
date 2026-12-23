using System;
using System.Linq;
using Comfort.Common;
using EFT;
using SPTCompanions.Client.Patches;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// At a PMC raid's start, what the last camp night earned (Rested, Medic's Watch): each a buff set the server
/// added to the game's globals, put on the player by name with the game's own <c>DoExternalBuff</c>, as the
/// game does for buffs that come from no item. They last longer than any raid; the server forgets them at
/// the raid's end.
/// </summary>
internal static class CampBuffs
{
    internal static void RaidStarted(GameWorld world)
    {
        try
        {
            var conditions = Travel.State?.Conditions;
            var main = world?.MainPlayer;
            if (conditions == null || conditions.Count == 0 || main == null || main.Side == EPlayerSide.Savage
                || world is HideoutGameWorld || string.IsNullOrEmpty(world.LocationId)
                || string.Equals(world.LocationId, "hideout", StringComparison.OrdinalIgnoreCase)
                || !(Singleton<IBotGame>.Instantiated && Singleton<IBotGame>.Instance is LocalGame))
            {
                return;
            }

            var applied = conditions.Where(c => !string.IsNullOrEmpty(c.Buff)).ToList();
            foreach (var condition in applied)
            {
                main.ActiveHealthController.DoExternalBuff(condition.Buff);
            }

            if (applied.Count > 0)
            {
                CompanionsPlugin.Log.LogInfo($"Camp: {string.Join(" and ", applied.Select(c => c.Name))} for this raid.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Camp: couldn't put the night's conditions on you: {ex}");
        }
    }
}
