using System;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// For marking where her scenes happen, and where she stands in the hideout: a key writes where the player stands to
/// BepInEx/RheaSpots.log. In the hideout she takes that place at once, to see how it looks.
/// </summary>
internal static class SpotNotes
{
    private static int _count;

    internal static void Tick()
    {
        var key = CompanionsPlugin.SpotKey.Value;
        if (key.MainKey == KeyCode.None || !(key.Modifiers.Any() ? key.IsDown() : Input.GetKeyDown(key.MainKey))
            || !Singleton<GameWorld>.Instantiated)
        {
            return;
        }

        try
        {
            var world = Singleton<GameWorld>.Instance;
            var main = world.MainPlayer;
            if (main == null)
            {
                return;
            }

            _count++;
            var at = main.Position;
            var line = FormattableString.Invariant(
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  #{_count}  {world.LocationId}  x {at.x:0.00}  y {at.y:0.00}  z {at.z:0.00}  facing {main.Rotation.x:0}");
            File.AppendAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "RheaSpots.log"), line + Environment.NewLine);
            CompanionsPlugin.Log.LogInfo($"Spot noted: {line}");
            var hers = World.HideoutRhea.TryStandAt(at, main.Rotation.x);
            EFT.Communications.NotificationManager.DisplayMessageNotification(
                hers == null ? $"Spot #{_count} noted." : $"Spot #{_count} noted. {hers}");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Couldn't note the spot: {ex.Message}");
            EFT.Communications.NotificationManager.DisplayWarningNotification("Couldn't note the spot (see LogOutput.log).");
        }
    }
}
