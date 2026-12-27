using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTCompanions.Server.Patches;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server;

/// <summary>Entry point: loads traits, hooks raid end, and reports AI configuration status.</summary>
[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public class CompanionsMod(
    ISptLogger<CompanionsMod> logger,
    TraitCatalog traits,
    LlmClient llm,
    CompanionStore store,
    CharacterCatalog characters,
    EndLocalRaidPatch endRaidPatch,
    HideoutUpgradePatch hideoutPatch,
    QuestCompletePatch questPatch,
    QuestStagePatch questStagePatch,
    GameStartPatch gameStartPatch,
    CraftSpeedPatch craftSpeedPatch,
    RaidStartPatch raidStartPatch,
    TravelPatches travelPatches) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        traits.Load();

        try
        {
            endRaidPatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Raid debriefs disabled, could not hook raid end: {ex.Message}");
        }

        try
        {
            hideoutPatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Hideout notes disabled, could not hook hideout upgrades: {ex.Message}");
        }

        try
        {
            questPatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Task notes disabled, could not hook quest completion: {ex.Message}");
        }

        try
        {
            questStagePatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Her later tasks won't wait for the story, could not hook the task list: {ex.Message}");
        }

        try
        {
            gameStartPatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Loot runs disabled, could not hook game start: {ex.Message}");
        }

        try
        {
            craftSpeedPatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Her work won't speed up crafts, could not hook the hideout's timers: {ex.Message}");
        }

        try
        {
            raidStartPatch.Enable();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Raids won't set her clock by their time of day, could not hook raid start: {ex.Message}");
        }

        if (travelPatches.Enable() is { Count: > 0 } failed)
        {
            logger.Warning($"[Companions] Travel is incomplete, could not hook: {string.Join(", ", failed)}");
        }

        if (characters.All.Count == 0)
        {
            logger.Warning("[Companions] No character cards found in the mod. Built-in characters are unavailable.");
        }

        Directory.CreateDirectory(store.RootFolder);

        var problem = llm.GetConfigurationProblem();
        if (problem == null)
        {
            logger.Success($"[Companions] {new ModMetadata().Version} loaded. AI: {llm.ProviderName}.");
        }
        else
        {
            logger.Warning($"[Companions] {new ModMetadata().Version} loaded, but AI chat is off: {problem}");
        }

        return Task.CompletedTask;
    }
}
