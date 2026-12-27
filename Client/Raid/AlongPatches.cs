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

/// <summary>
/// The one place death happens. For her it goes ahead (she falls, and her body lies there like anyone's),
/// and then she is down: her body waits for the player to patch her up.
/// </summary>
public class AlongKillPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.Kill));

    [PatchPostfix]
    public static void Postfix(ActiveHealthController __instance)
    {
        try
        {
            if (Along.Active && !__instance.IsAlive && Along.IsHer(__instance.Player))
            {
                Along.Fell(__instance.Player);
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in raid: death hook: {ex}");
        }
    }
}

/// <summary>
/// Her death throwing inside the game's damage code (seen twice, both times shot by a bot: the game then counted her
/// dead but never laid her down). A finalizer on ActiveHealthController.ApplyDamage for hits on her logs the error
/// with its real trace (another mod's finalizer on the same method rethrows it, which cuts the trace in
/// ApplyDamageInfo's log line short) and swallows it, so the rest of the hit runs; the watchdog then finishes her
/// death step by step.
/// </summary>
public class AlongDamageErrorPatch : ModulePatch
{
    private static int _logged;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.ApplyDamage));

    [PatchFinalizer]
    public static Exception Finalizer(Exception __exception, ActiveHealthController __instance, EBodyPart bodyPart)
    {
        if (__exception == null)
        {
            return null;
        }

        try
        {
            if (!Along.Active || !Along.IsHer(__instance?.Player))
            {
                return __exception;
            }

            if (_logged++ < 10)
            {
                CompanionsPlugin.Log.LogWarning($"Rhea in raid: the game's damage code threw on her ({bodyPart}, alive after {__instance.IsAlive}); "
                                                + $"the error, with where it really came from: {__exception}");
            }

            Along.HitThrew();
            return null;
        }
        catch
        {
            return __exception;
        }
    }
}

/// <summary>
/// Her bot's reaction to a hit is one listener of several on the hit (the game's meds, SAIN's medical class and
/// enemy events come after it); when it throws, the rest never hear of the hit. Its cause (no spawn data on her
/// bot) is fixed in Along.Spawned; should anything else in it throw, this logs it and lets the others run.
/// </summary>
public class AlongGetHitErrorPatch : ModulePatch
{
    private static int _logged;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotOwner), "OnGetHit");

    [PatchFinalizer]
    public static Exception Finalizer(Exception __exception, BotOwner __instance)
    {
        if (__exception == null)
        {
            return null;
        }

        try
        {
            if (!Along.Active || !Along.IsHer(__instance))
            {
                return __exception;
            }

            if (_logged++ < 3)
            {
                CompanionsPlugin.Log.LogWarning($"Rhea in raid: her bot's reaction to a hit threw; the hit's other listeners still run: {__exception}");
            }

            return null;
        }
        catch
        {
            return __exception;
        }
    }
}

/// <summary>Nobody is credited with her: no kill in the player's stats or tasks, nothing for a bot.</summary>
public class AlongNoCreditPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.OnBeenKilledByAggressor));

    [PatchPrefix]
    public static bool Prefix(Player __instance)
    {
        return !(Along.Active && Along.IsHer(__instance));
    }
}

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

/// <summary>
/// Her group never takes the player as an enemy: not when it is made, not when the player hits her by
/// mistake, not when she hears them. The game itself never checks its allies there.
/// </summary>
public class AlongGroupEnemyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddEnemy), new[] { typeof(IPlayer), typeof(EBotEnemyCause) });

    [PatchPrefix]
    public static bool Prefix(BotsGroup __instance, IPlayer person, ref bool __result)
    {
        if (Along.Group != null && __instance == Along.Group && Along.IsMain(person))
        {
            __result = false;
            return false;
        }

        return true;
    }
}

/// <summary>
/// Every bot that spawns after her. The spawner tells only the groups in its own list about a new bot, and
/// hers is kept out of that list (or she would join another USEC's squad): so she, and the newcomer's
/// group, are told about each other here, by the same rules the game uses for its own groups. Without it
/// she and a Scav that spawned after her didn't see each other as enemies at all.
/// </summary>
public class AlongNewGroupPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotSpawner), nameof(BotSpawner.GetGroupAndSetEnemies));

    [PatchPostfix]
    public static void Postfix(BotOwner bot, BotsGroup __result)
    {
        try
        {
            var her = Along.Bot;
            var group = Along.Group;
            if (her == null || group == null || bot == null || Along.IsHer(bot) || __result == null || __result == group)
            {
                return;
            }

            Along.Pair(__result, bot, "came in");

            if (CompanionsPlugin.RaidTrace.Value)
            {
                CompanionsPlugin.Log.LogInfo($"Rhea in raid: a {bot.Profile?.Info?.Settings?.Role} came in: her enemy {group.Enemies.ContainsKey(bot)}, "
                                             + $"she is theirs {__result.Enemies.ContainsKey(her)}.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: a new bot's enemies: {ex.Message}");
        }
    }
}

