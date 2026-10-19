using System;
using System.Collections.Generic;
using System.Reflection;
using EFT.Hideout;
using HarmonyLib;
using SPT.Reflection.Patching;
using SPTCompanions.Client.Net;
using UnityEngine;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// While she works at a hideout area, crafts there run faster. The game runs its own craft timers
/// (the server only keeps the numbers), so the client is told the same speed the server uses and
/// sets it on that area's producers. The game sets every producer's speed itself when the hideout is
/// set up and whenever the power changes (<c>ProductionController.EnergySupplyChanged</c>); her
/// factor goes on top of that, and to change it the game is simply asked to set the speeds again.
/// </summary>
public static class CraftSpeed
{
    private static readonly FieldInfo AreaProducersField = AccessTools.Field(typeof(ProductionController), "_areaProducers");

    private static ProductionController _controller;
    private static bool? _energy;
    private static int _area = -1;
    private static float _speed = 1f;
    private static bool _wasInMenus;
    private static bool _asking;

    private static bool InMenus => TaskBarHooks.Found ? TaskBarHooks.MenusAvailable : MenuHooks.IsMainMenuVisible;

    /// <summary>Called every frame: asks the server once each time the menus come back (game start, after a raid).</summary>
    internal static void Tick()
    {
        var inMenus = InMenus;
        if (inMenus && !_wasInMenus && !_asking)
        {
            Ask();
        }

        _wasInMenus = inMenus;
    }

    /// <summary>Asks the server again, after something outside the chat may have changed her work.</summary>
    internal static void Refresh()
    {
        if (!_asking)
        {
            Ask();
        }
    }

    private static async void Ask()
    {
        _asking = true;
        try
        {
            Apply(await CompanionApi.PresenceState(""));
        }
        catch (ApiException)
        {
            // An older server mod, or no story character: crafts keep their own speed
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Her work: {ex}");
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>Takes the speed from what the server said she is doing.</summary>
    internal static void Apply(PresenceResponse presence)
    {
        if (presence == null)
        {
            return;
        }

        var area = presence.CraftSpeed > 1 ? presence.CraftArea : -1;
        var speed = area >= 0 ? (float)presence.CraftSpeed : 1f;
        if (area == _area && Mathf.Approximately(speed, _speed))
        {
            return;
        }

        _area = area;
        _speed = speed;

        // The game puts every speed back to its own value and the postfix adds hers
        if (_controller != null && _energy is { } on)
        {
            _controller.EnergySupplyChanged(on);
        }
    }

    /// <summary>After the game has set the speeds: hers on top, for her area's producers.</summary>
    internal static void Boost(ProductionController controller, bool isEnergyOn)
    {
        _controller = controller;
        _energy = isEnergyOn;
        if (_area < 0 || _speed <= 1f || !(AreaProducersField?.GetValue(controller) is IDictionary<AreaData, List<ItemsProducerBase>> areas))
        {
            return;
        }

        var boosted = 0;
        foreach (var producers in areas.Values)
        {
            foreach (var producer in producers)
            {
                if (producer != null && (int)producer.AreaType == _area)
                {
                    producer.ProductionSpeedCoefficient *= _speed;
                    boosted++;
                }
            }
        }

        CompanionsPlugin.Log.LogInfo($"Her work: crafts in hideout area {_area} run x{_speed:0.00} ({boosted} producer(s), power {(isEnergyOn ? "on" : "off")}).");
    }
}

public class ProductionEnergyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ProductionController), nameof(ProductionController.EnergySupplyChanged));

    [PatchPostfix]
    public static void Postfix(ProductionController __instance, bool isEnergyOn)
    {
        try
        {
            CraftSpeed.Boost(__instance, isEnergyOn);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Her work: {ex}");
        }
    }
}
