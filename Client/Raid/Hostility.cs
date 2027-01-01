using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Who is whose enemy. On SPT 5.0 the game works that out itself, for every group, every time it updates one, from a
/// fixed list of rules over data the group carries; there is nothing to add an enemy to. So the data is what is
/// written here:
/// - Her group has the player on the list of those a boss' guard lets pass (and is marked as such a guard, which
///   only that rule looks at). It comes before the rule for being shot at, so a stray round of the player's changes nothing.
/// - A bot hostile to the player, or to her, is paired with her, both ways: the rule the game has for bots that must fight each other.
/// </summary>
internal static class Hostility
{
    private const float Every = 2f;

    private static float _next;
    private static string _lastStatus;
    private static readonly HashSet<string> Told = new HashSet<string>();

    internal static void Reset()
    {
        _next = 0f;
        _lastStatus = null;
        Told.Clear();
    }

    /// <summary>From the moment her group is made, before the game first looks at who is around.</summary>
    internal static void Befriend(BotsGroup group, Player main)
    {
        var data = group?.BotGroupHostility?.InnerHostilityData ?? throw new InvalidOperationException("her group has no hostility data");
        data.InitialBotRole = WildSpawnType.sentry;
        data.AlliesBySentryAcces.Add(main.Id);
        CompanionsPlugin.Log.LogInfo($"Rhea in raid: you are on her group's list of allies (player {main.Id}).");
    }

    internal static void Tick()
    {
        var her = Along.Bot;
        var group = Along.Group;
        var main = Along.Main;
        if (her == null || group == null || main == null || Time.time < _next)
        {
            return;
        }

        _next = Time.time + Every;
        Check(her, group, main);
        Share(her, group, main);
    }

    /// <summary>What the game makes of the player for her; and should she ever go for them all the same, she is made to forget it.</summary>
    private static void Check(BotOwner her, BotsGroup group, Player main)
    {
        var status = group.IsAlly(main) ? "ally" : group.IsEnemy(main) ? "ENEMY" : "neutral";
        if (status != _lastStatus)
        {
            _lastStatus = status;
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: to her you are: {status}.");
        }

        if (Along.IsMain(her.Memory?.GoalEnemy?.Person))
        {
            CompanionsPlugin.Log.LogWarning("Rhea in raid: she had you as her enemy; she forgets it.");
            her.Memory.DeleteInfoAboutEnemy(main);
        }
        else if (her.Memory?.GoalEnemy?.Person is { } target && LeavesUsAlone(target))
        {
            var role = target.Profile?.Info?.Settings?.Role;
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: she was after a {role} who leaves you both alone; she lets them be.");
            her.Memory.DeleteInfoAboutEnemy(target.TryCast<Player>());
        }
    }

    private static void Share(BotOwner her, BotsGroup group, Player main)
    {
        var herPlayer = her.GetPlayer;
        var hers = group.BotGroupHostility?.InnerHostilityData?.EnemiesByPairLogic;
        var herId = PairId(her);
        var players = Singleton<GameWorld>.Instance?.AllAlivePlayersList;
        if (herPlayer == null || hers == null || herId == null || players == null)
        {
            return;
        }

        List<string> added = null;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            var bot = player == null || !player.IsAI ? null : player.AIData?.BotOwner;
            var other = bot?.BotsGroup;
            if (other == null || bot.IsDead || Along.IsHer(bot))
            {
                continue;
            }

            // Santa is nobody's enemy, whatever his group's list says
            var role = bot.Profile?.Info?.Settings?.Role;
            var santa = role == WildSpawnType.gifter;
            var toYou = other.IsEnemy(main);
            var toHer = other.IsEnemy(herPlayer);
            var toThem = group.IsEnemy(player);
            if (!santa && (toYou || toHer) && !toThem && PairId(bot) is { } id && hers.Add(id))
            {
                (added ??= new List<string>()).Add($"{role}{(toYou ? "" : " (after her, not you)")}");
            }

            // Only for those after the player. One that leaves them both alone was made her enemy here before, because her own
            // side's rules have her against every Scav: that is how she came to fight Santa's helpers (2026-12-31).
            if (!santa && toYou && !toHer)
            {
                other.BotGroupHostility?.InnerHostilityData?.EnemiesByPairLogic?.Add(herId.Value);
            }

            if (CompanionsPlugin.RaidTrace.Value && Told.Add(player.ProfileId))
            {
                CompanionsPlugin.Log.LogInfo($"Rhea in raid: a {role} is around: hostile to you {Yes(toYou)}, to her {Yes(toHer)}, she to it {Yes(toThem)}"
                    + (santa || !(toYou || toHer) ? "; it leaves you both alone, so she does too." : "."));
            }
        }

        if (added != null)
        {
            var named = string.Join(", ", added.GroupBy(r => r).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: {added.Count} more bot(s) are her enemies now ({named}).");
        }
    }

    /// <summary>The player marked that bot: its whole squad and she are enemies from now on, whatever they were (their call).</summary>
    internal static void MakeEnemies(BotOwner her, BotsGroup group, BotOwner marked)
    {
        var squad = marked?.BotsGroup;
        var hers = group.BotGroupHostility?.InnerHostilityData?.EnemiesByPairLogic;
        if (squad == null || hers == null || squad.Pointer == group.Pointer || PairId(her) is not { } herId)
        {
            return;
        }

        for (var i = 0; i < squad.MembersCount; i++)
        {
            var member = squad.Member(i)?.TryCast<BotOwner>();
            if (member != null && !member.IsDead && PairId(member) is { } id)
            {
                hers.Add(id);
            }
        }

        squad.BotGroupHostility?.InnerHostilityData?.EnemiesByPairLogic?.Add(herId);
    }

    /// <summary>
    /// Someone she has no business shooting at: the player, Santa, and any bot whose group is after neither the player nor
    /// her. Asked each time, so one that turns on either of them is her enemy from then on.
    /// </summary>
    internal static bool LeavesUsAlone(IPlayer who)
    {
        if (Along.IsMain(who))
        {
            return true;
        }

        var bot = who == null || !who.IsAI ? null : who.AIData?.BotOwner;
        var group = bot?.BotsGroup;
        var her = Along.Bot?.GetPlayer;
        if (group == null || her == null || Along.Main == null)
        {
            return false;
        }

        return bot.Profile?.Info?.Settings?.Role == WildSpawnType.gifter || (!group.IsEnemy(Along.Main) && !group.IsEnemy(her));
    }

    private static string Yes(bool value) => value ? "yes" : "no";

    /// <summary>The number the pair rule compares for a bot: its hostility data's player, not the bot's own id.</summary>
    private static int? PairId(BotOwner bot) => bot.BotHostilityData?.Player?.Id;
}
