using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Chat flow. Replies are generated in the background and the client polls for them, so a slow model
/// never holds an HTTP request open (the game client retries long requests, which would double-post).
/// Every send carries a client-generated id, which makes send/poll/regenerate idempotent.
/// </summary>
[Injectable(InjectionType.Singleton)]
public partial class ChatService(
    ISptLogger<ChatService> logger,
    CompanionStore store,
    PromptBuilder prompts,
    LlmClient llm,
    CompanionConfig config,
    HideoutReportService hideout,
    QuestReportService quests,
    SceneService scenes,
    RunService runs,
    PresenceService presence,
    TravelService travel,
    CatService cat,
    CampService camps,
    CharacterCatalog characters,
    ProfileHelper profileHelper)
{
    private const int MaxMessageChars = 4000;

    /// <summary>How far the story clock moves for each thing said.</summary>
    private const int MinutesPerExchange = 2;

    private sealed class Job
    {
        public required string SessionId { get; init; }
        public required string CompanionId { get; init; }
        public required string ClientMessageId { get; init; }
        public ChatMessage? UserMessage { get; init; }
        public volatile string State = JobStates.Pending;
        public ChatMessage? Reply;
        public string? Error;
        public DateTime FinishedAt;
    }

    // keyed by "<session>/<clientMessageId>"
    private readonly ConcurrentDictionary<string, Job> _jobs = new();

    // companions currently generating, keyed by "<session>/<companionId>"
    private readonly ConcurrentDictionary<string, Job> _activeByCompanion = new();

    // companions with a memory update running
    private readonly ConcurrentDictionary<string, byte> _summarizing = new();

    // event notes the companion has already been asked to react to (by message id)
    private readonly ConcurrentDictionary<string, byte> _reactedTo = new();

    // how many times the player has edited or deleted a message, so a memory update that read the
    // log before that knows its excerpt is out of date
    private readonly ConcurrentDictionary<string, int> _edits = new();

    /// <summary>The player with their profile: the name on it, when they gave one, is the name the companion uses.</summary>
    public async Task<PlayerContext> GetPlayerAsync(string sessionId)
    {
        var pmc = GetPlayer(sessionId);
        var profile = await store.WithProfileAsync(sessionId, scope => scope.Data.Player with { });
        return pmc with { Name = string.IsNullOrWhiteSpace(profile.Name) ? pmc.Name : profile.Name.Trim(), Profile = profile };
    }

    /// <summary>The PMC as the game has it: nickname, faction and level.</summary>
    public PlayerContext GetPlayer(string sessionId)
    {
        try
        {
            var pmc = profileHelper.GetPmcProfile(sessionId);
            var info = pmc?.Info;
            var side = info?.Side ?? "";
            side = side.Equals("Bear", StringComparison.OrdinalIgnoreCase) ? "BEAR"
                : side.Equals("Usec", StringComparison.OrdinalIgnoreCase) ? "USEC"
                : string.IsNullOrWhiteSpace(side) ? "PMC" : side;
            return new PlayerContext(string.IsNullOrWhiteSpace(info?.Nickname) ? "Operator" : info!.Nickname!, side, info?.Level ?? 1);
        }
        catch
        {
            return new PlayerContext("Operator", "PMC", 1);
        }
    }

    public async Task<ChatHistoryResponse> GetHistoryAsync(string sessionId, string companionId, int limit)
    {
        var player = await GetPlayerAsync(sessionId);
        var questStates = quests.Snapshot(sessionId);
        Job? reaction = null;
        var response = await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            var chat = scope.Chat(companionId);

            // A scripted scene that is due goes first: the first meeting, or one a quest or the hideout
            // lined up. While she sleeps nothing starts; it waits until she is up. Away from home (the
            // radio) nothing starts either: scenes, the greeting and her comments wait for home.
            // Out with her on a trip, they talk in person: she can bring things up, but scenes still wait for
            // home (the hideout's, and the story's, which are written for the bunker)
            var together = travel.Together(scope);
            var away = travel.IsAway(scope) && !together;
            var resting = presence.IsResting(scope, companion) || away;
            cat.Check(scope);
            if (!resting && scenes.Waiting(scope, companion, chat, questStates, together) is { } due
                && characters.Get(companion.BuiltIn)?.Scenes.GetValueOrDefault(due) is { } dueScene
                && scenes.Current(scope, companion) == null)
            {
                // A scene set "tonight" waits for the evening; the first meeting opens the diary
                presence.BeforeScene(scope, companion, dueScene);
            }

            // Together, only a talk by the fire the camp lined up
            var before = chat.Messages.Count;
            var sceneStarted = !resting && scenes.Begin(scope, companion, chat, player, questStates, together);
            var fresh = sceneStarted ? Math.Max(0, chat.Messages.Count - before) : 0;

            // Otherwise, character-card style: a conversation opens with the greeting. Notes may
            // already be there (a raid before the first visit), so the greeting goes in front of them.
            if (!sceneStarted && !away && chat.Messages.All(m => m.Role == ChatRoles.Event) && !string.IsNullOrWhiteSpace(companion.Greeting))
            {
                chat.Messages.Insert(0, NewMessage(ChatRoles.Companion, PromptBuilder.Fill(companion.Greeting.Trim(), companion, player)));
                scope.MarkChatDirty(companionId);
            }

            var scene = scenes.Current(scope, companion);
            _activeByCompanion.TryGetValue(Key(sessionId, companionId), out var active);
            var pending = active?.State == JobStates.Pending ? active : null;
            if (pending == null && scene == null && !resting && ShouldReact(chat))
            {
                // Something happened since they last talked: let the companion bring it up first
                pending = reaction = new Job { SessionId = sessionId, CompanionId = companionId, ClientMessageId = Guid.NewGuid().ToString("N") };
                _activeByCompanion[Key(sessionId, companionId)] = reaction;
                _jobs[Key(sessionId, reaction.ClientMessageId)] = reaction;
            }

            limit = Math.Clamp(limit, 1, 500);
            var skip = Math.Max(0, chat.Messages.Count - limit);
            return new ChatHistoryResponse
            {
                CompanionId = companionId,
                Messages = chat.Messages.Skip(skip).ToList(),
                HasMore = skip > 0,
                PendingClientMessageId = pending?.ClientMessageId,
                Scene = scene,
                Fresh = Math.Min(fresh, chat.Messages.Count - skip),
                Fire = together && companion.BuiltIn != null ? camps.Fire(scope) : null,
            };
        });

        if (reaction != null)
        {
            _ = Task.Run(() => GenerateAsync(reaction));
        }

        return response;
    }

    /// <summary>
    /// True when the conversation ends on notes (raid, hideout, task) the companion hasn't answered yet.
    /// Each note triggers at most one attempt, so a failing AI call isn't retried on every visit. A
    /// quiet note (she was put to work, let sleep) only says what was just done: nothing to bring up.
    /// </summary>
    private bool ShouldReact(ChatLog chat) =>
        config.ReactToEvents
        && chat.Messages.Count > 0
        && chat.Messages[^1].Role == ChatRoles.Event
        && chat.Messages[^1].Quiet != true
        && llm.GetConfigurationProblem() == null
        && _reactedTo.TryAdd(chat.Messages[^1].Id, 0);

    public async Task<ChatJobResponse> SendAsync(string sessionId, ChatSendRequest request)
    {
        var companionId = request.CompanionId ?? "";
        var clientId = Sanitize(request.ClientMessageId);
        var text = (request.Text ?? "").Trim();
        if (text.Length == 0)
        {
            throw new ChatException("Message is empty.");
        }

        if (text.Length > MaxMessageChars)
        {
            text = text[..MaxMessageChars];
        }

        // Idempotency: a retried request returns the original job.
        if (_jobs.TryGetValue(Key(sessionId, clientId), out var existing))
        {
            return ToResponse(existing);
        }

        var problem = llm.GetConfigurationProblem();
        if (problem != null)
        {
            throw new ChatException(problem, "not_configured");
        }

        var (job, isNew) = await store.WithProfileAsync(sessionId, scope =>
        {
            // Re-check under the lock: a retry may have raced the original request.
            if (_jobs.TryGetValue(Key(sessionId, clientId), out var raced))
            {
                return (raced, false);
            }

            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            var radio = RequireRadio(scope, companion);
            RequireNoScene(scope, companion);
            var chat = scope.Chat(companionId);

            // Retried after a server restart: message already stored, nothing to do.
            var stored = chat.Messages.FirstOrDefault(m => m.ClientMessageId == clientId && m.Role == ChatRoles.User);
            if (stored != null)
            {
                var lost = new Job
                {
                    SessionId = sessionId, CompanionId = companionId, ClientMessageId = clientId, UserMessage = stored,
                    State = JobStates.Failed, Error = "This message was interrupted. Use regenerate to get a reply.",
                    FinishedAt = DateTime.UtcNow,
                };
                _jobs[Key(sessionId, clientId)] = lost;
                return (lost, false);
            }

            if (_activeByCompanion.TryGetValue(Key(sessionId, companionId), out var busy) && busy.State == JobStates.Pending)
            {
                throw new ChatException("Still waiting on the last reply.", "busy");
            }

            var message = NewMessage(ChatRoles.User, text);
            message.ClientMessageId = clientId;
            message.Radio = radio ? true : null;
            chat.Messages.Add(message);
            scope.MarkChatDirty(companionId);
            presence.Advance(scope, companion, MinutesPerExchange);

            // Talking with her in person, out on the trip: enough of it is a talk by the fire (road.json camp)
            if (!radio && travel.Together(scope) && scope.Data.Travel is { } trip)
            {
                trip.Talk++;
                scope.MarkDataDirty();
            }

            var created = new Job { SessionId = sessionId, CompanionId = companionId, ClientMessageId = clientId, UserMessage = message };
            _activeByCompanion[Key(sessionId, companionId)] = created;
            _jobs[Key(sessionId, clientId)] = created;
            return (created, true);
        });

        if (isNew)
        {
            _ = Task.Run(() => GenerateAsync(job));
        }

        PruneJobs();
        return ToResponse(job);
    }

    /// <summary>
    /// Regenerates the companion's last reply (or produces one if the last message is unanswered).
    /// </summary>
    public async Task<ChatJobResponse> RegenerateAsync(string sessionId, ChatPollRequest request)
    {
        var companionId = request.CompanionId ?? "";
        var clientId = Sanitize(request.ClientMessageId);

        if (_jobs.TryGetValue(Key(sessionId, clientId), out var existing))
        {
            return ToResponse(existing);
        }

        var problem = llm.GetConfigurationProblem();
        if (problem != null)
        {
            throw new ChatException(problem, "not_configured");
        }

        var (job, isNew) = await store.WithProfileAsync(sessionId, scope =>
        {
            if (_jobs.TryGetValue(Key(sessionId, clientId), out var raced))
            {
                return (raced, false);
            }

            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            if (_activeByCompanion.TryGetValue(Key(sessionId, companionId), out var busy) && busy.State == JobStates.Pending)
            {
                throw new ChatException("Still waiting on the last reply.", "busy");
            }

            RequireRadio(scope, companion);
            RequireNoScene(scope, companion);
            var chat = scope.Chat(companionId);
            if (chat.Messages.Count == 0 || chat.Messages[^1].Scripted)
            {
                // Scripted lines are the story as written; only her free replies can be rerolled
                throw new ChatException("Nothing to regenerate yet.");
            }

            // Drop the last reply so it can be rewritten (never below what's already in memory).
            if (chat.Messages[^1].Role == ChatRoles.Companion && chat.Messages.Count > companion.MemorizedMessageCount)
            {
                chat.Messages.RemoveAt(chat.Messages.Count - 1);
                scope.MarkChatDirty(companionId);
            }

            var created = new Job { SessionId = sessionId, CompanionId = companionId, ClientMessageId = clientId };
            _activeByCompanion[Key(sessionId, companionId)] = created;
            _jobs[Key(sessionId, clientId)] = created;
            return (created, true);
        });

        if (isNew)
        {
            _ = Task.Run(() => GenerateAsync(job));
        }

        return ToResponse(job);
    }

    /// <summary>The player picked one of the written replies in a scripted scene.</summary>
    public async Task<SceneChooseResponse> ChooseAsync(string sessionId, SceneChooseRequest request)
    {
        var player = await GetPlayerAsync(sessionId);
        return await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(request.CompanionId) ?? throw new CompanionNotFoundException();
            var play = scenes.Choose(scope, companion, scope.Chat(companion.Id), player, request);
            presence.Advance(scope, companion, MinutesPerExchange + play.Ended.Sum(e => e.Minutes));
            if (play.Ended.Any(e => e.Rests))
            {
                presence.FallAsleep(scope, companion);
            }

            return new SceneChooseResponse { Messages = play.Messages, Spots = play.Spots, Scene = scenes.Current(scope, companion) };
        });
    }

    /// <summary>The player brings something up with her at home (a button in her chat): their own line, then the scene it starts.</summary>
    public async Task<SceneChooseResponse> AskAsync(string sessionId, SceneAskRequest request)
    {
        var player = await GetPlayerAsync(sessionId);
        var questStates = quests.Snapshot(sessionId);
        return await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(request.CompanionId) ?? throw new CompanionNotFoundException();
            RequireNoScene(scope, companion);
            if (travel.IsAway(scope) || travel.Together(scope) || scope.Data.Travel?.Road != null)
            {
                throw new ChatException("That's for when you're both home.", "away");
            }

            if (presence.IsResting(scope, companion))
            {
                throw new ChatException($"{companion.Name} is asleep.", "resting");
            }

            var evening = presence.Evening(scope, companion);
            var low = presence.Low(scope, companion);
            var scene = scenes.ToAsk(scope, companion).Append(evening).Append(low).FirstOrDefault(s => s != null && s.Id == request.SceneId)
                        ?? throw new ChatException("That moment has passed.", "scene_stale");
            if (scene == evening)
            {
                presence.SpendEvening(scope, companion);
            }

            if (scene == low)
            {
                presence.WentToHer(scope, companion);
            }

            var chat = scope.Chat(companion.Id);
            var before = chat.Messages.Count;
            var said = NewMessage(ChatRoles.User, PromptBuilder.Fill(scene.Trigger.Text, companion, player));
            said.Scripted = true;
            chat.Messages.Add(said);
            scenes.QueuePicked(scope, characters.Get(companion.BuiltIn)!, scene);
            scenes.Begin(scope, companion, chat, player, questStates);
            scope.MarkChatDirty(companion.Id);
            presence.Advance(scope, companion, MinutesPerExchange);
            return new SceneChooseResponse { Messages = chat.Messages.Skip(before).ToList(), Scene = scenes.Current(scope, companion) };
        });
    }

    /// <summary>The scenes she has for the raid she is on with the player right now; none when she isn't on one.</summary>
    public Task<RaidScenesResponse> RaidScenesAsync(string sessionId) => store.WithProfileAsync(sessionId, scope =>
    {
        var (companion, place) = OnRaid(scope);
        return companion == null || place == null
            ? new RaidScenesResponse()
            : new RaidScenesResponse { CompanionId = companion.Id, Scenes = scenes.ForRaid(scope, companion, place, quests.Snapshot(sessionId)) };
    });

    /// <summary>In the raid, at its spot: she starts one of those scenes (or goes on with it).</summary>
    public async Task<SceneChooseResponse> BeginRaidSceneAsync(string sessionId, RaidSceneRequest request)
    {
        var player = await GetPlayerAsync(sessionId);
        return await store.WithProfileAsync(sessionId, scope =>
        {
            var (companion, place) = OnRaid(scope);
            if (companion == null || place == null)
            {
                throw new ChatException("She isn't out there with you.", "scene_stale");
            }

            var play = scenes.BeginInRaid(scope, companion, scope.Chat(companion.Id), player, place, request.SceneId, quests.Snapshot(sessionId));
            return new SceneChooseResponse { Messages = play.Messages, Spots = play.Spots, Scene = scenes.Current(scope, companion) };
        });
    }

    /// <summary>The character out on the raid under way with the player, and the place it is at.</summary>
    private (Companion? Companion, string? Place) OnRaid(CompanionStore.ProfileScope scope)
    {
        foreach (var (card, progress) in scope.Data.Runs)
        {
            if (progress.Along is { } raid && scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == card) is { } companion)
            {
                return (companion, travel.PlaceOf(raid.Map));
            }
        }

        return (null, null);
    }

    /// <summary>
    /// Rewrites a message of free chat, the player's or hers. What a scene said is the story as
    /// written, and a note is what happened, so neither can be changed.
    /// </summary>
    public async Task<ChatMessageResponse> EditAsync(string sessionId, ChatEditRequest request)
    {
        var text = (request.Text ?? "").Trim();
        if (text.Length == 0)
        {
            throw new ChatException("A message can't be empty. Delete it instead.");
        }

        if (text.Length > MaxMessageChars)
        {
            text = text[..MaxMessageChars];
        }

        return await store.WithProfileAsync(sessionId, scope =>
        {
            var (chat, index) = FindEditable(scope, sessionId, request.CompanionId, request.MessageId);
            var message = chat.Messages[index];
            if (message.Text != text)
            {
                message.Text = text;
                _edits.AddOrUpdate(Key(sessionId, request.CompanionId!), 1, (_, n) => n + 1);
                scope.MarkChatDirty(request.CompanionId!);
            }

            return new ChatMessageResponse { Message = message };
        });
    }

    /// <summary>Takes a message of free chat out of the conversation.</summary>
    public async Task DeleteAsync(string sessionId, ChatDeleteRequest request)
    {
        await store.WithProfileAsync(sessionId, scope =>
        {
            var (chat, index) = FindEditable(scope, sessionId, request.CompanionId, request.MessageId);
            chat.Messages.RemoveAt(index);

            // Memory covers the first so many messages of the log: one gone from there moves the line back
            var companion = scope.Find(request.CompanionId!)!;
            if (index < companion.MemorizedMessageCount)
            {
                companion.MemorizedMessageCount--;
                scope.MarkDataDirty();
            }

            _edits.AddOrUpdate(Key(sessionId, request.CompanionId!), 1, (_, n) => n + 1);
            scope.MarkChatDirty(request.CompanionId!);
        });
    }

    private (ChatLog Chat, int Index) FindEditable(CompanionStore.ProfileScope scope, string sessionId, string? companionId, string? messageId)
    {
        _ = scope.Find(companionId ?? "") ?? throw new CompanionNotFoundException();
        if (_activeByCompanion.TryGetValue(Key(sessionId, companionId!), out var busy) && busy.State == JobStates.Pending)
        {
            throw new ChatException("Still waiting on the last reply.", "busy");
        }

        var chat = scope.Chat(companionId!);
        var index = chat.Messages.FindIndex(m => m.Id == messageId);
        if (index < 0)
        {
            throw new ChatException("That message is no longer in the conversation.", "not_found");
        }

        var message = chat.Messages[index];
        if (message.Scripted || message.Role == ChatRoles.Event)
        {
            throw new ChatException("Story lines and notes can't be changed.", "locked");
        }

        return (chat, index);
    }

    /// <summary>
    /// Away from home she can only be reached on the radio, and only once they have the headsets; she
    /// doesn't answer it asleep. Returns true when this is the radio (the player is away).
    /// </summary>
    private bool RequireRadio(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (!travel.IsAway(scope) || travel.Together(scope))
        {
            return false;
        }

        if (!travel.RadioOpen(scope))
        {
            throw new ChatException($"{companion.Name} is at the hideout, and you're not.", "away");
        }

        if (presence.IsResting(scope, companion))
        {
            throw new ChatException(Asleep(), "resting");
        }

        return true;
    }

    private string Asleep() => travel.Rules?.Radio?.Asleep is { Length: > 0 } text ? text : "No answer on the net.";

    /// <summary>
    /// A written check-in on the radio: the player's call and her answer, picked by the time of day and
    /// how long the trip is. Works with no AI key. Asleep, the call goes out and nobody answers.
    /// </summary>
    public async Task<RadioCheckInResponse> CheckInAsync(string sessionId, string companionId)
    {
        var player = await GetPlayerAsync(sessionId);
        return await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            if (!travel.IsAway(scope) || !travel.RadioOpen(scope) || travel.Rules?.Radio is not { } radio)
            {
                throw new ChatException("The radio is for when you're away from home.", "away");
            }

            RequireNoScene(scope, companion);
            if (_activeByCompanion.TryGetValue(Key(sessionId, companionId), out var busy) && busy.State == JobStates.Pending)
            {
                throw new ChatException("Still waiting on the last reply.", "busy");
            }

            var chat = scope.Chat(companionId);
            var added = new List<ChatMessage>();
            var part = StoryClock.Part(presence.ClockOf(scope, companion));
            var legs = scope.Data.Travel?.Legs.Count ?? 0;
            var checkins = travel.RadioCallsigns(scope) || radio.CheckinsPlain.Count == 0 ? radio.Checkins : radio.CheckinsPlain;
            var fitting = checkins
                .Where(c => (c.Parts.Count == 0 || c.Parts.Contains(part)) && legs >= c.MinLegs && (!c.Cat || cat.Around(scope, companion)))
                .ToList();
            if (fitting.Count == 0)
            {
                throw new ChatException("Nothing to say on the net right now.");
            }

            // Not the same answer twice in a row
            var lastReply = chat.Messages.LastOrDefault(m => m.Radio == true && m.Role == ChatRoles.Companion)?.Text;
            var choices = fitting.Where(c => PromptBuilder.Fill(c.Reply, companion, player) != lastReply).ToList();
            var pick = (choices.Count > 0 ? choices : fitting)[Random.Shared.Next(choices.Count > 0 ? choices.Count : fitting.Count)];

            var call = NewMessage(ChatRoles.User, PromptBuilder.Fill(pick.Player, companion, player));
            call.Scripted = true;
            call.Radio = true;
            chat.Messages.Add(call);
            added.Add(call);
            if (presence.IsResting(scope, companion))
            {
                var silence = NewMessage(ChatRoles.Event, Asleep());
                silence.Quiet = true;
                silence.About = "{{user}} called {{char}} on the radio, and she was asleep and didn't answer.";
                chat.Messages.Add(silence);
                added.Add(silence);
            }
            else
            {
                var answer = NewMessage(ChatRoles.Companion, PromptBuilder.Fill(pick.Reply, companion, player));
                answer.Scripted = true;
                answer.Radio = true;
                chat.Messages.Add(answer);
                added.Add(answer);
                presence.Advance(scope, companion, MinutesPerExchange);
            }

            scope.MarkChatDirty(companionId);
            return new RadioCheckInResponse { Messages = added };
        });
    }

    /// <summary>Sits down by the fire with her: her chat offers the fire talks this evening.</summary>
    public Task<OkResponse> SitAsync(string sessionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            camps.Sit(scope);
            return new OkResponse();
        });

    /// <summary>
    /// A talk by the fire, picked from what the chat offers: her fire scene or one about a thing the player has begins
    /// (its first lines come back, and the replies to pick), or a written talk is said, the player's line and hers.
    /// </summary>
    public async Task<FireTalkResponse> FireTalkAsync(string sessionId, string id)
    {
        var player = await GetPlayerAsync(sessionId);
        var questStates = quests.Snapshot(sessionId);
        return await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null && TripState.Together(scope, travel.Enabled, c.BuiltIn))
                            ?? throw new ChatException("She isn't here with you.", "not_together");
            RequireNoScene(scope, companion);
            var chat = scope.Chat(companion.Id);
            var before = chat.Messages.Count;
            var scene = camps.Talk(scope, id, talk =>
            {
                var you = NewMessage(ChatRoles.User, PromptBuilder.Fill(talk.You, companion, player));
                you.Scripted = true;
                var her = NewMessage(ChatRoles.Companion, PromptBuilder.Fill(talk.Her, companion, player));
                her.Scripted = true;
                chat.Messages.Add(you);
                chat.Messages.Add(her);
                scope.MarkChatDirty(companion.Id);
                presence.Advance(scope, companion, MinutesPerExchange);
            }, out var changes);
            if (scene != null)
            {
                if (characters.Get(companion.BuiltIn)?.Scenes.GetValueOrDefault(scene) is { Trigger.On: SceneTriggers.Item } about)
                {
                    // Taking the thing out is the player's own line
                    var taken = NewMessage(ChatRoles.User, PromptBuilder.Fill(about.Trigger.Text, companion, player));
                    taken.Scripted = true;
                    chat.Messages.Add(taken);
                    scope.MarkChatDirty(companion.Id);
                }

                scenes.Begin(scope, companion, chat, player, questStates, together: true);
            }

            return new FireTalkResponse
            {
                Messages = chat.Messages.Skip(before).ToList(),
                Scene = scenes.Current(scope, companion),
                Fire = camps.Fire(scope),
                Changes = changes,
            };
        });
    }

    private void RequireNoScene(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (scenes.Current(scope, companion) != null)
        {
            throw new ChatException($"{companion.Name} is waiting for your answer.", "scene_active");
        }
    }

    public ChatJobResponse Poll(string sessionId, ChatPollRequest request)
    {
        var clientId = Sanitize(request.ClientMessageId);
        if (_jobs.TryGetValue(Key(sessionId, clientId), out var job))
        {
            return ToResponse(job);
        }

        // Unknown id (e.g. server restarted mid-reply)
        return new ChatJobResponse
        {
            ClientMessageId = clientId,
            State = JobStates.Failed,
            Error = "That reply was lost (the server may have restarted). Use regenerate to try again.",
        };
    }

    public async Task ResetAsync(string sessionId, ChatResetRequest request)
    {
        var companionId = request.CompanionId ?? "";
        await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            scenes.Interrupt(scope, companion);
            scope.DeleteChat(companionId);
            companion.MemorizedMessageCount = 0;
            if (request.ClearMemory)
            {
                companion.Memory = "";
            }

            scope.MarkDataDirty();
        });
    }

    private async Task GenerateAsync(Job job)
    {
        try
        {
            var player = await GetPlayerAsync(job.SessionId);
            var world = new WorldState(hideout.Snapshot(job.SessionId), quests.Snapshot(job.SessionId), new HashSet<string>());
            List<LlmMessage>? messages = null;
            Companion? snapshot = null;
            var onRadio = false;
            await store.WithProfileAsync(job.SessionId, scope =>
            {
                var companion = scope.Find(job.CompanionId) ?? throw new CompanionNotFoundException();
                snapshot = companion with { };
                var together = travel.Together(scope);
                onRadio = !together && travel.RadioOpen(scope);
                world = world with
                {
                    LockedQuests = quests.NotYetOffered(job.SessionId, companion.StoryStage),
                    Runs = runs.Describe(scope, job.SessionId, companion),
                    Presence = presence.Describe(scope, companion, onRadio),
                    Clock = presence.ClockOf(scope, companion),
                    Radio = onRadio ? travel.RadioPrompt(scope) : "",
                    Road = together ? travel.TogetherPrompt(scope) : "",
                    Cat = cat.Describe(scope, companion),
                    Scav = ScavAbout(scope, companion),
                };
                messages = prompts.BuildChat(companion, player, scope.Data.Raids, world, scenes.FlagNotes(scope, companion),
                    scope.Chat(job.CompanionId).Messages);
            });

            if (config.DebugLogPrompts)
            {
                logger.Info($"[Companions] Prompt for {snapshot!.Name}:\n" +
                            string.Join("\n---\n", messages!.Select(m => $"[{m.Role}]\n{m.Content}")));
            }

            var raw = await llm.CompleteAsync(messages!, stop: $"\n{player.Name}:");
            var replyText = CleanReply(raw, snapshot!, player);

            ChatMessage? reply = null;
            await store.WithProfileAsync(job.SessionId, scope =>
            {
                // Companion may have been deleted while we waited
                if (scope.Find(job.CompanionId) == null)
                {
                    return;
                }

                reply = NewMessage(ChatRoles.Companion, replyText);
                reply.Radio = onRadio ? true : null;
                scope.Chat(job.CompanionId).Messages.Add(reply);
                scope.MarkChatDirty(job.CompanionId);
            });

            job.Reply = reply;
            job.State = JobStates.Done;
            _ = Task.Run(() => MaybeUpdateMemoryAsync(job.SessionId, job.CompanionId));
        }
        catch (LlmException ex)
        {
            if (ex.Detail != null)
            {
                logger.Warning($"[Companions] AI request failed: {ex.Message} | {ex.Detail}");
            }

            Fail(job, ex.Message);
        }
        catch (CompanionNotFoundException)
        {
            Fail(job, "This companion no longer exists.");
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Unexpected error while generating a reply: {ex}");
            Fail(job, "Something went wrong generating the reply. See the server console.");
        }
        finally
        {
            job.FinishedAt = DateTime.UtcNow;
            _activeByCompanion.TryRemove(new KeyValuePair<string, Job>(Key(job.SessionId, job.CompanionId), job));
        }
    }

    private static void Fail(Job job, string error)
    {
        job.Error = error;
        job.State = JobStates.Failed;
    }

    /// <summary>
    /// Folds the oldest unsummarized messages into the companion's long-term memory once the recent
    /// history outgrows the prompt budget, so nothing important is simply forgotten.
    /// </summary>
    private async Task MaybeUpdateMemoryAsync(string sessionId, string companionId)
    {
        if (!config.EnableLongTermMemory || !_summarizing.TryAdd(Key(sessionId, companionId), 0))
        {
            return;
        }

        try
        {
            var player = await GetPlayerAsync(sessionId);
            List<ChatMessage>? excerpt = null;
            List<RaidReport> raids = [];
            Companion? snapshot = null;
            var foldUntil = 0;
            var edits = 0;
            await store.WithProfileAsync(sessionId, scope =>
            {
                var companion = scope.Find(companionId);
                if (companion == null)
                {
                    return;
                }

                var log = scope.Chat(companionId).Messages;
                var start = Math.Clamp(companion.MemorizedMessageCount, 0, log.Count);
                var pending = log.Skip(start).Sum(m => m.Text.Length + 16);
                if (pending <= config.HistoryCharBudget)
                {
                    return;
                }

                // Keep roughly the newest 60% of the budget verbatim; fold everything older.
                var keep = (int)(config.HistoryCharBudget * 0.6);
                var kept = 0;
                var cut = log.Count;
                while (cut > start && kept + log[cut - 1].Text.Length + 16 <= keep)
                {
                    cut--;
                    kept += log[cut].Text.Length + 16;
                }

                if (cut - start < 4)
                {
                    return;
                }

                excerpt = log.Skip(start).Take(cut - start).ToList();
                snapshot = companion with { };
                raids = scope.Data.Raids.ToList();
                foldUntil = cut;
                edits = _edits.GetValueOrDefault(Key(sessionId, companionId));
            });

            if (excerpt == null || snapshot == null)
            {
                return;
            }

            var memory = await llm.CompleteAsync(
                prompts.BuildMemoryUpdate(snapshot, player, raids, excerpt),
                maxTokens: Math.Max(300, config.MemoryMaxChars / 3),
                temperature: 0.3);

            memory = memory.Trim();
            if (memory.Length > config.MemoryMaxChars * 1.5)
            {
                memory = memory[..(int)(config.MemoryMaxChars * 1.5)];
            }

            await store.WithProfileAsync(sessionId, scope =>
            {
                var companion = scope.Find(companionId);
                // Only apply if nothing changed underneath us (a reset, or a message edited or deleted)
                if (companion == null || companion.MemorizedMessageCount != snapshot.MemorizedMessageCount
                    || _edits.GetValueOrDefault(Key(sessionId, companionId)) != edits)
                {
                    return;
                }

                companion.Memory = memory;
                companion.MemorizedMessageCount = foldUntil;
                companion.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                scope.MarkDataDirty();
            });

            logger.Info($"[Companions] Updated long-term memory for {snapshot.Name}.");
        }
        catch (Exception ex)
        {
            // Memory is best effort; history simply stays in the prompt until the next attempt.
            logger.Warning($"[Companions] Memory update skipped: {ex.Message}");
        }
        finally
        {
            _summarizing.TryRemove(Key(sessionId, companionId), out _);
        }
    }

    /// <summary>Strips "Name:" prefixes and a trailing cut-off speaker line some models produce.</summary>
    private static string CleanReply(string text, Companion companion, PlayerContext player)
    {
        text = text.Trim();
        var prefix = $"{companion.Name}:";
        if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            text = text[prefix.Length..].TrimStart();
        }

        var userTurn = text.IndexOf($"\n{player.Name}:", StringComparison.OrdinalIgnoreCase);
        if (userTurn > 0)
        {
            text = text[..userTurn].TrimEnd();
        }

        return ExcessBlankLines().Replace(text, "\n\n");
    }

    private void PruneJobs()
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-30);
        foreach (var (key, job) in _jobs)
        {
            if (job.State != JobStates.Pending && job.FinishedAt < cutoff)
            {
                _jobs.TryRemove(key, out _);
            }
        }
    }

    private static ChatJobResponse ToResponse(Job job) => new()
    {
        ClientMessageId = job.ClientMessageId,
        State = job.State,
        UserMessage = job.UserMessage,
        Reply = job.Reply,
        Error = job.Error,
    };

    private static ChatMessage NewMessage(string role, string text) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Role = role,
        Text = text,
        CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
    };

    private static string Key(string a, string b) => $"{a}/{b}";

    private static string Sanitize(string? clientId)
    {
        var clean = new string((clientId ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-').Take(64).ToArray());
        if (clean.Length == 0)
        {
            throw new ChatException("Missing message id.");
        }

        return clean;
    }

    /// <summary>What the story character knows of the player's Scav runs: nothing until the scene about the first one has played.</summary>
    private string ScavAbout(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (characters.Get(companion.BuiltIn) is not { Scav: { } scav } card || !scenes.Reached(scope, card, SceneTriggers.ScavRun))
        {
            return "";
        }

        bool built;
        try
        {
            built = (profileHelper.GetPmcProfile(scope.ProfileId)?.Hideout?.Areas ?? [])
                .Any(a => a.Type == HideoutAreas.ScavCase && (a.Level ?? 0) > 0);
        }
        catch
        {
            built = false;
        }

        return built && scav.Case.Length > 0 ? $"{scav.About} {scav.Case}" : scav.About;
    }

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExcessBlankLines();
}

public class ChatException(string message, string code = "chat_error") : Exception(message)
{
    public string Code { get; } = code;
}

public class CompanionNotFoundException() : Exception("Companion not found.");
