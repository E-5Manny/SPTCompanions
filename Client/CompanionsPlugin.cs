using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using SPT.Reflection.Patching;
using SPTCompanions.Client.Patches;
using SPTCompanions.Client.UI;
using UnityEngine;

namespace SPTCompanions.Client;

[BepInPlugin(Guid, "Rhea Companion", Version)]
[BepInDependency("com.SPT.core", BepInDependency.DependencyFlags.HardDependency)]
[BepInDependency(HideoutCatHooks.CatGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Raid.Follow.BigBrainGuid, BepInDependency.DependencyFlags.SoftDependency)]
public class CompanionsPlugin : BaseUnityPlugin
{
    public const string Guid = "com.e4manny.rheacompanion";
    public const string Version = "1.0.0";

    internal static ManualLogSource Log;
    internal static ConfigEntry<KeyboardShortcut> OpenShortcut;
    internal static ConfigEntry<bool> ShowMenuButton;
    internal static ConfigEntry<bool> ShowTaskBarButton;
    internal static ConfigEntry<bool> ShowChatBubble;
    internal static ConfigEntry<bool> RaidReshape;
    internal static ConfigEntry<bool> RaidOrbit;
    internal static ConfigEntry<bool> RaidFollow;
    internal static ConfigEntry<bool> RaidTrace;

    /// <summary>Folder players drop their own portrait images into.</summary>
    internal static string PortraitFolder { get; private set; }

