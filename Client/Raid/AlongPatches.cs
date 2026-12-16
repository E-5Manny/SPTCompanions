using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.UI;
using HarmonyLib;
using SPT.Reflection.Patching;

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

            if (!group.Enemies.ContainsKey(bot) && group.IsPlayerEnemy(bot))
            {
                group.AddEnemy(bot, EBotEnemyCause.initial);
            }

            if (!__result.Enemies.ContainsKey(her) && __result.IsPlayerEnemy(her))
            {
                __result.AddEnemy(her, EBotEnemyCause.initial);
            }

            // Hostile to the player (a same-side PMC included): hers too
            Along.ShareEnemies(__result, "came in");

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
        if (!__result || Along.Bot == null || !Along.IsMain(person) || __instance == Along.Group)
        {
            return;
        }

        try
        {
            Along.ShareEnemies(__instance, "turned on you");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: sharing an enemy: {ex.Message}");
        }
    }
}

/// <summary>
/// Diagnostic. In the raids with her the game's own hit code threw now and then (Player.ApplyDamageInfo,
/// a NullReferenceException with no frame of its own), which stops it before the one hit learns who shot it.
/// This logs who was hit and by whom when that happens, and changes nothing: the error goes on as before.
/// </summary>
public class AlongHitErrorPatch : ModulePatch
{
    private static int _logged;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.ApplyDamageInfo));

    [PatchFinalizer]
    public static Exception Finalizer(Exception __exception, Player __instance, EFT.Ballistics.DamageInfo damageInfo, EBodyPart bodyPartType)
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
            CompanionsPlugin.Log.LogWarning($"Rhea in raid: a hit threw in the game's damage code: {Who(__instance)} hit in the {bodyPartType} by {shooter}, "
                                            + $"{damageInfo.DamageType} {damageInfo.Damage:0}, {__exception.GetType().Name}: {__exception.Message}");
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
