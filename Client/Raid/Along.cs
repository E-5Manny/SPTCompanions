using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using SPTCompanions.Client.Net;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Rhea on the player's raid. When she was asked along, the server answers the raid's start with her
/// bot (a USEC PMC with her look and her kit under fresh ids); she is spawned beside the player through
/// the game's own bot creator, in a group of her own with the player as an ally, and followed by a
/// BigBrain layer. A killing hit puts her down: she falls like anyone else (nobody is credited with her),
/// and the player can patch her up with a med kit from what they carry; she is brought back in where she
/// lay, prone, hurt, with what is left on her body. As the raid stops, what she carries (or what is left
/// on her body), her limbs and her kills go back to the server before the raid's own end.
/// </summary>
internal static class Along
{
    private const string Tag = "Rhea in raid";

    // Spawner members reached by reflection (private in the game's own build)
    private static readonly FieldInfo BotCreatorField = AccessTools.Field(typeof(BotSpawner), "_botCreator");
    private static readonly FieldInfo BotsField = AccessTools.Field(typeof(BotSpawner), "_bots");
    private static readonly FieldInfo AllBotsCountField = AccessTools.Field(typeof(BotSpawner), "_allBotsCount");
    private static readonly FieldInfo DeadBodiesField = AccessTools.Field(typeof(BotSpawner), "_deadBodiesController");
    private static readonly FieldInfo AllPlayersField = AccessTools.Field(typeof(BotSpawner), "_allPlayers");
    private static readonly MethodInfo EnemiesListMethod = AccessTools.Method(typeof(BotSpawner), "GetBotEnemiesList");
    private static readonly MethodInfo SetAsEnemyMethod = AccessTools.Method(typeof(BotSpawner), "SetBotAsEnemy");
    private static readonly MethodInfo AfterCreationMethod = AccessTools.Method(typeof(BotSpawner), "AfterCreation");

    private static readonly EBodyPart[] Limbs =
    {
        EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg,
    };

    // Counts raids, so an answer that comes back after its raid is over is dropped
    private static int _raid;

    /// <summary>Her bot's profile id while she is on this raid (from the server's answer, before she spawns).</summary>
    internal static string ProfileId { get; private set; }

    /// <summary>Her bot once spawned; null before, and again once she has gone down and been taken off the map.</summary>
    internal static BotOwner Bot { get; private set; }

    /// <summary>Her own group: never one of the spawner's, so she never joins another USEC's squad.</summary>
    internal static BotsGroup Group { get; private set; }

    /// <summary>The player she follows.</summary>
    internal static Player Main { get; private set; }

    internal static int Kills;

    /// <summary>Her hits on others this raid (not kills): how well her aim works, for the log.</summary>
    internal static int Hits;

    /// <summary>Until when she lies where she was patched up, getting her breath back.</summary>
    internal static float RecoverUntil;

    // Med kits only: the smallest, the car kit, holds 220
    private const int KitAtLeast = 100;
    private const float KitCost = 150f;
    private const float PatchedTo = 0.35f;

    private static readonly FieldInfo PelvisField = AccessTools.Field(typeof(Corpse), "_pelvis");
    private static readonly FieldInfo CorpseField = AccessTools.Field(typeof(Player), "Corpse");

    private static string _botId;
    private static string _name = "Rhea";
    private static JObject _profile;
    private static AlongReportRequest _down;
    private static Corpse _corpse;
    private static int _downs;
    private static bool _reviving;
    private static bool _reported;
    private static bool _bundlesLoaded;
    private static GameWorld _earlyWorld;
    private static System.Threading.Tasks.Task<AlongProfileResponse> _early;
    private static readonly HashSet<string> TracedOnce = new HashSet<string>();
    private static float _traceFrom;
    private static float _traceUntil = -1f;
    private static float _nextLook;
    private static float _nextFight;
    private static float _nextFightLine;
    private static string _lastLayer;
    private static string _lastAction;

    internal static bool Active => ProfileId != null;

    internal static bool IsHer(IPlayer player) => player != null && ProfileId != null && player.ProfileId == ProfileId;

    internal static bool IsHer(BotOwner bot) => bot != null && ProfileId != null && bot.ProfileId == ProfileId;

    internal static bool IsMain(IPlayer player) => player != null && Main != null && player.ProfileId == Main.ProfileId;

    internal static string Name => _name;

    /// <summary>She is down: her body lies where she fell, waiting for the player.</summary>
    internal static bool IsDown => _corpse != null;

    internal static bool Reviving => _reviving;

    internal static bool IsHerBody(Corpse corpse) => corpse != null && _corpse != null && corpse == _corpse;

    /// <summary>
    /// From the preload patch, while the raid is still loading: asks the server whether she comes and, if
    /// she does, loads her look and kit, so the raid's start can bring her in at once. Null when she isn't
    /// asked for on this raid at all. The task never fails: a failure is logged, and the raid's start tries
    /// again (or, with no answer, leaves her at home).
    /// </summary>
    internal static System.Threading.Tasks.Task Preload(GameWorld world, LocalGame game, bool scav)
    {
        var raid = ++_raid;
        Reset();
        _earlyWorld = null;
        _early = null;

        // The game's own singleton isn't set yet this early: the local game is the one doing the loading
        if (game == null || !OnMap(world))
        {
            return null;
        }

        if (!Follow.Ready)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: not asking for her: {Follow.Missing}");
            return null;
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: asking for her while the raid loads ({world.LocationId}).");
        _earlyWorld = world;
        _early = Early(world, scav, raid);
        return _early;
    }

    private static async System.Threading.Tasks.Task<AlongProfileResponse> Early(GameWorld world, bool scav, int raid)
    {
        AlongProfileResponse answer;
        try
        {
            answer = await CompanionApi.AlongProfile(world.LocationId, scav);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't ask the server: {ex.Message}");
            return null;
        }

        if (raid != _raid || answer == null || !answer.Along || answer.Profile == null)
        {
            return answer;
        }

        try
        {
            var from = Time.realtimeSinceStartup;
            var profile = new Profile(answer.Profile.ToString().ParseJsonTo<ProfileDescriptor>());
            await LoadBundles(profile);
            if (raid == _raid)
            {
                _bundlesLoaded = true;
                CompanionsPlugin.Log.LogInfo($"{Tag}: her look and kit loaded while the raid loads ({Time.realtimeSinceStartup - from:0.0} s).");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't load her look and kit early, trying again as the raid starts: {ex.Message}");
        }

        return answer;
    }

    private static bool OnRaid(GameWorld world) =>
        OnMap(world) && Singleton<IBotGame>.Instantiated && Singleton<IBotGame>.Instance is LocalGame;

    // The hideout starts a game world of its own: she is only ever asked for on a raid
    private static bool OnMap(GameWorld world) =>
        !(world == null || world is HideoutGameWorld || string.IsNullOrEmpty(world.LocationId)
          || string.Equals(world.LocationId, "hideout", StringComparison.OrdinalIgnoreCase));

    private static System.Threading.Tasks.Task LoadBundles(Profile profile) =>
        Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Local,
            profile.GetAllPrefabPaths(false).ToArray(), Diz.Jobs.JobYieldPriority.General, null, ObjectsFactory.DefaultCancellationToken);

