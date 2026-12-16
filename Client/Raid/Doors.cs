using System;
using System.Reflection;
using EFT;
using EFT.Interactive;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The game's door code as she uses it: whether it is busy with a door for her, the door nearest her, opening one
/// through it, and letting go when it has stalled. Its private parts are reached by reflection, so a game update
/// that renames them only costs the fallback, never her walking.
/// </summary>
internal static class Doors
{
    private static readonly AccessTools.FieldRef<BotDoorOpener, bool> Entering = Field<bool>("_enteringDoorSequence");
    private static readonly AccessTools.FieldRef<BotDoorOpener, NavMeshDoorLink> Current = Field<NavMeshDoorLink>("_currentDoorLink");
    private static readonly MethodInfo InteractMethod =
        AccessTools.Method(typeof(BotDoorOpener), "Interact", new[] { typeof(Door), typeof(EInteractionType) });

    private static float _nextLine;

    private static AccessTools.FieldRef<BotDoorOpener, T> Field<T>(string name)
    {
        try
        {
            return AccessTools.FieldRefAccess<BotDoorOpener, T>(name);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: the door opener has no {name} ({ex.Message}); her door fallback is weaker.");
            return null;
        }
    }

    /// <summary>The game is walking her to a door, working it, or taking her through it.</summary>
    internal static bool Busy(BotOwner bot)
    {
        var opener = bot.DoorOpener;
        if (opener == null)
        {
            return false;
        }

        return bot.Mover.CurrentState == EBotMoverState.NearDoor || opener.Interacting || (Entering != null && Entering(opener));
    }

    /// <summary>Hands the door back: the game's door steps stop and her own walking takes over.</summary>
    internal static void Release(BotOwner bot)
    {
        var opener = bot.DoorOpener;
        if (opener == null)
        {
            return;
        }

        if (Entering != null)
        {
            Entering(opener) = false;
        }

        opener.Interacting = false;
        bot.Mover.SetMoverState(EBotMoverState.Default);
    }

    /// <summary>The door whose doorway is nearest her, within reach and on her floor.</summary>
    internal static NavMeshDoorLink Nearest(BotOwner bot, float within)
    {
        var links = bot.NearDoorData?.CurrentDoorLinks();
        if (links == null)
        {
            return null;
        }

        NavMeshDoorLink best = null;
        var bestDistance = within * within;
        var position = bot.Position;
        foreach (var link in links)
        {
            if (link == null || link.Door == null || Mathf.Abs(link.MidOpen.y - position.y) > 1.6f)
            {
                continue;
            }

            var flat = link.MidOpen - position;
            flat.y = 0f;
            if (flat.sqrMagnitude < bestDistance)
            {
                bestDistance = flat.sqrMagnitude;
                best = link;
            }
        }

        return best;
    }

    /// <summary>Opens a shut door through the game's own door code, which then walks her through it.</summary>
    internal static bool Open(BotOwner bot, NavMeshDoorLink link)
    {
        var opener = bot.DoorOpener;
        if (opener == null || Current == null || InteractMethod == null)
        {
            return false;
        }

        try
        {
            Current(opener) = link;
            // The game won't work a door a bot touched in the last second
            link.LastInteractByBotTime = Time.time - 2f;
            InteractMethod.Invoke(opener, new object[] { link.Door, EInteractionType.Open });
            return opener.Interacting;
        }
        catch (Exception ex)
        {
            Line(bot, $"opening the door herself failed: {ex.GetBaseException().Message}", always: true);
            return false;
        }
    }

    internal static string Describe(BotOwner bot, NavMeshDoorLink link)
    {
        var opener = bot.DoorOpener;
        var flat = link.MidOpen - bot.Position;
        flat.y = 0f;
        return $"{link.Door.name} {link.Door.DoorState}, {flat.magnitude:0.0} m, mover {bot.Mover.CurrentState}, "
            + $"interacting {opener?.Interacting}, going through {(opener != null && Entering != null && Entering(opener))}, "
            + $"paused {bot.Mover.Pause}";
    }

    internal static Vector3 OnGround(Vector3 point)
    {
        return NavMesh.SamplePosition(point, out var hit, 1f, NavMesh.AllAreas) ? hit.position : point;
    }

    /// <summary>A line in the detailed log; ordinary ones at most every 3 s, as the door code can ask every frame.</summary>
    internal static void Line(BotOwner bot, string text, bool always = false)
    {
        if (!CompanionsPlugin.RaidTrace.Value || (!always && Time.time < _nextLine))
        {
            return;
        }

        _nextLine = Time.time + 3f;
        CompanionsPlugin.Log.LogInfo($"Rhea in raid: {text}.");
    }
}
