using System;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using BepInEx.Configuration;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using SPTCompanions.Client.Net;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// Tarkin's Hideout Cat, another client mod: a cat that lives in the hideout once the Nutrition unit
/// is built. She only ever mentions it when that mod is loaded, so the server is told so (with the
/// coat in the mod's settings) each time the menus come up, and is told when the player pets the cat.
/// Nothing of that mod is needed to build or run this one: its cat is found by name.
/// </summary>
public static class HideoutCatHooks
{
    public const string CatGuid = "com.tarkin.hideoutcat";

    private static bool _wasInMenus;
    private static bool _asking;
    private static DateTime _lastPet;

    internal static bool Present => IL2CPPChainloader.Instance.Plugins.ContainsKey(CatGuid);

    /// <summary>At start: hooks the cat's "Pet" when the mod is there.</summary>
    internal static void Init()
    {
        if (!Present)
        {
            return;
        }

        try
        {
            new CatPetPatch().Enable();
            CompanionsPlugin.Log.LogInfo("Hideout cat: found, she can meet it.");
        }
        catch (Exception ex)
        {
            // She still knows the cat is there; she just never hears about it being petted
            CompanionsPlugin.Log.LogWarning($"Hideout cat: couldn't hook petting it: {ex.Message}");
        }
    }

    /// <summary>Called every frame: tells the server once each time the menus come back.</summary>
    internal static void Tick()
    {
        var inMenus = TaskBarHooks.Found ? TaskBarHooks.Visible : MenuHooks.IsMainMenuVisible;
        if (inMenus && !_wasInMenus && !_asking)
        {
            Report();
        }

        _wasInMenus = inMenus;
    }

    private static async void Report()
    {
        _asking = true;
        try
        {
            await CompanionApi.CatReport(Present, Present ? Coat() : null);
        }
        catch (ApiException)
        {
            // An older server mod: she just doesn't know about the cat
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Hideout cat: {ex}");
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>The coat set in the cat mod's settings ("Grey", "Orange", ...), or null.</summary>
    private static string Coat()
    {
        try
        {
            var config = (IL2CPPChainloader.Instance.Plugins[CatGuid].Instance as BasePlugin)?.Config;
            return config?[new ConfigDefinition("Cat", "Coat")]?.BoxedValue?.ToString();
        }
        catch
        {
            return null;
        }
    }

    internal static async void Petted()
    {
        // The cat purrs on for a while; one pet is one pet
        if (DateTime.UtcNow - _lastPet < TimeSpan.FromSeconds(10))
        {
            return;
        }

        _lastPet = DateTime.UtcNow;
        try
        {
            await CompanionApi.CatPetted();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Hideout cat: couldn't say it was petted: {ex.Message}");
        }
    }
}

/// <summary>The player petted the cat (its "Pet" interaction in the hideout).</summary>
public class CatPetPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(AccessTools.TypeByName("HideoutCat.CatData.Cat"), "Pet");

    [PatchPostfix]
    private static void Postfix() => HideoutCatHooks.Petted();
}
