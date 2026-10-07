using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Which quests the player has taken or finished, and a note in chat whenever a trader's task is
/// completed. Fed by <see cref="Patches.QuestCompletePatch"/>.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class QuestReportService(
    ISptLogger<QuestReportService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    SceneService scenes,
    ProfileHelper profileHelper,
    TemplateTable templateTable,
    LocaleService localeService)
{
    /// <summary>Quest id -> status for every quest the profile has touched. Empty when there is no character yet.</summary>
    public IReadOnlyDictionary<string, QuestStatusEnum> Snapshot(string sessionId)
    {
        try
        {
            var quests = profileHelper.GetPmcProfile(sessionId)?.Quests;
            var result = new Dictionary<string, QuestStatusEnum>();
            foreach (var quest in quests ?? [])
            {
                result[quest.QId.ToString()] = quest.Status;
            }

            return result;
        }
        catch
        {
            return new Dictionary<string, QuestStatusEnum>();
        }
    }

    /// <summary>Called from the quest patch. Never throws: a failure here must not break turning in a quest.</summary>
    public void RecordCompletion(MongoId sessionId, MongoId questId)
    {
        try
        {
            // Daily and weekly tasks aren't in the quest templates; they would only be noise here
            if (!templateTable.Quests.TryGetValue(questId, out var quest))
            {
                return;
            }

            var locale = localeService.GetLocaleDb("en");
            var name = locale.GetValueOrDefault($"{questId} name") ?? quest.QuestName ?? "a task";
            var trader = locale.GetValueOrDefault($"{quest.TraderId} Nickname") ?? "a trader";
            var note = $"Task completed for {trader}: {name}.";

            _ = store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                characters.EnsureSeeded(scope);
                scenes.QueueForQuest(scope, questId.ToString());
                if (config.PostQuestChatNote && scope.Find(scope.Data.ActiveCompanionId) is { } active)
                {
                    scope.Chat(active.Id).Messages.Add(new ChatMessage
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Role = ChatRoles.Event,
                        Text = note,
                        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    });
                    scope.MarkChatDirty(active.Id);
                }
            });

            logger.Info($"[Companions] {note}");
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not record the completed task: {ex.Message}");
        }
    }
}
