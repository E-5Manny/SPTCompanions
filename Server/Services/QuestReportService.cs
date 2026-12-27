using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Which quests the player has taken or finished, and a note in chat whenever a trader's task is
/// completed (another trader's is held until the player is next home). Fed by <see cref="Patches.QuestCompletePatch"/>.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class QuestReportService(
    ISptLogger<QuestReportService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    SceneService scenes,
    PresenceService presence,
    ProfileHelper profileHelper,
    TemplateTable templateTable,
    LocaleService localeService,
    MailSendService mail)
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

    /// <summary>
    /// The story characters' quests the player can't take yet (level too low, or an earlier quest
    /// still open). The character must not talk about these: they are later parts of the story.
    /// </summary>
    public IReadOnlySet<string> NotYetOffered(string sessionId, int storyStage)
    {
        var locked = new HashSet<string>();
        try
        {
            var pmc = profileHelper.GetPmcProfile(sessionId);
            var level = pmc?.Info?.Level ?? 1;
            var states = Snapshot(sessionId);
            foreach (var job in characters.All.SelectMany(c => c.Jobs))
            {
                // Once the profile has the quest as started or beyond, it was offered
                if (states.TryGetValue(job.QuestId, out var status) && status is not (QuestStatusEnum.Locked or QuestStatusEnum.AvailableAfter))
                {
                    continue;
                }

                if (!templateTable.Quests.TryGetValue(job.QuestId, out var quest))
                {
                    continue;
                }

                if (job.Stage > storyStage)
                {
                    locked.Add(job.QuestId);
                    continue;
                }

                foreach (var condition in quest.Conditions?.AvailableForStart ?? [])
                {
                    var open = condition.ConditionType switch
                    {
                        "Level" => level >= (condition.Value ?? 0),
                        "Quest" => Targets(condition).All(target =>
                            states.TryGetValue(target, out var required) && (condition.Status ?? []).Contains(required)),
                        _ => true,
                    };
                    if (!open)
                    {
                        locked.Add(job.QuestId);
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not work out which tasks are open: {ex.Message}");
        }

        return locked;
    }

    /// <summary>
    /// Takes out of the list the game is about to be sent the quests that wait for a stage of her story the player
    /// hasn't reached (the card's jobs, <c>stage</c>). One the player already has stays. The game asks for the list
    /// again after every raid. Never throws.
    /// </summary>
    public void HoldBack(string sessionId, List<Quest>? offered)
    {
        try
        {
            var states = Snapshot(sessionId);
            var staged = characters.All.SelectMany(c => c.Jobs.Where(j => j.Stage != null && !states.ContainsKey(j.QuestId)).Select(j => (Card: c.Id, Job: j)))
                .Where(s => offered?.Any(q => q.Id.ToString() == s.Job.QuestId) == true).ToList();
            if (staged.Count == 0)
            {
                return;
            }

            var stages = store.WithProfileAsync(sessionId, scope =>
                scope.Data.Companions.Where(c => c.BuiltIn != null).GroupBy(c => c.BuiltIn!).ToDictionary(g => g.Key, g => g.Max(c => c.StoryStage)))
                .GetAwaiter().GetResult();
            var waiting = staged.Where(s => s.Job.Stage > stages.GetValueOrDefault(s.Card)).Select(s => s.Job.QuestId).ToHashSet();
            offered!.RemoveAll(q => waiting.Contains(q.Id.ToString()));
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not work out which of her tasks wait for the story: {ex.Message}");
        }
    }

    private static IEnumerable<string> Targets(QuestCondition condition) =>
        condition.Target == null ? []
        : condition.Target.IsList ? condition.Target.List ?? []
        : condition.Target.Item is { } single ? [single] : [];

    /// <summary>
    /// Called when a raid has been worked through, and when the game starts. Some things a quest can't
    /// be finished without (the card's "lent" list: a pack to leave somewhere, a key to a door). While
    /// such a quest is running and the objective the thing is for is still open, one the player no
    /// longer has is sent again by messenger with her line for it. Never throws.
    /// </summary>
    public void ReplaceLostItems(MongoId sessionId)
    {
        try
        {
            var profile = profileHelper.GetFullProfile(sessionId);
            var pmc = profile?.CharacterData?.PmcData;
            if (pmc?.Quests == null || pmc.Inventory?.Items == null)
            {
                return;
            }

            foreach (var card in characters.All.Where(c => !string.IsNullOrWhiteSpace(c.TraderId) && c.Lent.Count > 0))
            {
                // Still waiting in the messenger counts as having it
                var unclaimed = profile!.DialogueRecords != null && profile.DialogueRecords.TryGetValue(card.TraderId!, out var dialogue)
                    ? (dialogue.Messages ?? []).Where(m => m.RewardCollected != true).SelectMany(m => m.Items?.Data ?? []).Select(i => i.Template.ToString()).ToHashSet()
                    : [];

                foreach (var lent in card.Lent)
                {
                    var state = pmc.Quests.FirstOrDefault(q => q.QId.ToString() == lent.Quest);
                    if (state?.Status is not (QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish)
                        || (state.CompletedConditions ?? []).Contains(lent.Until)
                        || string.IsNullOrWhiteSpace(lent.Line)
                        || unclaimed.Contains(lent.Item)
                        || pmc.Inventory.Items.Any(i => i.Template.ToString() == lent.Item))
                    {
                        continue;
                    }

                    mail.SendDirectNpcMessageToPlayer(sessionId, card.TraderId!, MessageType.MessageWithItems, lent.Line,
                        [new Item { Id = new MongoId(), Template = lent.Item }], ReplacementKeptSeconds, null, null);
                    unclaimed.Add(lent.Item);
                    logger.Info($"[Companions] {card.Name} sent item {lent.Item} again for a quest that needs it.");
                }
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not check for lost quest items: {ex.Message}");
        }
    }

    private const long ReplacementKeptSeconds = 14 * 24 * 3600;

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

            // Her own jobs are handed to her in person; another trader's was settled out there, and
            // she hears about it when the player is next home
            var hers = characters.All.Any(c => !string.IsNullOrWhiteSpace(c.TraderId) && c.TraderId == quest.TraderId.ToString());

            _ = store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                characters.EnsureSeeded(scope);
                scenes.QueueForQuest(scope, questId.ToString());
                if (config.PostQuestChatNote && scope.Find(scope.Data.ActiveCompanionId) is { } active)
                {
                    var message = new ChatMessage
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Role = ChatRoles.Event,
                        Text = note,
                        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    };
                    if (hers)
                    {
                        scope.Chat(active.Id).Messages.Add(message);
                        scope.MarkChatDirty(active.Id);
                    }
                    else
                    {
                        presence.Hold(scope, active, message);
                    }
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
