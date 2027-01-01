using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using SPTCompanions.Client.Net;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>How she shoots, and the contacts she calls out.</summary>
internal static partial class Along
{
    /// <summary>
    /// Her aim, the "Her aim" setting: one more of the game's own in-game modifiers on her bot's current
    /// settings, next to the ones SAIN puts there for difficulty, personality and map. SAIN takes off only its
    /// own when it updates, so this one stays for her life. A patched-up bot is a new one and gets it again.
    /// Lower spread and aim time are better; higher precision, sight range and spotting speed are better.
    /// </summary>
    private static void SharpenAim(BotOwner bot)
    {
        var aim = CompanionsPlugin.RaidAim.Value;
        Aim = aim;
        if (aim == HerAim.SAIN)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: her aim: as SAIN has it.");
            return;
        }

        var marksman = aim == HerAim.Marksman;
        var modif = new BotSettingsInGameModif
        {
            ScatteringCoef = marksman ? 0.35f : 0.6f,
            PriorityScatteringCoef = marksman ? 0.35f : 0.6f,
            AccuratySpeedCoef = marksman ? 0.5f : 0.75f,
            PrecicingSpeedCoef = marksman ? 1.5f : 1.2f,
            VisibleDistCoef = marksman ? 1.4f : 1.2f,
            RuntimeVisionEffectK = marksman ? 1.5f : 1.2f,
        };
        try
        {
            bot.Settings.Current.Apply(modif);
            // Her own copy of the difficulty file (the game copies it for every bot): no shots thrown wide on
            // purpose at a new target (a USEC's file leaves the game's default, three or four at 200-300 m),
            // the aim settling as tight as BirdEye's once she has held it, and spread growing less with range.
            var aiming = SetAim(bot);
            CompanionsPlugin.Log.LogInfo($"{Tag}: her aim: {aim} (spread x{modif.ScatteringCoef}, aim time x{modif.AccuratySpeedCoef}, "
                                         + $"precision x{modif.PrecicingSpeedCoef}, sight x{modif.VisibleDistCoef}, spotting x{modif.RuntimeVisionEffectK}, "
                                         + $"recoil x{RecoilFactor}, swing x{SwingFactor}, no shots wide on purpose, settles to x{aiming.MAX_AIMING_UPGRADE_BY_TIME:0.00}"
                                         + $"{(marksman ? ", head or chest" : "")}).");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't sharpen her aim: {ex.Message}");
        }
    }

    private static BotGlobalAimingSettings SetAim(BotOwner bot)
    {
        var marksman = Aim == HerAim.Marksman;
        var aiming = bot.Settings.FileSettings.Aiming;
        aiming.BAD_SHOOTS_MIN = 0;
        aiming.BAD_SHOOTS_MAX = 0;
        aiming.BAD_SHOOTS_MAIN_COEF = marksman ? 0f : 0.39f;
        aiming.MAX_AIMING_UPGRADE_BY_TIME = Mathf.Min(aiming.MAX_AIMING_UPGRADE_BY_TIME, SettlesTo);
        aiming.SCATTERING_DIST_MODIF = Mathf.Min(aiming.SCATTERING_DIST_MODIF, marksman ? 0.58f : 0.62f);
        return aiming;
    }

    private static float SettlesTo => Aim == HerAim.Marksman ? 0.12f : 0.18f;

    private static float _nextAimCheck;

    /// <summary>SAIN writes its own aim numbers over a bot's when its preset is loaded: hers are put back.</summary>
    private static void KeepAim()
    {
        if (Bot == null || Aim == HerAim.SAIN || Time.time < _nextAimCheck)
        {
            return;
        }

        _nextAimCheck = Time.time + 5f;
        var settles = Bot.Settings.FileSettings.Aiming.MAX_AIMING_UPGRADE_BY_TIME;
        if (settles > SettlesTo + 0.005f)
        {
            SetAim(Bot);
            CompanionsPlugin.Log.LogInfo($"{Tag}: SAIN had put its own aim on her (settling to x{settles:0.00}); hers is back.");
        }
    }

    /// <summary>Her health now as a share of its most (1 when it can't be read).</summary>
    internal static float HealthShare(BotOwner bot)
    {
        try
        {
            var health = bot.GetPlayer.HealthController.GetBodyPartHealth(EBodyPart.Common, true);
            return health.Maximum > 0f ? health.Current / health.Maximum : 1f;
        }
        catch
        {
            return 1f;
        }
    }

    private static string _hitId;
    private static float _hitHealth;
    private static float _nextHitCheck;

    /// <summary>
    /// Her hits, for the log: the enemy she is after losing health at once with her as the last to hurt them. Looked at five
    /// times a second, so two rounds of a burst can count as one. A round stopped by armour costs a few points, so little
    /// counts too; the round that kills is counted by <see cref="Killed"/>.
    /// </summary>
    private static void CountHits()
    {
        if (Bot == null || Time.time < _nextHitCheck)
        {
            return;
        }

        _nextHitCheck = Time.time + 0.2f;
        var enemy = Bot.Memory?.GoalEnemy?.Person?.TryCast<Player>();
        if (enemy == null || enemy.HealthController == null || !enemy.HealthController.IsAlive)
        {
            _hitId = null;
            return;
        }

        var health = enemy.HealthController.GetBodyPartHealth(EBodyPart.Common, true).Current;
        if (enemy.ProfileId == _hitId && _hitHealth - health >= 1f && IsHer(enemy.LastAggressor))
        {
            Hits++;
            if (CompanionsPlugin.RaidTrace.Value)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: she hits {enemy.Profile?.Info?.Settings?.Role} for {_hitHealth - health:0}, {Vector3.Distance(Bot.Position, enemy.Position):0} m off.");
            }
        }

        _hitId = enemy.ProfileId;
        _hitHealth = health;
    }

    /// <summary>She put somebody down: a kill, and the hit that made it.</summary>
    internal static void Killed()
    {
        Kills++;
        Hits++;
        _hitId = null;
    }

    private static void ResetFight()
    {
        CalledOut.Clear();
        _nextCallout = 0f;
        _nextCalloutCheck = 0f;
        _nextAimCheck = 0f;
        _nextHitCheck = 0f;
        _hitId = null;
        SainFight.Reset();
    }

    /// <summary>The aim she came in with (the setting is read as she comes in).</summary>
    internal static HerAim Aim = HerAim.Marksman;

    /// <summary>How much of SAIN's recoil her shots keep.</summary>
    internal static float RecoilFactor => Aim == HerAim.Marksman ? 0.4f : Aim == HerAim.Sharp ? 0.7f : 1f;

    /// <summary>
    /// How much of the turn she made onto a target counts against her first shots. The game widens a bot's
    /// aim by the angle it swung through: at 200 m a 10° swing adds up to 14 m either way, more than any
    /// spread, and that was most of her misses at range.
    /// </summary>
    internal static float SwingFactor => Aim == HerAim.Marksman ? 0.25f : Aim == HerAim.Sharp ? 0.5f : 1f;

    // Callouts: when she spots someone, a note on screen and a line of hers, so the player knows where to look
    private static readonly System.Collections.Generic.Dictionary<string, float> CalledOut = new System.Collections.Generic.Dictionary<string, float>();
    private static float _nextCallout;
    private static float _nextCalloutCheck;

    private static void Callouts()
    {
        var her = Bot;
        if (her == null || Main == null || !CompanionsPlugin.RaidCallouts.Value || Time.time < _nextCalloutCheck)
        {
            return;
        }

        _nextCalloutCheck = Time.time + 0.25f;
        try
        {
            var enemy = her.Memory?.GoalEnemy;
            var person = enemy?.Person;
            if (person == null || !enemy.IsVisible || Time.time < _nextCallout)
            {
                return;
            }

            if (CalledOut.TryGetValue(person.ProfileId, out var at) && Time.time - at < 20f)
            {
                return;
            }

            CalledOut[person.ProfileId] = Time.time;
            _nextCallout = Time.time + 4f;

            var where = Side(person.Position, out var angle, out var away);
            var a = Mathf.Abs(angle);
            var metres = Mathf.Max(10, Mathf.RoundToInt(away / 10f) * 10);
            var what = Kind(person.Profile?.Info?.Settings?.Role, person.Side);
            EFT.Communications.NotificationManager.DisplayMessageNotification($"{_name}: {what}, {where}, {metres} m");
            if (CompanionsPlugin.RaidTrace.Value)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: contact called: {what}, {where}, {metres} m from you.");
            }

            var phrase = a <= 45f ? EPhraseTrigger.InTheFront
                : a <= 150f ? (angle > 0f ? EPhraseTrigger.RightFlank : EPhraseTrigger.LeftFlank)
                : EPhraseTrigger.OnFirstContact;
            her.BotTalk?.Say(phrase, true);
        }
        catch (Exception ex)
        {
            TraceOnce($"couldn't call out a contact: {ex.Message}");
        }
    }

    /// <summary>Which side of the player a place is on, as she says it, with the angle (right is positive) and the distance on the flat.</summary>
    internal static string Side(Vector3 place, out float angle, out float away)
    {
        var facing = Main.Transform.forward;
        facing.y = 0f;
        var toward = place - Main.Position;
        toward.y = 0f;
        angle = Vector3.SignedAngle(facing, toward, Vector3.up);
        away = toward.magnitude;
        var side = angle > 0f ? "right" : "left";
        var a = Mathf.Abs(angle);
        return a <= 30f ? "front" : a <= 75f ? $"front-{side}" : a <= 120f ? side : a <= 150f ? $"behind-{side}" : "behind";
    }

    internal static string Kind(WildSpawnType? role, EPlayerSide side)
    {
        var name = role?.ToString() ?? "";
        bool Holds(string part) => name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        bool Starts(string part) => name.StartsWith(part, StringComparison.OrdinalIgnoreCase);

        // Other mods' factions first: their roles would otherwise read as PMCs or Scavs
        if (Starts("ruaf") || Starts("remnant"))
        {
            return "Russian soldier";
        }

        if (Holds("untar"))
        {
            return "UN soldier";
        }

        if (Starts("blackDiv"))
        {
            return "Black Division";
        }

        if (Starts("ISB"))
        {
            return "special forces";
        }

        if (name == "bossKnight" || name == "followerBigPipe" || name == "followerBirdEye")
        {
            return "Goons";
        }

        if (name == "marksman")
        {
            return "Scav sniper";
        }

        if (name == "pmcBot")
        {
            return "Raider";
        }

        if (name == "exUsec")
        {
            return "Rogue";
        }

        if (name.StartsWith("pmc", StringComparison.OrdinalIgnoreCase) || side != EPlayerSide.Savage)
        {
            return "PMC";
        }

        if (name.StartsWith("boss", StringComparison.OrdinalIgnoreCase) || name.StartsWith("follower", StringComparison.OrdinalIgnoreCase))
        {
            return "boss's men";
        }

        return name.StartsWith("sectant", StringComparison.OrdinalIgnoreCase) ? "cultist" : "Scav";
    }
}

/// <summary>How well she shoots: the "Her aim" setting.</summary>
public enum HerAim
{
    Marksman,
    Sharp,
    SAIN,
}