/// <summary>The same for her own memory, which a hit or a sound can reach without the group.</summary>
public class AlongMemoryEnemyPatch : ModulePatch
{
    private static readonly AccessTools.FieldRef<BotMemory, BotOwner> Owner = AccessTools.FieldRefAccess<BotMemory, BotOwner>("_owner");

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotMemory), nameof(BotMemory.AddEnemy));

    [PatchPrefix]
    public static bool Prefix(BotMemory __instance, IPlayer enemy)
    {
        return !(Along.Active && Along.IsMain(enemy) && Along.IsHer(Owner(__instance)));
    }
}

/// <summary>Counts the ones she puts down herself, for her report.</summary>
public class AlongKillCountPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.OnDead));

    [PatchPostfix]
    public static void Postfix(Player __instance)
    {
        try
        {
            if (Along.Active && !Along.IsHer(__instance) && __instance.KillerId == Along.ProfileId)
            {
                Along.Kills++;
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: kill count: {ex.Message}");
        }
    }
}

/// <summary>
/// The raid stopping, with the world and her bot still there: her report goes to the server now, before
/// the game sends the raid's own end after its black screen.
/// </summary>
public class AlongRaidStopPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalGame), nameof(LocalGame.Stop));

    [PatchPrefix]
    public static void Prefix(LocalGame __instance, string profileId)
    {
        try
        {
            if (__instance.Status == GameStatus.Stopping || __instance.Status == GameStatus.Stopped)
            {
                return;
            }

            var main = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
            if (main != null && main.ProfileId != profileId)
            {
                return;
            }

            Along.RaidStopping();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in raid: raid end: {ex}");
        }
    }
}

/// <summary>
/// While the raid is still loading (the local game setting up its bots, behind the loading screen): asks
/// the server whether she comes and loads her look and kit then, so she can be brought in the moment the
/// raid starts. Loaded in the raid itself, the game gives such work only what is left of a frame, and
/// on a busy map that took about two minutes. The raid's loading waits for her at most a minute.
/// </summary>
public class AlongPreloadPatch : ModulePatch
{
    private static readonly TimeSpan MostWait = TimeSpan.FromSeconds(60);

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LocalGame), "vmethod_1");

    [PatchPostfix]
    public static void Postfix(LocalGame __instance, ref System.Threading.Tasks.Task __result)
    {
        System.Threading.Tasks.Task early = null;
        try
        {
            early = Along.Preload(Singleton<GameWorld>.Instance, __instance, __instance.Profile?.Side == EPlayerSide.Savage);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in raid: couldn't ask for her while the raid loads: {ex}");
        }

        if (early != null)
        {
            __result = AlongSide(__result, early);
        }
    }

    private static async System.Threading.Tasks.Task AlongSide(System.Threading.Tasks.Task bots, System.Threading.Tasks.Task early)
    {
        await bots;
        if (!early.IsCompleted)
        {
            await System.Threading.Tasks.Task.WhenAny(early, System.Threading.Tasks.Task.Delay(MostWait));
        }
    }
}

/// <summary>A group turning on the player (shot at, or a PMC deciding the player is fair game): its members become hers to fight.</summary>
public class AlongSharedEnemyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddEnemy), new[] { typeof(IPlayer), typeof(EBotEnemyCause) });

    [PatchPostfix]
    public static void Postfix(BotsGroup __instance, IPlayer person, bool __result)
    {
        if (!__result || Along.Bot == null || __instance == Along.Group || !(Along.IsMain(person) || Along.IsHer(person)))
        {
            return;
        }

        try
        {
            if (Along.IsHer(person))
            {
                Along.FightBack(__instance);
            }
            else
            {
                Along.ShareEnemies(__instance, "turned on you");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: sharing an enemy: {ex.Message}");
        }
    }
}

