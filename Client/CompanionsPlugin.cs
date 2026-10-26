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
public class CompanionsPlugin : BaseUnityPlugin
{
    public const string Guid = "com.e4manny.rheacompanion";
    public const string Version = "1.0.0";

    internal static ManualLogSource Log;
    internal static ConfigEntry<KeyboardShortcut> OpenShortcut;
    internal static ConfigEntry<bool> ShowMenuButton;
    internal static ConfigEntry<bool> ShowTaskBarButton;
    internal static ConfigEntry<bool> ShowChatBubble;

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

    private void Update()
    {
        MenuHooks.SyncWithMenu();
        TaskBarHooks.Sync();
        AttentionBubble.Tick();
        CraftSpeed.Tick();
        Travel.Tick();
        KitScreen.Tick();
        HideoutCatHooks.Tick();

        if (OpenShortcut.Value.IsDown() && MenuHooks.IsMainMenuVisible && !CompanionScreen.IsOpen)
        {
            CompanionScreen.Open();
        }
    }
}
