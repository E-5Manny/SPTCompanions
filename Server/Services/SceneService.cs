using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Runs scripted scenes: starts the one that is due, walks it as the player picks replies, and
/// remembers what they chose. Everything here is deterministic; no model is involved. Call only
/// inside a profile scope.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class SceneService(CharacterCatalog characters, CompanionConfig config)
{
    /// <summary>The replies the player can pick right now, or null when no scene is waiting on them.</summary>
    public SceneView? Current(CompanionStore.ProfileScope scope, Companion companion)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null || !scope.Data.Story.TryGetValue(card.Id, out var progress) || progress.ActiveScene == null)
        {
            return null;
        }

        if (!card.Scenes.TryGetValue(progress.ActiveScene, out var scene)
            || progress.ActiveNode == null
            || !scene.Nodes.TryGetValue(progress.ActiveNode, out var node)
            || node.Choices.Count == 0)
        {
            // The scene was changed or removed by an update: drop it rather than strand the player
            progress.ActiveScene = null;
            progress.ActiveNode = null;
            scope.MarkDataDirty();
            return null;
        }

        return new SceneView
        {
            SceneId = scene.Id,
            NodeId = progress.ActiveNode,
            Choices = node.Choices.Select((c, i) => new SceneChoiceView { Id = i.ToString(), Text = c.Text }).ToList(),
        };
    }

    /// <summary>
    /// Starts the next scene that is due, if none is running, by posting the character's opening
    /// lines. Returns true when it did.
    /// </summary>
    public bool Begin(
        CompanionStore.ProfileScope scope,
        Companion companion,
        ChatLog chat,
        PlayerContext player,
        IReadOnlyDictionary<string, QuestStatusEnum> quests,
        bool together = false)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null || card.Scenes.Count == 0)
        {
            return false;
        }

        var progress = Progress(scope, card);
        if (progress.ActiveScene != null)
        {
            return false;
        }

        var scene = Due(scope, card, companion, progress, chat, quests, together);
        if (scene == null)
        {
            return false;
        }

        if (scene.Trigger.On == SceneTriggers.Arrive && scope.Data.Travel is { } trip)
        {
            trip.PlaceScene = true;
        }

        progress.Queued.Remove(scene.Id);
        Play(scope, card, scene, scene.Start, progress, companion, chat, player, new ScenePlay());
        scope.MarkDataDirty();
        scope.MarkChatDirty(companion.Id);
        return true;
    }

    /// <summary>
    /// The scene the character has for the player right now: one waiting on a reply, or one that would
    /// start if the chat were opened. Null when there is none. Starts nothing.
    /// </summary>
    public string? Waiting(
        CompanionStore.ProfileScope scope,
        Companion companion,
        ChatLog chat,
        IReadOnlyDictionary<string, QuestStatusEnum> quests,
        bool together = false)
    {
        if (Current(scope, companion) is { } open)
        {
            return open.SceneId;
        }

        var card = characters.Get(companion.BuiltIn);
        return card == null || card.Scenes.Count == 0 ? null : Due(scope, card, companion, Progress(scope, card), chat, quests, together)?.Id;
    }

    /// <summary>The scene that starts the next time the chat is opened, or null.</summary>
    private StoryScene? Due(
        CompanionStore.ProfileScope scope,
        CharacterCard card,
        Companion companion,
        StoryProgress progress,
        ChatLog chat,
        IReadOnlyDictionary<string, QuestStatusEnum> quests,
        bool together = false)
    {
        // Out on a trip together only a talk by the fire plays, or what the place they are at means to her;
        // the rest wait for home
        if (together)
        {
            progress.Queued.RemoveAll(id => progress.Done.Contains(id) || !card.Scenes.ContainsKey(id));
            return progress.Queued.Select(id => card.Scenes[id]).FirstOrDefault(s => SceneTriggers.ByFire(s.Trigger.On))
                   ?? AtPlace(scope, card, companion, progress, quests);
        }

        // A scene that was added after its quest had already been turned in is still owed
        Queue(scope, card, s => s.Trigger.On == SceneTriggers.QuestCompleted
                                && s.Trigger.Quest != null
                                && quests.GetValueOrDefault(s.Trigger.Quest) == QuestStatusEnum.Success);

        progress.Queued.RemoveAll(id => progress.Done.Contains(id) || !card.Scenes.ContainsKey(id));
        return progress.Queued.Select(id => card.Scenes[id]).FirstOrDefault(s => !SceneTriggers.OnTrip(s.Trigger.On)) is { } queued
            ? queued
            : chat.Messages.All(m => m.Role == ChatRoles.Event)
                ? card.Scenes.Values.FirstOrDefault(s => s.Trigger.On == SceneTriggers.FirstMeeting && !progress.Done.Contains(s.Id))
                : null;
    }

    /// <summary>The scene about the place the two of them are at, when one fits her stage and none has begun this visit.</summary>
    private StoryScene? AtPlace(CompanionStore.ProfileScope scope, CharacterCard card, Companion companion, StoryProgress progress,
        IReadOnlyDictionary<string, QuestStatusEnum> quests)
    {
        if (scope.Data.Travel is not { At: { } at, Road: null, PlaceScene: false })
        {
            return null;
        }

        var stage = companion.StoryStage;
        return card.Scenes.Values
            .Where(s => s.Trigger.On == SceneTriggers.Arrive && string.Equals(s.Trigger.Place, at, StringComparison.OrdinalIgnoreCase)
                        && Fits(s, stage, progress, quests)
                        // One with its spots marked waits for the raid, where it happens
                        && !(RaidScenes && s.InRaid))
            .OrderBy(s => s.Trigger.Stage ?? 0).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    private bool RaidScenes => config.EnableRaidScenes && config.EnableRaidCompanion;

    private static bool Fits(StoryScene scene, int stage, StoryProgress progress, IReadOnlyDictionary<string, QuestStatusEnum> quests) =>
        !progress.Done.Contains(scene.Id)
        && (scene.Trigger.Stage ?? 0) <= stage && stage <= (scene.Trigger.Until ?? 99)
        && (scene.Trigger.After == null || progress.Done.Contains(scene.Trigger.After))
        && (scene.Trigger.Quest == null
            || quests.GetValueOrDefault(scene.Trigger.Quest) is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish);

    // ---------- in the raid ----------

    /// <summary>
    /// The scenes she has for a raid at <paramref name="place"/>, played there and then at their spots. One left
    /// half-way comes alone: nothing else starts until it is over.
    /// </summary>
    public List<RaidSceneView> ForRaid(CompanionStore.ProfileScope scope, Companion companion, string place, IReadOnlyDictionary<string, QuestStatusEnum> quests)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null || !RaidScenes)
        {
            return [];
        }

        var progress = Progress(scope, card);
        var here = card.Scenes.Values
            .Where(s => s.Trigger.On == SceneTriggers.Arrive && s.InRaid && string.Equals(s.Trigger.Place, place, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (Current(scope, companion) is { } open)
        {
            return here.Where(s => s.Id == open.SceneId)
                .Select(s => new RaidSceneView { Id = s.Id, Spot = LastSpot(s, open.NodeId), Resume = true }).ToList();
        }

        return here.Where(s => Fits(s, companion.StoryStage, progress, quests))
            .OrderBy(s => s.Trigger.Stage ?? 0).ThenBy(s => s.Id, StringComparer.Ordinal)
            .Select(s => new RaidSceneView { Id = s.Id, Spot = s.Spots[s.Nodes[s.Start].Spot!] }).ToList();
    }

    /// <summary>
    /// Starts one of <see cref="ForRaid"/>'s scenes, or goes on with the one left half-way (her last line again,
    /// not posted twice).
    /// </summary>
    public ScenePlay BeginInRaid(CompanionStore.ProfileScope scope, Companion companion, ChatLog chat, PlayerContext player, string place, string? sceneId,
        IReadOnlyDictionary<string, QuestStatusEnum> quests)
    {
        var due = ForRaid(scope, companion, place, quests).FirstOrDefault(s => s.Id == sceneId)
                  ?? throw new ChatException("That moment has passed.", "scene_stale");
        var card = characters.Get(companion.BuiltIn)!;
        var scene = card.Scenes[due.Id];
        var progress = Progress(scope, card);
        var play = new ScenePlay();
        if (due.Resume)
        {
            play.Messages.Add(Line(ChatRoles.Companion, scene.Nodes[progress.ActiveNode!].TextFor(player.Side), companion, player));
            play.Spots.Add(due.Spot);
            return play;
        }

        if (scope.Data.Travel is { } trip && string.Equals(trip.At, place, StringComparison.OrdinalIgnoreCase))
        {
            trip.PlaceScene = true;
        }

        Play(scope, card, scene, scene.Start, progress, companion, chat, player, play);
        scope.MarkDataDirty();
        scope.MarkChatDirty(companion.Id);
        return play;
    }

    /// <summary>The spot a node is played at: its own, or that of the nearest node leading to it that names one.</summary>
    private static SceneSpot? LastSpot(StoryScene scene, string nodeId)
    {
        var seen = new HashSet<string>();
        var todo = new Queue<string>([nodeId]);
        while (todo.TryDequeue(out var id))
        {
            if (!seen.Add(id) || !scene.Nodes.TryGetValue(id, out var node))
            {
                continue;
            }

            if (node.Spot != null && scene.Spots.TryGetValue(node.Spot, out var spot))
            {
                return spot;
            }

            foreach (var (from, _) in scene.Nodes.Where(n => n.Value.Next == id || n.Value.Choices.Any(c => c.Next == id)))
            {
                todo.Enqueue(from);
            }
        }

        return null;
    }

    /// <summary>Applies the reply the player picked and returns the new messages (theirs, then the character's).</summary>
    public ScenePlay Choose(CompanionStore.ProfileScope scope, Companion companion, ChatLog chat, PlayerContext player, SceneChooseRequest request)
    {
        var card = characters.Get(companion.BuiltIn);
        var progress = card == null ? null : Progress(scope, card);
        if (card == null
            || progress?.ActiveScene == null
            || progress.ActiveScene != request.SceneId
            || progress.ActiveNode != request.NodeId
            || !card.Scenes.TryGetValue(progress.ActiveScene, out var scene)
            || !scene.Nodes.TryGetValue(progress.ActiveNode!, out var node))
        {
            throw new ChatException("That moment has passed.", "scene_stale");
        }

        if (!int.TryParse(request.ChoiceId, out var index) || index < 0 || index >= node.Choices.Count)
        {
            throw new ChatException("That isn't one of the replies.", "scene_stale");
        }

        var choice = node.Choices[index];
        var added = new ScenePlay();
        added.Messages.Add(Line(ChatRoles.User, choice.Text, companion, player));
        added.Spots.Add(null);
        chat.Messages.Add(added.Messages[0]);

        foreach (var flag in choice.Flags.Where(f => !progress.Flags.Contains(f)))
        {
            progress.Flags.Add(flag);
        }

        Play(scope, card, scene, choice.Next, progress, companion, chat, player, added);
        scope.MarkDataDirty();
        scope.MarkChatDirty(companion.Id);
        return added;
    }

    /// <summary>A quest was turned in: line up the scenes that answer it, for when the player next opens the chat.</summary>
    public void QueueForQuest(CompanionStore.ProfileScope scope, string questId)
    {
        foreach (var card in characters.All)
        {
            Queue(scope, card, s => s.Trigger.On == SceneTriggers.QuestCompleted && s.Trigger.Quest == questId);
        }
    }

    /// <summary>
    /// A hideout area reached a new level: line up the scene about that level. A scene describes what
    /// the area looks like at its own level, so one for a level that was skipped or is already past is never played.
    /// </summary>
    public void QueueForHideout(CompanionStore.ProfileScope scope, HideoutAreas area, int level)
    {
        foreach (var card in characters.All)
        {
            Queue(scope, card, s => s.Trigger.On == SceneTriggers.HideoutArea
                                    && string.Equals(s.Trigger.Area, area.ToString(), StringComparison.OrdinalIgnoreCase)
                                    && level == (s.Trigger.Level ?? 1));
        }
    }

    /// <summary>Something with no details of its own happened (the hideout cat turned up): line up the scenes that answer it.</summary>
    public void QueueFor(CompanionStore.ProfileScope scope, CharacterCard card, string trigger) =>
        Queue(scope, card, s => s.Trigger.On == trigger);

    /// <summary>
    /// Lines up the next talk by the fire that fits her stage and hasn't been played, in the order the scenes
    /// sort by id. Returns its id, or null when none is left (or one is already lined up or under way).
    /// </summary>
    public string? QueueFire(CompanionStore.ProfileScope scope, CharacterCard card, int stage)
    {
        var progress = Progress(scope, card);
        var next = NextFire(scope, card, stage);
        if (next == null)
        {
            return null;
        }

        progress.Queued.Add(next.Id);
        scope.MarkDataDirty();
        return next.Id;
    }

    /// <summary>The fire scene that fits her stage and hasn't been played, when none is lined up or under way; null otherwise.</summary>
    public StoryScene? NextFire(CompanionStore.ProfileScope scope, CharacterCard card, int stage)
    {
        var progress = Progress(scope, card);
        var fires = card.Scenes.Values.Where(s => s.Trigger.On == SceneTriggers.Fire).ToList();
        if (fires.Any(s => progress.Queued.Contains(s.Id) || progress.ActiveScene == s.Id))
        {
            return null;
        }

        return fires.Where(s => !progress.Done.Contains(s.Id) && (s.Trigger.Stage ?? 0) <= stage && stage <= (s.Trigger.Until ?? 99))
            .OrderBy(s => s.Trigger.Stage ?? 0).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>The scenes about a thing by the fire that fit her stage and haven't been played or lined up, by id.</summary>
    public List<StoryScene> ItemScenes(CompanionStore.ProfileScope scope, CharacterCard card, int stage)
    {
        var progress = Progress(scope, card);
        return card.Scenes.Values
            .Where(s => s.Trigger.On == SceneTriggers.Item && !progress.Done.Contains(s.Id) && !progress.Queued.Contains(s.Id)
                        && progress.ActiveScene != s.Id && (s.Trigger.Stage ?? 0) <= stage && stage <= (s.Trigger.Until ?? 99))
            .OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>What the player can bring up with her at home right now; nothing while a scene waits for a reply.</summary>
    public List<StoryScene> ToAsk(CompanionStore.ProfileScope scope, Companion companion)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null || !scope.Data.Story.TryGetValue(card.Id, out var progress) || progress.ActiveScene != null)
        {
            return [];
        }

        return card.Scenes.Values.Where(s => s.Trigger.On == SceneTriggers.Ask && s.Trigger.Flag != null && progress.Flags.Contains(s.Trigger.Flag))
            .OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The next evening with her that fits her stage and what is built in the hideout, and hasn't been played; null
    /// when there is none or a scene waits for a reply.
    /// </summary>
    public StoryScene? NextEvening(CompanionStore.ProfileScope scope, Companion companion, IReadOnlyDictionary<string, int> built)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null)
        {
            return null;
        }

        var progress = scope.Data.Story.GetValueOrDefault(card.Id);
        if (progress?.ActiveScene != null)
        {
            return null;
        }

        var stage = companion.StoryStage;
        return card.Scenes.Values
            .Where(s => s.Trigger.On == SceneTriggers.Evening && progress?.Done.Contains(s.Id) != true
                        && (s.Trigger.Stage ?? 0) <= stage && stage <= (s.Trigger.Until ?? 99)
                        && (s.Trigger.Area == null || built.GetValueOrDefault(s.Trigger.Area) >= (s.Trigger.Level ?? 1)))
            .OrderBy(s => s.Trigger.Stage ?? 0).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>
    /// The bad day she could have today: one that fits her stage and hasn't been played, the weekday's own first. With
    /// <paramref name="weekdayOnly"/> only the weekday's. Null while another scene runs or waits.
    /// </summary>
    public StoryScene? NextLow(CompanionStore.ProfileScope scope, Companion companion, string weekday, bool weekdayOnly)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null || !scope.Data.Story.TryGetValue(card.Id, out var progress) || progress.ActiveScene != null || progress.Queued.Count > 0)
        {
            return null;
        }

        var stage = companion.StoryStage;
        return card.Scenes.Values
            .Where(s => s.Trigger.On == SceneTriggers.Low && !progress.Done.Contains(s.Id)
                        && (s.Trigger.Stage ?? 0) <= stage && stage <= (s.Trigger.Until ?? 99)
                        && (s.Trigger.After == null || progress.Done.Contains(s.Trigger.After))
                        && (s.Trigger.Weekday == null ? !weekdayOnly : s.Trigger.Weekday == weekday))
            .OrderBy(s => s.Trigger.Weekday == null).ThenBy(s => s.Trigger.Stage ?? 0).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>Lines up a scene the player picked, ahead of anything else waiting.</summary>
    public void QueuePicked(CompanionStore.ProfileScope scope, CharacterCard card, StoryScene scene)
    {
        Progress(scope, card).Queued.Insert(0, scene.Id);
        scope.MarkDataDirty();
    }

    /// <summary>True when a scene with that trigger has been played to its end, or is under way or lined up.</summary>
    public bool Reached(CompanionStore.ProfileScope scope, CharacterCard card, string trigger, bool finished = true)
    {
        if (!scope.Data.Story.TryGetValue(card.Id, out var progress))
        {
            return false;
        }

        return card.Scenes.Values.Any(s => s.Trigger.On == trigger
                                           && (progress.Done.Contains(s.Id)
                                               || (!finished && (progress.Queued.Contains(s.Id) || progress.ActiveScene == s.Id))));
    }

    private static void Queue(CompanionStore.ProfileScope scope, CharacterCard card, Func<StoryScene, bool> due)
    {
        foreach (var scene in card.Scenes.Values.Where(due))
        {
            var progress = Progress(scope, card);
            if (!progress.Done.Contains(scene.Id) && !progress.Queued.Contains(scene.Id) && progress.ActiveScene != scene.Id)
            {
                progress.Queued.Add(scene.Id);
                scope.MarkDataDirty();
            }
        }
    }

    /// <summary>The chat was cleared mid-scene: the scene starts over the next time it is due.</summary>
    public void Interrupt(CompanionStore.ProfileScope scope, Companion companion)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null || !scope.Data.Story.TryGetValue(card.Id, out var progress) || progress.ActiveScene == null)
        {
            return;
        }

        // The first meeting starts by itself in an empty chat, and what the player brings up is theirs to bring up again
        if (card.Scenes.TryGetValue(progress.ActiveScene, out var scene) && scene.Trigger.On is not (SceneTriggers.FirstMeeting or SceneTriggers.Ask))
        {
            if (scene.Trigger.On == SceneTriggers.Evening)
            {
                // Theirs to start again, this same evening
                if (scope.Data.Presence.TryGetValue(card.Id, out var presence))
                {
                    presence.EveningDay = null;
                }
            }
            else if (scene.Trigger.On == SceneTriggers.Low)
            {
                // She is still having the day she was having
                if (scope.Data.Presence.TryGetValue(card.Id, out var presence))
                {
                    presence.Low = scene.Id;
                }
            }
            else if (scene.Trigger.On != SceneTriggers.Arrive)
            {
                progress.Queued.Insert(0, scene.Id);
            }
            else if (scope.Data.Travel is { } trip)
            {
                // Due again by itself while they are there
                trip.PlaceScene = false;
            }
        }

        progress.ActiveScene = null;
        progress.ActiveNode = null;
        scope.MarkDataDirty();
    }

    /// <summary>True once the story has opened up the thing called <paramref name="name"/> for this character.</summary>
    public bool IsUnlocked(CompanionStore.ProfileScope scope, Companion companion, string name)
    {
        var card = characters.Get(companion.BuiltIn);
        return card != null
               && scope.Data.Story.TryGetValue(card.Id, out var progress)
               && progress.Unlocks.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>What the model should know about the replies the player picked so far.</summary>
    public IReadOnlyList<string> FlagNotes(CompanionStore.ProfileScope scope, Companion companion)
    {
        var card = characters.Get(companion.BuiltIn);
        if (card == null || !scope.Data.Story.TryGetValue(card.Id, out var progress))
        {
            return [];
        }

        return progress.Flags
            .Select(flag => card.FlagNotes.GetValueOrDefault(flag))
            .Where(note => !string.IsNullOrWhiteSpace(note))
            .Select(note => note!)
            .ToList();
    }

    /// <summary>
    /// Posts the character's lines from <paramref name="nodeId"/> on, following nodes that lead
    /// straight into another, until the player has to pick a reply or the scene is over.
    /// </summary>
    private static void Play(CompanionStore.ProfileScope scope, CharacterCard card, StoryScene scene, string? nodeId, StoryProgress progress, Companion companion, ChatLog chat, PlayerContext player, ScenePlay added)
    {
        SceneNode? last = null;
        for (var guard = 0; guard < 16 && nodeId != null && scene.Nodes.TryGetValue(nodeId, out var node); guard++)
        {
            if (!string.IsNullOrWhiteSpace(node.Text))
            {
                var line = Line(ChatRoles.Companion, node.TextFor(player.Side), companion, player);
                chat.Messages.Add(line);
                added.Messages.Add(line);
                added.Spots.Add(node.Spot == null ? null : scene.Spots.GetValueOrDefault(node.Spot));
            }

            if (node.Choices.Count > 0)
            {
                progress.ActiveScene = scene.Id;
                progress.ActiveNode = nodeId;
                return;
            }

            last = node;
            nodeId = node.Next;
        }

        progress.ActiveScene = null;
        progress.ActiveNode = null;
        if (scene.Trigger.On != SceneTriggers.Ask && !progress.Done.Contains(scene.Id))
        {
            progress.Done.Add(scene.Id);
        }

        added.Ended.Add(scene.Effects);
        Apply(scope, card, scene.Effects, progress, companion);
        if (last?.Effects is { } ending)
        {
            added.Ended.Add(ending);
            Apply(scope, card, ending, progress, companion);
        }
    }

    /// <summary>What a scene changes once it is over.</summary>
    private static void Apply(CompanionStore.ProfileScope scope, CharacterCard card, SceneEffects effects, StoryProgress progress, Companion companion)
    {
        progress.Flags.RemoveAll(effects.Forgets.Contains);
        if (effects.Stage is { } stage && stage > companion.StoryStage)
        {
            companion.StoryStage = stage;
        }

        foreach (var unlock in effects.Unlocks.Where(u => !progress.Unlocks.Contains(u)))
        {
            progress.Unlocks.Add(unlock);

            // It may be something to wear, and her portrait goes with that: the game fetches it again
            companion.PortraitVersion++;
            if (card.Outfits.Any(o => o.Needs == unlock) && scope.Data.Runs.TryGetValue(card.Id, out var runs))
            {
                // Whatever the player had her in, she puts the new one on by herself
                runs.Top = null;
                runs.Outfit = null;
            }
        }
    }

    private static StoryProgress Progress(CompanionStore.ProfileScope scope, CharacterCard card)
    {
        if (!scope.Data.Story.TryGetValue(card.Id, out var progress))
        {
            scope.Data.Story[card.Id] = progress = new StoryProgress();
        }

        return progress;
    }

    private static ChatMessage Line(string role, string text, Companion companion, PlayerContext player) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Role = role,
        Text = PromptBuilder.Fill(text.Trim(), companion, player),
        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        Scripted = true,
    };
}

/// <summary>What a scene just said, and for each line the spot in the map it waits for (null: where the last one was).</summary>
public class ScenePlay
{
    public List<ChatMessage> Messages { get; } = [];
    public List<SceneSpot?> Spots { get; } = [];

    /// <summary>What the scene changed, once it is over; empty while it goes on.</summary>
    public List<SceneEffects> Ended { get; } = [];
}