    private void Awake()
    {
        Log = Logger;

        OpenShortcut = Config.Bind("General", "Open Companions", new KeyboardShortcut(KeyCode.F7),
            "Opens the Companions screen from the main menu.");
        ShowMenuButton = Config.Bind("General", "Show menu button", true,
            "Adds a COMPANIONS button next to the other main menu buttons.");
        ShowTaskBarButton = Config.Bind("General", "Show taskbar button", true,
            "Adds a COMPANIONS tab to the bottom taskbar, next to HIDEOUT.");

        ShowChatBubble = Config.Bind("General", "Show chat bubble", true,
            "Shows a chat bubble over the menus when a story character is waiting to talk to you. Click it to open the conversation.");

        RaidReshape = Config.Bind("Rhea in raid", "Fem Reshape her like a player", false,
            "With Fem Reshape Everything: her body is reshaped like another player's. Off: Fem Reshape treats her as any PMC bot. "
            + "On, the game crashed as she came in (2026-12-15), so it is off by default.");
        RaidOrbit = Config.Bind("Rhea in raid", "Keep her out of ORBIT", true,
            "With ORBIT: she is kept out of its squads and never put to sleep. Off: ORBIT handles her as any bot.");
        RaidFollow = Config.Bind("Rhea in raid", "She follows you", true,
            "Off (for testing): she doesn't follow you and acts as any PMC bot on your side.");
        RaidTrace = Config.Bind("Rhea in raid", "Detailed log", true,
            "Writes each step of her first 30 seconds in a raid to the log, to find out what went wrong if something does.");

        var pluginFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? BepInEx.Paths.PluginPath;
        PortraitFolder = Path.Combine(pluginFolder, "Portraits");
        Directory.CreateDirectory(PortraitFolder);

        new MenuScreenAwakePatch().Enable();
        new MenuTaskBarAwakePatch().Enable();
        new InputBlockPatch().Enable();
        try
        {
            new ProductionEnergyPatch().Enable();
        }
        catch (Exception ex)
        {
            // Crafts only keep their own speed
            Log.LogWarning($"Couldn't hook the hideout's craft timers: {ex.Message}");
        }

        try
        {
            new RaidStartedPatch().Enable();
        }
        catch (Exception ex)
        {
            // Only the story's touches to the maps are lost
            Log.LogWarning($"Couldn't hook the start of a raid: {ex.Message}");
        }

        // Travel: each hook on its own, so one the game has changed doesn't take the others with it
        Hook(new TraderScreenOpenPatch(), "the trader screen");
        Hook(new MerchantsListPostPatch(), "the traders' overview");
        Hook(new PostTradeClosedPatch(), "the trader screen closing");
        Hook(new NewItemsInBagsPatch(), "items a trade puts in a bag");
        Hook(new MapSelectPatch(), "the map select");
        Hook(new RoadMapShownPatch(), "the roads on the map select");
        Hook(new RoadMapSelectedPatch(), "the map select's walk button");
        Hook(new ScavSidePatch(), "the Scav side");
        Hook(new NoStashAwayPatch(), "the character screen");
        Hook(new CarriedAutoFillPatch(), "the trade screen's auto fill");
        Hook(new CarriedMoneyPatch(), "the trade screen's money");
        Hook(new CarriedTradeGridsPatch(), "the trade screen's gear");
        Hook(new CarriedTradeGridsClosePatch(), "the trade screen closing");
        Hook(new QuestHandoverItemsPatch(), "the items a task hand-in offers");
        Hook(new QuestHandoverWeaponsPatch(), "the guns a task hand-in offers");
        Hook(new QuestHandoverMoneyButtonPatch(), "a task's money hand-in button");
        Hook(new FleaSearchAwayPatch(), "the flea market's searches");
        Hook(new FleaOfferAwayPatch(), "an item's flea market offer");
        Hook(new TraderTasksOnlyPatch(), "a trader open for tasks only");
        Hook(new QuestHandoverElsewherePatch(), "hand-ins with a trader who isn't here");
        Hook(new InsurersTasksOnlyPatch(), "the insurers list");
        Hook(new SkipInsuranceWithNoInsurersPatch(), "the insurance screen with nobody to insure with");
        Hook(new RepairersTasksOnlyPatch(), "the repairers list");

        HideoutCatHooks.Init();

        // Rhea in raid: each hook on its own; without the death and raid-end hooks she isn't asked for
        Raid.Follow.Register();
        var raidHooks = HookRaid(new Raid.AlongKillPatch(), "her going down")
                        & HookRaid(new Raid.AlongNoCreditPatch(), "nobody credited with her")
                        & HookRaid(new Raid.AlongPatchUpPatch(), "patching her up")
                        & HookRaid(new Raid.AlongRaidStopPatch(), "the raid's end (her report)");
        HookRaid(new Raid.AlongGroupEnemyPatch(), "her group's enemies");
        HookRaid(new Raid.AlongMemoryEnemyPatch(), "her memory's enemies");
        HookRaid(new Raid.AlongNewGroupPatch(), "bots that spawn after her");
        HookRaid(new Raid.AlongPreloadPatch(), "loading her while the raid loads");
        HookRaid(new Raid.AlongSharedEnemyPatch(), "your enemies are hers");
        HookRaid(new Raid.AlongKillCountPatch(), "her kill count");
        HookRaid(new Raid.AlongHitErrorPatch(), "logging hits that throw");
        HookRaid(new Raid.AlongGameEndTracePatch(), "logging the way back from a raid");
        HookRaid(new Raid.AlongSessionResultTracePatch(), "logging the results screens");
        HookRaid(new Raid.AlongMainMenuTracePatch(), "logging the return to the menu");
        if (!raidHooks)
        {
            Raid.Follow.Disable("a game hook she needs failed");
        }

        Log.LogInfo($"Companions {Version} loaded");
    }

    private static void Hook(ModulePatch patch, string what)
    {
        try
        {
            patch.Enable();
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Travel: couldn't hook {what}: {ex.Message}");
        }
    }

    private static bool HookRaid(ModulePatch patch, string what)
    {
        try
        {
            patch.Enable();
            return true;
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Rhea in raid: couldn't hook {what}: {ex.Message}");
            return false;
        }
    }

    private void Update()
    {
        MenuHooks.SyncWithMenu();
        TaskBarHooks.Sync();
        AttentionBubble.Tick();
        CraftSpeed.Tick();
        Travel.Tick();
        KitScreen.Tick();
        HideoutCatHooks.Tick();
        Raid.Along.Tick();

        if (OpenShortcut.Value.IsDown() && MenuHooks.IsMainMenuVisible && !CompanionScreen.IsOpen)
        {
            CompanionScreen.Open();
        }
    }
}