/// <summary>
/// Diagnostic for the hits on her that throw. Twice (2026-12-16) a bot's hit on her threw a NullReferenceException
/// inside Player.ApplyDamageInfo itself, with no frame below it; after the second she stood frozen, unkillable,
/// and never fell (the game had her as dead, but its death steps never ran). Before each hit on her this notes
/// whether she is alive and every value that method reaches into; when the hit throws, it logs which were null,
/// whether she was alive before and after, and the whole error. It changes nothing: the error goes on as before.
/// The watchdog in Along.Tick deals with what such a hit leaves behind.
/// </summary>
public class AlongHitErrorPatch : ModulePatch
{
    private static int _logged;
    private static readonly FieldInfo BeingHit = AccessTools.Field(typeof(Player), "BeingHitAction");

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.ApplyDamageInfo));

    [PatchPrefix]
    public static void Prefix(Player __instance, EFT.Ballistics.DamageInfo damageInfo, ref string __state)
    {
        __state = null;
        try
        {
            if (!Along.Active || !Along.IsHer(__instance))
            {
                return;
            }

            var nulls = new System.Collections.Generic.List<string>();
            void Check(string what, object value)
            {
                if (value == null)
                {
                    nulls.Add(what);
                }
            }

            var bridge = damageInfo.Player;
            var shooter = bridge?.iPlayer;
            Check("her GameWorld", __instance.GameWorld);
            Check("her HealthController", __instance.HealthController);
            Check("her ActiveHealthController", __instance.ActiveHealthController);
            Check("her Profile", __instance.Profile);
            Check("her Profile.EftStats", __instance.Profile?.EftStats);
            Check("her BeingHitAction", BeingHit?.GetValue(__instance));
            if (bridge != null)
            {
                Check("the shooter's iPlayer", shooter);
                var alive = shooter == null || __instance.GameWorld == null ? null : __instance.GameWorld.GetAlivePlayerByProfileID(shooter.ProfileId);
                Check("the shooter as a live player", alive);
                Check("the shooter's Loyalty", alive?.Loyalty);
                Check("the shooter's Profile", shooter?.Profile);
                Check("the shooter's Profile.Info", shooter?.Profile?.Info);
            }

            Check("the weapon", damageInfo.Weapon);
            var head = __instance.HealthController?.GetBodyPartHealth(EBodyPart.Head);
            __state = $"alive before {__instance.HealthController?.IsAlive}, head {head?.Current:0}/{head?.Maximum:0}, "
                      + (nulls.Count == 0 ? "nothing null" : "null: " + string.Join(", ", nulls));
        }
        catch (Exception ex)
        {
            __state = $"(couldn't note her state: {ex.GetType().Name})";
        }
    }

    [PatchFinalizer]
    public static Exception Finalizer(Exception __exception, Player __instance, EFT.Ballistics.DamageInfo damageInfo, EBodyPart bodyPartType, string __state)
    {
        if (__exception == null || _logged >= 20)
        {
            return __exception;
        }

        _logged++;
        try
        {
            var bridge = damageInfo.Player;
            var shooter = bridge == null ? "no shooter" : bridge.iPlayer == null ? "a shooter with no player" : Who(bridge.iPlayer);
            var after = __instance.HealthController == null ? "?" : __instance.HealthController.IsAlive.ToString();
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: a hit threw in the game's damage code: {Who(__instance)} hit in the {bodyPartType} by {shooter}, "
                                            + $"{damageInfo.DamageType} {damageInfo.Damage:0}; {__state ?? "not her"}, alive after {after}. {__exception}");
            if (Along.IsHer(__instance))
            {
                Along.HitThrew();
            }
        }
        catch
        {
            // a diagnostic never adds an error of its own
        }

        return __exception;
    }

    private static string Who(IPlayer player)
    {
        if (player == null)
        {
            return "nobody";
        }

        return Along.IsHer(player) ? "Rhea" : Along.IsMain(player) ? "you"
            : $"{player.Profile?.Info?.Settings?.Role} \"{player.Profile?.Nickname}\"";
    }
}

/// <summary>
/// Diagnostic, with "Detailed log" on. After the two raids that ended in her company, the game stopped on its black
/// screen between the raid and the results (the server had answered). This logs each step of the way back and
/// every scene loaded and unloaded, so the next log shows the step it waits on. It changes nothing.
/// </summary>
public class AlongGameEndTracePatch : ModulePatch
{
    private static bool _scenes;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.OnGameEnd));

    [PatchPrefix]
    public static void Prefix()
    {
        if (!CompanionsPlugin.RaidTrace.Value)
        {
            return;
        }

        CompanionsPlugin.Log.LogInfo("Rhea in raid: back from the raid: the game unloads it");
        if (!_scenes)
        {
            _scenes = true;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, _) => Step($"scene loaded: {scene.name}");
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += scene => Step($"scene unloaded: {scene.name}");
        }
    }

    internal static void Step(string what)
    {
        if (CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"Rhea in raid: back from the raid: {what}");
        }
    }
}

