using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace SPTCompanions.Client.Raid;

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