    /// <summary>From the raid start patch: bring her in, with the answer asked for while the raid loaded, or ask now.</summary>
    internal static async void RaidStarted(GameWorld world)
    {
        var early = _earlyWorld == world ? _early : null;
        _earlyWorld = null;
        _early = null;

        int raid;
        if (early != null)
        {
            raid = _raid;
        }
        else
        {
            raid = ++_raid;
            Reset();
        }

        if (!OnRaid(world) || world.MainPlayer == null)
        {
            return;
        }

        if (!Follow.Ready)
        {
            // Without the follow layer she would wander off as any PMC would: she isn't asked for at all,
            // so the server keeps her asked for the next raid
            if (early == null)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: not asking for her: {Follow.Missing}");
            }

            return;
        }

        var main = world.MainPlayer;
        var scav = main.Side == EPlayerSide.Savage;
        AlongProfileResponse answer;
        if (early != null)
        {
            answer = await early;
            if (answer == null)
            {
                return;
            }
        }
        else
        {
            try
            {
                answer = await CompanionApi.AlongProfile(world.LocationId, scav);
            }
            catch (ApiException ex)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't ask the server: {ex.Message}");
                return;
            }
        }

        if (raid != _raid)
        {
            return;
        }

        if (!answer.Along)
        {
            if (!string.IsNullOrEmpty(answer.Reason))
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: she isn't coming: {answer.Reason}");
                if (!scav)
                {
                    EFT.Communications.NotificationManager.DisplayWarningNotification(answer.Reason);
                }
            }

            return;
        }

        try
        {
            await Spawn(world, main, answer, raid);
        }
        catch (Exception ex)
        {
            // The save knows she went out; with no report at the end her kit comes home as it left
            CompanionsPlugin.Log.LogError($"{Tag}: couldn't bring her into the raid: {ex}");
            Reset();
        }
    }

    private static System.Threading.Tasks.Task Spawn(GameWorld world, Player main, AlongProfileResponse answer, int raid)
    {
        _profile = answer.Profile;
        _botId = answer.BotId ?? (string)_profile["_id"];
        _name = string.IsNullOrEmpty(answer.Nickname) ? "Rhea" : answer.Nickname;
        Main = main;
        return Bring(world, main, _profile, null, raid, false);
    }

    /// <summary>Brings her bot in at a spot: on the raid's start beside the player, or where she lay once patched up.</summary>
    private static async System.Threading.Tasks.Task Bring(GameWorld world, Player main, JObject json, Vector3? at, int raid, bool patchedUp)
    {
        var profile = new Profile(json.ToString().ParseJsonTo<ProfileDescriptor>());

        // Set before she exists, so the friendly-fire hooks already know her while her group is made
        ProfileId = profile.Id;
        TracedOnce.Clear();
        SoftHooks.FemShape(profile.Id);

        // Loaded while the raid loaded, as a rule; patched up, her body's kit is what she came in with
        if (!_bundlesLoaded)
        {
            var from = Time.realtimeSinceStartup;
            await LoadBundles(profile);
            _bundlesLoaded = true;
            CompanionsPlugin.Log.LogInfo($"{Tag}: her look and kit loaded in the raid ({Time.realtimeSinceStartup - from:0.0} s).");
        }

        if (raid != _raid || Singleton<GameWorld>.Instance != world)
        {
            return;
        }

        // Beside the player as they stand now, not as they stood before the loading
        var position = at ?? Beside(main);

        var game = Singleton<IBotGame>.Instance;
        var spawner = game?.BotsController?.BotSpawner;
        if (spawner == null || !(BotCreatorField?.GetValue(spawner) is IBotCreator creator))
        {
            throw new InvalidOperationException("the game's bot spawner isn't there");
        }

        var zone = spawner.GetClosestZone(position, out _);
        var corePoint = NearestCorePoint(game.BotsController, position);
        _traceFrom = Time.time;
        _traceUntil = CompanionsPlugin.RaidTrace.Value ? Time.time + 30f : -1f;
        _nextLook = Time.time + 1f;
        CompanionsPlugin.Log.LogInfo($"{Tag}: {(patchedUp ? "getting" : "bringing")} {_name} {(patchedUp ? "back up" : "in")} on {world.LocationId}, "
                                     + $"{Vector3.Distance(position, main.Position):0.0} m from you (zone {zone?.name}, core point {corePoint}).");

        await creator.ActivateBot(profile, new PositionNote(position, corePoint, false), zone, false,
            (bot, botZone) => MakeGroup(spawner, bot, botZone),
            bot => Spawned(spawner, bot, raid, patchedUp),
            CancellationToken.None);
        Trace("the game finished bringing her in");
    }

    /// <summary>
    /// Her group, as the spawner makes a new one (its enemies, her as an enemy to the other groups), but
    /// never put in its list: a USEC PMC's group is otherwise shared by zone, side and role.
    /// </summary>
    private static BotsGroup MakeGroup(BotSpawner spawner, BotOwner bot, BotZone zone)
    {
        Trace("making her group");
        var enemies = ((IEnumerable<BotOwner>)EnemiesListMethod.Invoke(spawner, new object[] { bot })).ToList();
        SetAsEnemyMethod.Invoke(spawner, new object[] { bot });
        Group = new BotsGroup(zone, spawner.BotGame, bot, enemies, (DeadBodiesController)DeadBodiesField.GetValue(spawner),
            (List<Player>)AllPlayersField.GetValue(spawner), false);
        return Group;
    }

    /// <summary>
    /// The player's enemies are hers. Her own rules are a USEC PMC's, so a USEC bot hostile to the player
    /// was no enemy of hers until it hit her. When a group is hostile to the player, every member of it is
    /// her enemy, and she is theirs. Called for every group when she comes in, for a new bot, and whenever a
    /// group turns on the player (fired on, a same-side PMC rolling hostile).
    /// </summary>
    internal static void ShareEnemies(BotsGroup other, string why)
    {
        var her = Bot;
        var group = Group;
        if (her == null || group == null || other == null || other == group || Main == null || !other.Enemies.ContainsKey(Main))
        {
            return;
        }

        var added = 0;
        for (var i = 0; i < other.MembersCount; i++)
        {
            var member = other.Member(i);
            var player = member?.GetPlayer;
            if (player == null || member.IsDead || Along.IsHer(member))
            {
                continue;
            }

            if (!Has(group, member) && group.AddEnemy(player, EBotEnemyCause.initial))
            {
                added++;
            }
        }

        if (!Has(other, her))
        {
            other.AddEnemy(her, EBotEnemyCause.initial);
        }

        if (added > 0 && CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: {added} bot(s) hostile to you ({why}) are now her enemies too.");
        }
    }

    /// <summary>A group that has turned on her (fired on, or a same-side PMC deciding she is fair game): hers to fight back.</summary>
    internal static void FightBack(BotsGroup other)
    {
        var group = Group;
        if (Bot == null || group == null || other == null || other == group)
        {
            return;
        }

        var added = 0;
        for (var i = 0; i < other.MembersCount; i++)
        {
            var member = other.Member(i);
            var player = member?.GetPlayer;
            if (player == null || member.IsDead || IsHer(member) || IsMain(player))
            {
                continue;
            }

            if (!Has(group, member) && group.AddEnemy(player, EBotEnemyCause.initial))
            {
                added++;
            }
        }

        if (added > 0 && CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: {added} bot(s) hostile to her are now her enemies too.");
        }
    }

    /// <summary>
    /// A bot and her, by the game's own rules: hostile one way is hostile both ways (a bot that would shoot her
    /// is hers to fight, and one she would shoot learns so the moment she fires anyway), and a group hostile to
    /// the player is hers too. True when the two of them weren't already enemies both ways.
    /// </summary>
    internal static bool Pair(BotsGroup other, BotOwner bot, string why)
    {
        var her = Bot;
        var group = Group;
        if (her == null || group == null || other == null || bot == null || other == group || IsHer(bot) || bot.IsDead)
        {
            return false;
        }

        // Santa: his group refuses any AI as an enemy (the game's own rule), so pairing never took on his side
        // and every sweep added him to hers again. He is nobody's enemy; one already hers is let go.
        if (bot.Profile?.Info?.Settings?.Role == WildSpawnType.gifter)
        {
            if (Has(group, bot))
            {
                group.RemoveEnemy(bot);
                if (bot.GetPlayer != null)
                {
                    group.RemoveEnemy(bot.GetPlayer);
                }
            }

            return false;
        }

        var before = Has(group, bot);
        var mine = before || group.IsPlayerEnemy(bot);
        var theirs = Has(other, her) || other.IsPlayerEnemy(her);
        if (mine || theirs)
        {
            // Bots go in by their BotOwner, as the game's own spawner adds them
            if (!Has(other, her))
            {
                other.AddEnemy(her, EBotEnemyCause.initial);
            }

            // A group that won't take her as its enemy, and that she isn't hostile to by the game's rules, stays
            // out of hers: she doesn't start a fight with bots that would never fight her
            if (!Has(group, bot) && (mine || Has(other, her)))
            {
                group.AddEnemy(bot, EBotEnemyCause.initial);
            }
        }

        ShareEnemies(other, why);
        return !before && Has(group, bot);
    }

    /// <summary>A bot in a group's enemies, under either key the game uses for one (its BotOwner or its Player).</summary>
    internal static bool Has(BotsGroup group, BotOwner bot) =>
        group.Enemies.ContainsKey(bot) || (bot.GetPlayer != null && group.Enemies.ContainsKey(bot.GetPlayer));

    private static float _nextSweep;

    /// <summary>
    /// Every two seconds, every bot in the raid, however it came in. Bots another mod spawns by a path of its
    /// own never pass the spawner's group step (where <see cref="AlongNewGroupPatch"/> pairs them with her):
    /// the RUAF squads at Customs' checkpoints spawned after her that way, and she watched them across the
    /// lake as no enemies of hers until they opened fire.
    /// </summary>
    private static void Sweep()
    {
        if (Bot == null || Group == null || Main == null || Time.time < _nextSweep)
        {
            return;
        }

        _nextSweep = Time.time + 2f;
        try
        {
            var bots = Singleton<IBotGame>.Instance?.BotsController?.Bots?.BotOwners;
            if (bots == null)
            {
                return;
            }

            List<string> found = null;
            foreach (var bot in bots.ToList())
            {
                if (bot == null || bot.IsDead || IsHer(bot) || bot.BotsGroup == null || bot.BotsGroup == Group)
                {
                    continue;
                }

                if (Pair(bot.BotsGroup, bot, "found in a sweep"))
                {
                    (found ??= new List<string>()).Add(bot.Profile?.Info?.Settings?.Role.ToString() ?? "bot");
                }
            }

            if (found != null && CompanionsPlugin.RaidTrace.Value)
            {
                var named = string.Join(", ", found.GroupBy(r => r).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));
                CompanionsPlugin.Log.LogInfo($"{Tag}: the sweep found {found.Count} bot(s) she didn't know were enemies ({named}).");
            }
        }
        catch (Exception ex)
        {
            TraceOnce($"couldn't sweep the raid's bots: {ex.Message}");
        }
    }

    private static void ShareAllEnemies(BotSpawner spawner)
    {
        var groups = spawner?.BotGame?.BotsController?.Groups();
        if (groups == null)
        {
            return;
        }

        foreach (var zone in groups.Values)
        {
            foreach (var other in zone.GetGroups(true))
            {
                ShareEnemies(other, "already in the raid");
            }
        }
    }

    private static void Spawned(BotSpawner spawner, BotOwner bot, int raid, bool patchedUp)
    {
        Trace("the game made her bot");
        if (raid != _raid)
        {
            bot.LeaveData.RemoveFromMap();
            return;
        }

        // What the spawner gives every bot it makes (ActivateBotCallback) and our path skips. Without it every
        // hit on her threw in her memory's revenge check (AIData.IsBossOrFollowerRequireRevenge), which cut off
        // the rest of the hit's listeners: SAIN's medical and enemy events never heard she was hit, so she
        // stood in the open taking a sniper's rounds and never pulled back to heal; and her death threw too.
        try
        {
            if (bot.SpawnProfileData == null)
            {
                var settings = bot.Profile.Info.Settings;
                bot.SpawnProfileData = new GetProfileDataParams(EPlayerSide.Usec, settings.Role, settings.BotDifficulty,
                    999f, new BotSpawnParams());
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't give her bot its spawn data: {ex.Message}");
        }

        SharpenAim(bot);
        NoOldBody(bot);
        Bot = bot;
        if (patchedUp)
        {
            RecoverUntil = Time.time + 5f;
        }

        Trace("adding her to the spawner's bots");

        // What the spawner does for its own bots, so its count and its despawn stay right
        ((BotsList)BotsField.GetValue(spawner)).Add(bot);
        AllBotsCountField.SetValue(spawner, (int)AllBotsCountField.GetValue(spawner) + 1);
        AfterCreationMethod.Invoke(spawner, new object[] { bot });

        // The player is hers to follow, not to shoot
        Trace("making you her ally");
        if (Main != null)
        {
            Group.RemoveEnemy(Main);
            Group.AddAlly(Main);
            bot.Memory.DeleteInfoAboutEnemy(Main);
            Trace("sharing your enemies with her");
            ShareAllEnemies(spawner);
        }

        SoftHooks.KeepAwake(bot);
        CompanionsPlugin.Log.LogInfo($"{Tag}: {_name} is {(patchedUp ? "back on her feet" : "in the raid")} (bot {bot.ProfileId}, {bot.Profile.Info.Settings.Role}, group of her own).");
        EFT.Communications.NotificationManager.DisplayMessageNotification(patchedUp ? $"{_name} is back up." : $"{_name} is with you.");
    }

    /// <summary>
    /// A player object taken from the game's pool can still carry the body of whoever had it last (the game
    /// sends a body's object back to the pool with the body on it). On her, that body would answer the
    /// crosshair in her place: anything of the kind on her new object goes.
    /// </summary>
    private static void NoOldBody(BotOwner bot)
    {
        try
        {
            var player = bot.GetPlayer;
            if (player == null)
            {
                return;
            }

            var removed = 0;
            foreach (var stale in player.GetComponentsInParent<InteractableObject>(true))
            {
                UnityEngine.Object.DestroyImmediate(stale);
                removed++;
            }

            foreach (var stale in player.GetComponentsInChildren<Corpse>(true))
            {
                UnityEngine.Object.DestroyImmediate(stale);
                removed++;
            }

            if (removed > 0)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: her new body came with an old corpse's loot on it ({removed}); removed.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't check her new body for an old corpse: {ex.Message}");
        }
    }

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
            var aiming = bot.Settings.FileSettings.Aiming;
            aiming.BAD_SHOOTS_MIN = 0;
            aiming.BAD_SHOOTS_MAX = 0;
            aiming.BAD_SHOOTS_MAIN_COEF = marksman ? 0f : 0.39f;
            aiming.MAX_AIMING_UPGRADE_BY_TIME = Mathf.Min(aiming.MAX_AIMING_UPGRADE_BY_TIME, marksman ? 0.12f : 0.18f);
            aiming.SCATTERING_DIST_MODIF = Mathf.Min(aiming.SCATTERING_DIST_MODIF, marksman ? 0.58f : 0.62f);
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

    /// <summary>A point on the walkable ground a couple of metres behind the player, or where they stand.</summary>
    /// <summary>
    /// A spot a couple of metres from the player that she can walk to from where they stand: on the same
    /// floor (a roof or a balcony right above them is on the walkable surface too, but out of her reach),
    /// joined to the player's own spot by a path not much longer than the straight line. Behind them first.
    /// </summary>
    internal static Vector3 Beside(Player main)
    {
        if (!NavMesh.SamplePosition(main.Position, out var mine, 2f, NavMesh.AllAreas))
        {
            return main.Position;
        }

        var forward = main.Transform.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
        var path = new NavMeshPath();
        foreach (var angle in new[] { 180f, 150f, -150f, 120f, -120f, 90f, -90f, 60f, -60f, 30f, -30f, 0f })
        {
            foreach (var distance in new[] { 2.5f, 1.5f, 3.5f })
            {
                var want = mine.position + Quaternion.Euler(0f, angle, 0f) * forward * distance;
                if (!NavMesh.SamplePosition(want, out var hit, 1f, NavMesh.AllAreas)
                    || Mathf.Abs(hit.position.y - mine.position.y) > 1f
                    || !NavMesh.CalculatePath(mine.position, hit.position, NavMesh.AllAreas, path)
                    || path.status != NavMeshPathStatus.PathComplete
                    || Length(path) > Vector3.Distance(mine.position, hit.position) * 1.5f + 1f)
                {
                    continue;
                }

                return hit.position;
            }
        }

        // Nowhere to the side: on the player's own spot, which she can at least walk away from
        return mine.position;
    }

    /// <summary>Whether the player could see her now: in front of their camera and nothing solid between.</summary>
    internal static bool SeenBy(Player main, Player her)
    {
        var camera = Camera.main;
        if (camera == null || her == null)
        {
            return false;
        }

        var eye = camera.transform.position;
        var head = her.Position + Vector3.up * 1.5f;
        var to = head - eye;
        if (to.magnitude > 120f || Vector3.Angle(camera.transform.forward, to) > 65f)
        {
            return false;
        }

        return !Physics.Linecast(eye, head, LayerMask.GetMask("HighPolyCollider", "Terrain"), QueryTriggerInteraction.Ignore);
    }

    internal static float Length(NavMeshPath path)
    {
        var corners = path.corners;
        var length = 0f;
        for (var i = 1; i < corners.Length; i++)
        {
            length += Vector3.Distance(corners[i - 1], corners[i]);
        }

        return length;
    }

    private static int NearestCorePoint(BotsController controller, Vector3 position)
    {
        var points = controller?.CoversData?.AICorePointsHolder?.CorePoints;
        if (points == null || points.Count == 0)
        {
            return 0;
        }

        var best = points[0];
        var bestDistance = float.MaxValue;
        foreach (var point in points)
        {
            var distance = (point.Position - position).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = point;
            }
        }

        return best.Id;
    }

    /// <summary>
    /// From the death hook, after the game has let her fall: her body lies there like anyone's, and nobody
    /// is credited with her (the kill-credit hook). What she had and how she was are noted now.
    /// </summary>
    internal static void Fell(Player player)
    {
        if (_corpse != null || Bot == null)
        {
            return;
        }

        _down = Report("withdrew", player.Profile.Inventory.Equipment, player.HealthController);
        _corpse = CorpseField?.GetValue(player) as Corpse;
        _downs++;
        Bot = null;
        RecoverUntil = 0f;
        CompanionsPlugin.Log.LogInfo($"{Tag}: {_name} is down ({player.LastDamageType}), {_downs} time(s) this raid; "
                                     + $"{_down.Items?.Count ?? 0} item(s) on her, {Kills} kill(s){(_corpse == null ? "; the game made no body" : "")}.");
        EFT.Communications.NotificationManager.DisplayMessageNotification(_corpse != null
            ? $"{_name} is down. Get to her with a med kit and patch her up."
            : $"{_name} is down. She pulled out and is making her own way back.");
    }

    // The watchdog: she must never be left standing half-dead (the game counting her dead with its death steps never
    // run: frozen in place, every hit ignored). Seen once, after a bot's hit on her threw in the game's damage code.
    private static float _deadSince = -1f;
    private static float _nextWatchdog;
    private static float _hitThrewAt = -100f;

    /// <summary>A hit on her threw in the game's damage code (the diagnostic patch): the watchdog looks at once.</summary>
    internal static void HitThrew()
    {
        _hitThrewAt = Time.time;
        _nextWatchdog = 0f;
    }

    private static void Watchdog()
    {
        var her = Bot;
        if (her == null || _corpse != null || Time.time < _nextWatchdog)
        {
            return;
        }

        _nextWatchdog = Time.time + 0.5f;
        Player player;
        try
        {
            player = her.GetPlayer;
            if (player == null || player.HealthController == null || player.HealthController.IsAlive)
            {
                _deadSince = -1f;
                return;
            }
        }
        catch
        {
            return;
        }

        if (_deadSince < 0f)
        {
            _deadSince = Time.time;
            return;
        }

        // Right after a hit on her threw, at once; otherwise give the game a second to finish on its own
        if (Time.time - _deadSince < (Time.time - _hitThrewAt < 10f ? 0.2f : 1f))
        {
            return;
        }

        CompanionsPlugin.Log.LogWarning($"{Tag}: {_name} died without the game finishing it"
                                        + (Time.time - _hitThrewAt < 10f ? " (right after a hit on her threw)" : "")
                                        + $"; finishing it now (body {(CorpseField?.GetValue(player) == null ? "none yet" : "there")}).");
        _deadSince = -1f;
        if (CorpseField?.GetValue(player) == null)
        {
            FinishDeath(player, her);
        }

        try
        {
            Fell(player);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: noting her down failed: {ex}");
        }
        if (_corpse == null && _down != null)
        {
            // No body to patch up: she goes, as she used to, and what she had goes in her report as it was
            try
            {
                her.LeaveData.RemoveFromMap();
                CompanionsPlugin.Log.LogInfo($"{Tag}: no body was made, so {_name} is taken off the map; she made her own way out.");
            }
            catch (Exception ex)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't take her off the map: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// The game's own death steps (LocalPlayer.OnDead and Player.OnDead, then the bot's), one at a time, each on its
    /// own: a step that fails is logged by name and the rest still run, so she lies down as a body that can be
    /// patched up. Calling the game's OnDead whole failed again in the same place the first time this was seen.
    /// The death events other mods listen to aren't raised again here (some may have run before the error).
    /// </summary>
    private static void FinishDeath(Player player, BotOwner bot)
    {
        var failed = new List<string>();
        var damageType = player.LastDamageType;

        void Step(string name, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                failed.Add(name);
                CompanionsPlugin.Log.LogWarning($"{Tag}: her death step \"{name}\" failed: {inner}");
            }
        }

        // Plain reflection up the type's bases: AccessTools logs a warning for every member it doesn't find,
        // and some of these are fields on one build and properties on another
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        MemberInfo Find(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var property = t.GetProperty(name, all | BindingFlags.DeclaredOnly);
                if (property != null)
                {
                    return property;
                }

                var field = t.GetField(name, all | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    return field;
                }
            }

            return null;
        }

        object Get(object on, string name)
        {
            switch (Find(on.GetType(), name))
            {
                case PropertyInfo property: return property.GetValue(on);
                case FieldInfo field: return field.GetValue(on);
                default: throw new MissingMemberException(on.GetType().Name, name);
            }
        }

        void Set(object on, string name, Func<Type, object> value)
        {
            switch (Find(on.GetType(), name))
            {
                case PropertyInfo property when property.CanWrite: property.SetValue(on, value(property.PropertyType)); break;
                case FieldInfo field: field.SetValue(on, value(field.FieldType)); break;
            }
        }

        object Call(object on, string name, params object[] args)
        {
            if (on == null)
            {
                return null;
            }

            var types = args.Select(a => a.GetType()).ToArray();
            var method = AccessTools.Method(on.GetType(), name, types) ?? AccessTools.Method(on.GetType(), name);
            if (method == null)
            {
                throw new MissingMethodException(on.GetType().Name, name);
            }

            return method.Invoke(on, args);
        }

        Step("culling", () => Call(Get(player, "botPlayerCulling"), "DisableCullingOnDead"));
        Step("door", () => Call(player.MovementContext, "ReleaseDoorIfInteractingWithOne"));
        Step("inventory view", () => Call(Get(player, "InventoryController"), "UnregisterView", player));
        Step("animators", () =>
        {
            Set(player, "EnabledAnimators", type => Enum.ToObject(type, 0));
            if (Get(player, "BodyAnimatorCommon") is Behaviour body)
            {
                body.enabled = false;
            }

            if (Get(player, "ArmsAnimatorCommon") is Behaviour arms)
            {
                arms.enabled = false;
            }
        });
        Step("character controller", () =>
        {
            var controller = Get(player, "_characterController");
            Set(controller, "isEnabled", _ => false);
        });
        Step("skills", () => Call(Get(player, "Skills"), "Terminate"));
        Step("physical", () => Call(Get(player, "Physical"), "Unsubscribe"));
        Step("hands", () => Call(Get(player, "HandsController"), "OnPlayerDead"));
        Step("operations", () => Call(player, "FastForwardCurrentOperations"));
        Step("body", () =>
        {
            var create = AccessTools.Method(typeof(Player), "CreateCorpse", Type.EmptyTypes);
            var corpse = create.Invoke(player, null) as Corpse;
            if (corpse == null)
            {
                throw new InvalidOperationException("the game made no body");
            }

            CorpseField.SetValue(player, corpse);
            Set(corpse, "IsZombieCorpse", _ => false);
        });
        var made = CorpseField?.GetValue(player) as Corpse;
        if (made != null)
        {
            Step("impulse", () => Call(player, "ApplyCorpseImpulse"));
            Step("hands loot", () =>
            {
                var release = AccessTools.Method(typeof(Player), "ReleaseHand");
                var callback = (Action)Delegate.CreateDelegate(typeof(Action), player, release);
                Call(made, "SetItemInHandsLootedCallback", callback);
            });
            Step("drop and unregister", () =>
            {
                if (Call(player, "OnDeadCoroutine") is System.Collections.IEnumerator routine)
                {
                    player.StartCoroutine(routine);
                }
            });
        }

        Step("the bot's death", () => Call(bot, "OnDied", damageType));
        CompanionsPlugin.Log.LogInfo($"{Tag}: her death finished by hand: {(made != null ? "she lies where she fell" : "no body")}"
                                     + (failed.Count == 0 ? ", every step ran." : $"; failed: {string.Join(", ", failed)}."));
    }

    // The player's lead: where they were each second for the last few, so a push toward the enemy can be told
    private static readonly Vector3[] PlayerTrail = new Vector3[6];
    private static int _trailAt;
    private static int _trailCount;
    private static float _nextTrail;
    private static bool _leading;
    private static float _nextLeadLine;

    private static void TrackPlayer()
    {
        if (Main == null || Time.time < _nextTrail)
        {
            return;
        }

        _nextTrail = Time.time + 1f;
        PlayerTrail[_trailAt] = Main.Position;
        _trailAt = (_trailAt + 1) % PlayerTrail.Length;
        _trailCount = Math.Min(_trailCount + 1, PlayerTrail.Length);
    }

    // A push is only a push at close range: at 140 m, being a few metres nearer the enemy than her (taking cover on
    // the rocks a step ahead of her) sent her walking out into the open field toward Raiders. Being ahead of her
    // isn't leading either: she follows a few metres behind, so the player is always nearer an enemy in front of
    // them (in the Scav base that sent her out after a Scav). Leading is moving toward it. Once leading, it
    // holds a few seconds, so a step sideways doesn't flip her between pushing and holding.
    private const float LeadWithin = 50f;
    private const float LeadMoved = 6f;
    private const float LeadHold = 5f;
    private static float _leadUntil;
    // She never takes point: a push stops before she is this much nearer the enemy than the player
    private const float PointMargin = 2f;
    // Falling back: the player has moved this far away from the enemy in the last five seconds
    private const float BackMoved = 4f;
    private const float BackHold = 6f;
    private static float _backUntil;
    private static bool _fallingBack;
    private static float _nextBackLine;

    /// <summary>
    /// The player is leading toward that spot (an enemy's last known place, within 50 m of them): they have moved
    /// toward it in the last five seconds. Then she pushes in with them, behind them; otherwise she holds and covers.
    /// </summary>
    internal static bool PlayerLeads(Vector3 target)
    {
        var her = Bot;
        // Holding a spot she fights from it: nobody's push takes her off it
        if (Main == null || her == null || Command.Holding)
        {
            return false;
        }

        var now = Vector3.Distance(Main.Position, target);
        var leads = false;
        if (now <= LeadWithin && _trailCount == PlayerTrail.Length)
        {
            // The oldest sample is about five seconds ago
            var then = Vector3.Distance(PlayerTrail[_trailAt], target);
            leads = then - now >= LeadMoved;
        }

        if (leads)
        {
            _leadUntil = Time.time + LeadHold;
        }
        else if (_leading && now <= LeadWithin && Time.time < _leadUntil)
        {
            leads = true;
        }

        if (leads != _leading)
        {
            _leading = leads;
            if (CompanionsPlugin.RaidTrace.Value && Time.time >= _nextLeadLine)
            {
                _nextLeadLine = Time.time + 2f;
                CompanionsPlugin.Log.LogInfo($"{Tag}: {(leads ? "you're leading; she pushes with you" : "you've stopped pushing; she holds and covers")} "
                                             + $"(you {now:0} m from the enemy's last place, she {Vector3.Distance(her.Position, target):0} m).");
            }
        }

        return leads;
    }

    /// <summary>
    /// A push toward that spot would put her ahead of the player: she is already about as near it as they are.
    /// The player always takes point (the user's rule for her: support, never the one going in first).
    /// </summary>
    internal static bool TakesPoint(Vector3 target)
    {
        var her = Bot;
        if (Main == null || her == null)
        {
            return false;
        }

        return Vector3.Distance(her.Position, target) < Vector3.Distance(Main.Position, target) + PointMargin;
    }

    /// <summary>
    /// The player is falling back from that spot: they have moved 4 m or more away from it in the last five
    /// seconds. Then she goes with them instead of holding where she is (holds a few seconds once on).
    /// </summary>
    internal static bool PlayerFallsBack(Vector3 target)
    {
        var her = Bot;
        if (Main == null || her == null || Command.Holding)
        {
            return false;
        }

        var back = false;
        if (_trailCount == PlayerTrail.Length)
        {
            var then = Vector3.Distance(PlayerTrail[_trailAt], target);
            back = Vector3.Distance(Main.Position, target) - then >= BackMoved;
        }

        if (back)
        {
            _backUntil = Time.time + BackHold;
        }
        else if (_fallingBack && Time.time < _backUntil)
        {
            back = true;
        }

        if (back != _fallingBack)
        {
            _fallingBack = back;
            if (CompanionsPlugin.RaidTrace.Value && Time.time >= _nextBackLine)
            {
                _nextBackLine = Time.time + 2f;
                CompanionsPlugin.Log.LogInfo($"{Tag}: {(back ? "you're falling back; she comes with you" : "you've stopped falling back")} "
                                             + $"({Vector3.Distance(Main.Position, her.Position):0} m from you).");
            }
        }

        return back;
    }

    /// <summary>She was hit in the last few seconds (by the game's memory of her being hit).</summary>
    internal static bool HitRecently(BotOwner bot, float seconds)
    {
        try
        {
            var memory = bot?.Memory;
            return memory != null && memory.LastTimeHit > 0f && Time.time - memory.LastTimeHit < seconds;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Where the enemy her brain is after was last known to be, or null with none.</summary>
    internal static Vector3? EnemyPlace(BotOwner bot) => EnemyPlace(bot, out _);

    /// <summary>
    /// Where her enemy is or was last known to be, and how many seconds ago (0 when she sees them): SAIN's own
    /// knowledge first (seen, heard, or told by the group), else the game's last sighting. Null with none.
    /// </summary>
    internal static Vector3? EnemyPlace(BotOwner bot, out float age)
    {
        age = float.MaxValue;
        try
        {
            var enemy = bot?.Memory?.GoalEnemy;
            if (enemy?.Person != null && enemy.IsVisible)
            {
                age = 0f;
                return enemy.Person.Position;
            }

            if (SoftHooks.SainKnown(bot, out var known, out age))
            {
                return known;
            }

            if (enemy?.Person == null || !enemy.HaveSeen)
            {
                return null;
            }

            age = Time.time - enemy.TimeLastSeenReal;
            return enemy.EnemyLastPositionReal;
        }
        catch
        {
            return null;
        }
    }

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

    /// <summary>The med kit the player would use on her: one with enough left for her, else the fullest one.</summary>
    internal static Item FindKit(Player main)
    {
        Item best = null;
        float bestLeft = 0f;
        foreach (var item in main?.Inventory?.Equipment?.GetAllItems() ?? Enumerable.Empty<Item>())
        {
            var kit = item.GetItemComponent<MedKitComponent>();
            if (kit == null || kit.MaxHpResource < KitAtLeast || kit.HpResource < 1f)
            {
                continue;
            }

            // Prefer the emptiest kit that still covers her, so a fresh one isn't opened for nothing
            var covers = kit.HpResource >= KitCost;
            var bestCovers = bestLeft >= KitCost;
            if (best == null || (covers && (!bestCovers || kit.HpResource < bestLeft)) || (!covers && !bestCovers && kit.HpResource > bestLeft))
            {
                best = item;
                bestLeft = kit.HpResource;
            }
        }

        return best;
    }

    /// <summary>From "Patch her up" on her body: a med kit spent, her body taken away, and she is brought back in where she lay.</summary>
    internal static async void PatchUp(Player main)
    {
        if (_reviving || _corpse == null || main == null)
        {
            return;
        }

        var kitItem = FindKit(main);
        if (kitItem == null)
        {
            EFT.Communications.NotificationManager.DisplayWarningNotification($"You need a med kit to patch {_name} up.");
            return;
        }

        var raid = _raid;
        var world = Singleton<GameWorld>.Instance;
        _reviving = true;
        try
        {
            Spend(main, kitItem);
            var corpse = _corpse;
            var equipment = corpse.ItemOwner.RootItem;
            var items = JArray.Parse(Singleton<ItemFactory>.Instance.TreeToFlatItems(equipment).ToJson());
            var json = PatchedProfile(items);
            var where = Ground(BodyPosition(corpse));
            CompanionsPlugin.Log.LogInfo($"{Tag}: you patch {_name} up; {items.Count} item(s) still on her.");
            EFT.Communications.NotificationManager.DisplayMessageNotification($"You patch {_name} up.");

            // Her body goes: she gets up from where it lay, with what was left on it
            try
            {
                corpse.Ragdoll?.ClearWeapon();
            }
            catch (Exception ex)
            {
                Trace($"couldn't clear the weapon off her body: {ex.Message}");
            }

            // The game puts a body on the dead player's own object and, once the body is taken away, sends that
            // object back to its pool with the body still on it. Her new bot is built from the pool, often on that
            // same object, and the crosshair then found "a body" on her living self (SEARCH, and no menu of hers).
            world.DestroyLoot(corpse);
            UnityEngine.Object.DestroyImmediate(corpse);
            _corpse = null;
            _down = null;
            await Bring(world, main, json, where, raid, true);
        }
        catch (Exception ex)
        {
            // With no body and no bot the raid's end reports nothing, and her kit comes home as it left
            CompanionsPlugin.Log.LogError($"{Tag}: couldn't get her back up: {ex}");
        }
        finally
        {
            _reviving = false;
        }
    }

    /// <summary>What patching her up takes out of the kit: up to <see cref="KitCost"/> points, the kit gone when it runs out.</summary>
    private static void Spend(Player main, Item item)
    {
        var kit = item.GetItemComponent<MedKitComponent>();
        var cost = Mathf.Min(kit.HpResource, KitCost);
        kit.HpResource -= cost;
        if (kit.HpResource >= 1f)
        {
            return;
        }

        var controller = main.InventoryController;
        controller.TryRunNetworkTransaction(ItemManipulator.Remove(item, controller, true));
    }

    /// <summary>Her bot's profile again, with a new id, what was left on her body, and her limbs patched to a little over a third.</summary>
    private static JObject PatchedProfile(JArray items)
    {
        var json = (JObject)_profile.DeepClone();
        json["_id"] = MongoID.Generate().ToString();

        var inventory = (JObject)json["Inventory"];
        var equipmentId = (string)inventory["equipment"];
        var old = (JArray)inventory["items"];
        var under = new HashSet<string> { equipmentId };
        bool grew;
        do
        {
            grew = false;
            foreach (var item in old)
            {
                var parent = (string)item["parentId"];
                if (parent != null && under.Contains(parent) && under.Add((string)item["_id"]))
                {
                    grew = true;
                }
            }
        }
        while (grew);

        var kept = new JArray(old.Where(item => !under.Contains((string)item["_id"])));
        foreach (var item in items)
        {
            kept.Add(item);
        }

        inventory["items"] = kept;
        inventory["fastPanel"] = new JObject();

        if (json["Health"]?["BodyParts"] is JObject parts && _down != null)
        {
            foreach (var limb in _down.Limbs)
            {
                if (parts[limb.Part]?["Health"] is JObject health)
                {
                    health["Current"] = Math.Round(Math.Max(limb.Current, limb.Max * PatchedTo));
                }
            }
        }

        return json;
    }

    private static Vector3 BodyPosition(Corpse corpse)
    {
        if (PelvisField?.GetValue(corpse) is Transform pelvis && pelvis != null)
        {
            return pelvis.position;
        }

        return corpse.transform.position;
    }

    private static Vector3 Ground(Vector3 at) => NavMesh.SamplePosition(at, out var hit, 2.5f, NavMesh.AllAreas) ? hit.position : at;

    /// <summary>A line in the log during her first seconds in a raid, with the time since she was brought in.</summary>
    internal static void Trace(string what)
    {
        if (Time.time <= _traceUntil)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag} [+{Time.time - _traceFrom:0.00}s]: {what}");
        }
    }

    /// <summary>A trace line only the first time it comes up after she is brought in.</summary>
    internal static void TraceOnce(string what)
    {
        if (TracedOnce.Add(what))
        {
            Trace(what);
        }
    }

    private static float _supportThrewAt = -100f;

    internal static void Tick()
    {
        if (Active && Talk.BlocksInput)
        {
            // The raid is paused while they talk: nothing else of hers runs
            Talk.Tick();
            return;
        }

        if (Active)
        {
            TrackPlayer();
            Watchdog();
            Sweep();
            Callouts();
            try
            {
                Command.Tick();
                CommandWheel.Tick();
                Support.Tick();
                Talk.Tick();
                Crossings.Tick();
            }
            catch (Exception ex)
            {
                if (Time.time - _supportThrewAt > 10f)
                {
                    _supportThrewAt = Time.time;
                    CompanionsPlugin.Log.LogWarning($"{Tag}: her support orders threw: {ex}");
                }
            }
        }
        else
        {
            CommandWheel.Close();
        }

        FightTrace();
        if (Time.time <= _traceUntil && Time.time >= _nextLook)
        {
            _nextLook = Time.time + 1f;
            try
            {
                var her = Bot;
                Trace(her == null ? "no bot yet"
                    : $"{her.BotState}, {(her.IsDead ? "dead" : "alive")}, {(Main == null ? "?" : Vector3.Distance(her.Position, Main.Position).ToString("0.0"))} m from you, "
                      + $"layer {her.Brain?.ActiveLayerName() ?? "none"}");
            }
            catch (Exception ex)
            {
                Trace($"couldn't read her state: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// With the detailed log on, all raid long: a line each time her brain changes layer or action, and every
    /// three seconds while it is out of our own layers (a fight): what she is doing, how far from the player,
    /// her enemy, whether she sees it and can shoot it, and her rounds.
    /// </summary>
    private static void FightTrace()
    {
        var her = Bot;
        if (!CompanionsPlugin.RaidTrace.Value || her == null || her.Brain?.BaseBrain == null || Main == null || Time.time < _nextFight)
        {
            return;
        }

        _nextFight = Time.time + 0.5f;
        try
        {
            var layer = her.Brain?.ActiveLayerName() ?? "none";
            var action = Follow.ActionName(her);
            var ours = layer.StartsWith("Rhea", StringComparison.Ordinal);
            var changed = layer != _lastLayer || action != _lastAction;
            if (!changed && (ours || Time.time < _nextFightLine))
            {
                return;
            }

            _lastLayer = layer;
            _lastAction = action;
            _nextFightLine = Time.time + 3f;

            var enemy = her.Memory?.GoalEnemy;
            var who = enemy?.Person == null ? "no enemy"
                : $"enemy {enemy.Person.Profile?.Info?.Settings?.Role.ToString() ?? enemy.Person.Side.ToString()} {Vector3.Distance(her.Position, enemy.Person.Position):0} m, "
                  + $"sees {(enemy.IsVisible ? "yes" : "no")}, can shoot {(enemy.CanShoot ? "yes" : "no")}";
            var rounds = "?";
            try
            {
                rounds = her.WeaponManager?.HaveBullets == true ? "has rounds" : "OUT OF ROUNDS";
            }
            catch
            {
                // Not every bot has its weapon manager ready
            }

            CompanionsPlugin.Log.LogInfo($"{Tag}: {(changed ? "now" : "still")} {layer} / {action}, "
                                         + $"{Vector3.Distance(her.Position, Main.Position):0.0} m from you, {who}, {rounds}"
                                         + (Command.Current == Command.Stance.Follow ? "" : $", told to {Command.Current.ToString().ToLowerInvariant()}"
                                            + (Command.Holding ? $" ({Vector3.Distance(her.Position, Command.Spot):0.0} m from her spot)" : ""))
                                         + ".");
        }
        catch (Exception ex)
        {
            Trace($"couldn't read her fight: {ex.Message}");
            _nextFight = Time.time + 10f;
        }
    }

    /// <summary>
    /// From the raid stop hook, before the game builds the raid's end: her report, sent and waited for.
    /// Nothing is sent when she never made it into the raid (the server keeps her kit as it left).
    /// </summary>
    internal static void RaidStopping()
    {
        // An answer or a spawn still under way belongs to a raid that is over; her first-seconds trace ends too
        _raid++;
        _traceUntil = -1f;
        if (!Active || _reported)
        {
            return;
        }

        _reported = true;
        try
        {
            var report = _corpse != null ? BodyReport()
                : _down != null ? DownReport()
                : Bot != null ? Report("out", Bot.Profile.Inventory.Equipment, Bot.GetPlayer.HealthController)
                : null;
            if (report == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: the raid ended before {_name} was in it; nothing to report.");
                return;
            }

            var sent = CompanionApi.AlongReportNow(report);
            CompanionsPlugin.Log.LogInfo($"{Tag}: report {(sent ? "sent" : "NOT sent")}: {report.Outcome}, {report.Items?.Count ?? 0} item(s), "
                                         + $"{Math.Round(report.Limbs.Sum(l => l.Current))}/{Math.Round(report.Limbs.Sum(l => l.Max))} health, {report.Kills} kill(s), {Hits} hit(s).");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"{Tag}: her report failed: {ex}");
        }
        finally
        {
            Reset();
        }
    }

    /// <summary>What she has on her and how she is, as the server wants it.</summary>
    private static AlongReportRequest Report(string outcome, Item equipment, IHealthController health)
    {
        var report = new AlongReportRequest { BotId = _botId, Outcome = outcome, Kills = Kills };
        report.Items = JArray.Parse(Singleton<ItemFactory>.Instance.TreeToFlatItems(equipment).ToJson());
        foreach (var part in Limbs)
        {
            var value = health.GetBodyPartHealth(part);
            report.Limbs.Add(new AlongLimb { Part = part.ToString(), Current = value.Current, Max = value.Maximum });
        }

        return report;
    }

    /// <summary>
    /// Down at the raid's end: what is still on her body (the player may have taken things off it, and
    /// those are theirs now), with her limbs as she fell.
    /// </summary>
    private static AlongReportRequest BodyReport()
    {
        var report = _down;
        try
        {
            report.Items = JArray.Parse(Singleton<ItemFactory>.Instance.TreeToFlatItems(_corpse.ItemOwner.RootItem).ToJson());
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't read her body, so what she had as she fell goes in the report: {ex.Message}");
        }

        report.Kills = Kills;
        return report;
    }

    /// <summary>Down with no body left to read: what she had as she fell.</summary>
    private static AlongReportRequest DownReport()
    {
        _down.Kills = Kills;
        return _down;
    }

    private static void Reset()
    {
        Crossings.Reset();
        Talk.Reset();
        Support.Reset();
        Command.Reset();
        CommandWheel.Close();
        _deadSince = -1f;
        _hitThrewAt = -100f;
        _trailCount = 0;
        _trailAt = 0;
        _fallingBack = false;
        _backUntil = 0f;
        _leading = false;
        _leadUntil = 0f;
        CalledOut.Clear();
        _nextCallout = 0f;
        _nextSweep = 0f;
        ProfileId = null;
        Bot = null;
        Group = null;
        Main = null;
        Kills = 0;
        Hits = 0;
        AlongAimPartPatch.Clear();
        _botId = null;
        _profile = null;
        _down = null;
        _corpse = null;
        _downs = 0;
        _reviving = false;
        _reported = false;
        _bundlesLoaded = false;
        _lastLayer = null;
        _lastAction = null;
        RecoverUntil = 0f;
    }
}

/// <summary>How well she shoots: the "Her aim" setting.</summary>
public enum HerAim
{
    Marksman,
    Sharp,
    SAIN,
}