public class AlongSessionResultTracePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.ShowSessionResult));

    [PatchPrefix]
    public static void Prefix() => AlongGameEndTracePatch.Step("the results screens load");
}

public class AlongMainMenuTracePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.ComebackToMainMenu));

    [PatchPrefix]
    public static void Prefix() => AlongGameEndTracePatch.Step("on to the main menu");
}

/// <summary>Counts her hits on others (kills are counted apart), to see in the log whether her aim works.</summary>
public class AlongHitCountPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.ApplyDamageInfo));

    [PatchPostfix]
    public static void Postfix(Player __instance, EFT.Ballistics.DamageInfo damageInfo)
    {
        try
        {
            if (Along.Active && !Along.IsHer(__instance) && Along.IsHer(damageInfo.Player?.iPlayer))
            {
                Along.Hits++;
            }
        }
        catch
        {
            // A count for the log only
        }
    }
}

/// <summary>
/// Where she aims, with "Her aim" on Marksman: the head or the chest, not SAIN's legs and body. SAIN picks the
/// point in a prefix that skips the game's own; this runs after it. Per enemy a fresh pick every 1.5 s: the
/// head two times in five when it is in sight and can be shot, otherwise the chest when it can. When neither
/// can be shot, SAIN's point stands.
/// </summary>
public class AlongAimPartPatch : ModulePatch
{
    private const float PickEvery = 1.5f;
    private const float HeadChance = 0.4f;
    private static readonly System.Collections.Generic.Dictionary<string, (float until, bool head)> Picks =
        new System.Collections.Generic.Dictionary<string, (float, bool)>();

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetVisiblePartToShoot));

    [PatchPostfix]
    public static void Postfix(EnemyInfo __instance, ref UnityEngine.Vector3 __result)
    {
        try
        {
            if (!Along.Active || Along.Aim != HerAim.Marksman || !Along.IsHer(__instance.Owner))
            {
                return;
            }

            if (__instance.Owner.WeaponManager?.UnderbarrelLauncherController?.IsActive == true)
            {
                return;
            }

            var parts = __instance._allParts;
            var id = __instance.Person?.ProfileId;
            if (parts == null || id == null)
            {
                return;
            }

            var now = UnityEngine.Time.time;
            if (!Picks.TryGetValue(id, out var pick) || pick.until < now)
            {
                pick = (now + PickEvery, UnityEngine.Random.value < HeadChance);
                Picks[id] = pick;
            }

            EnemyPart part = null;
            if (pick.head && parts.TryGetValue(BodyPartType.head, out var head) && head.CanShoot
                && __instance._allPartsVision.TryGetValue(BodyPartType.head, out var seen) && seen.Visible)
            {
                part = head;
            }
            else if (parts.TryGetValue(BodyPartType.body, out var body) && body.CanShoot)
            {
                part = body;
            }

            if (part == null)
            {
                return;
            }

            __instance.LastPartToShoot = part;
            __result = part.GetPartPositionWithOffset();
        }
        catch
        {
            // SAIN's point stands
        }
    }

    internal static void Clear() => Picks.Clear();
}

/// <summary>
/// How wide her shot lands, with "Her aim" on Marksman or Sharp. The game adds to a bot's aim offset the angle
/// it swung through onto the target (2 × distance × sin(angle / 2), before spread): at 200 m a 10° turn alone
/// throws a shot up to 14 m either way, and holding the aim only brings that down to a quarter. Her swing
/// counts for <see cref="Along.SwingFactor"/> of that. Spread itself is set as she comes in.
/// </summary>
public class AlongAimSwingPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(BotAimingData), nameof(BotAimingData.CalcTargetOffset));

    [PatchPrefix]
    public static void Prefix(BotAimingData __instance, ref float __1)
    {
        try
        {
            if (Along.Active && Along.Aim != HerAim.SAIN && Along.IsHer(__instance._owner))
            {
                __1 *= Along.SwingFactor;
            }
        }
        catch
        {
            // The game's offset stands
        }
    }
}
