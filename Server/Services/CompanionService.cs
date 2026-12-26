using SPTarkov.DI.Annotations;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>Roster management: create/edit/delete companions and their portraits.</summary>
[Injectable(InjectionType.Singleton)]
public class CompanionService(
    CompanionStore store,
    TraitCatalog traits,
    CharacterCatalog characters,
    CompanionConfig config,
    LlmClient llm,
    ChatService chat,
    SceneService scenes,
    WardrobeService wardrobe,
    PresenceService presence,
    CatService cat,
    QuestReportService quests)
{
    private const int MaxCompanions = 12;
    private const int MaxTraits = 8;

    public async Task<BootstrapResponse> BootstrapAsync(string sessionId)
    {
        var pmc = chat.GetPlayer(sessionId);
        var player = await chat.GetPlayerAsync(sessionId);
        var problem = llm.GetConfigurationProblem();
        return await store.WithProfileAsync(sessionId, scope =>
        {
            characters.EnsureSeeded(scope);
            var data = scope.Data;
            foreach (var companion in data.Companions)
            {
                HasPortrait(scope, companion);
            }

            // The story character is the companion: notes go to them, and the screen opens on them
            var story = data.Companions.FirstOrDefault(c => c.BuiltIn != null);
            if (story != null && data.ActiveCompanionId != story.Id)
            {
                data.ActiveCompanionId = story.Id;
                scope.MarkDataDirty();
            }
            else if (data.ActiveCompanionId != null && scope.Find(data.ActiveCompanionId) == null)
            {
                data.ActiveCompanionId = data.Companions.FirstOrDefault()?.Id;
                scope.MarkDataDirty();
            }

            return new BootstrapResponse
            {
                ModVersion = new ModMetadata().Version.ToString(),
                Status = new ServiceStatus
                {
                    AiConfigured = problem == null,
                    Problem = problem,
                    Model = config.Model,
                    Provider = llm.ProviderName,
                },
                PlayerName = player.Name,
                Nickname = pmc.Name,
                Player = data.Player,
                Traits = traits.All.ToList(),
                Companions = data.Companions.Select(Summarize).ToList(),
                ActiveCompanionId = data.ActiveCompanionId,
            };
        });
    }

    /// <summary>
    /// Who has something for the player, so the client can say so outside the Companions screen: a
    /// scripted scene first, otherwise a loot run they haven't seen the report of.
    /// Only looks: the scene itself starts when the chat is opened.
    /// </summary>
    public async Task<AttentionResponse> AttentionAsync(string sessionId)
    {
        var questStates = quests.Snapshot(sessionId);
        return await store.WithProfileAsync(sessionId, scope =>
        {
            characters.EnsureSeeded(scope);
            cat.Check(scope);

            // Asleep, she has no scene for anybody; what her run brought back is on the page either way
            var awake = scope.Data.Companions.Where(c => c.BuiltIn != null && !presence.IsResting(scope, c)).ToList();
            foreach (var companion in awake)
            {
                if (scenes.Waiting(scope, companion, scope.Chat(companion.Id), questStates, TripState.Together(scope, config.EnableTravel)) is { } scene)
                {
                    // On a new save this can be asked before the screen was ever opened
                    HasPortrait(scope, companion);
                    return new AttentionResponse { From = Summarize(companion), Kind = AttentionKinds.Scene, Key = scene, SceneId = scene };
                }
            }

            if (config.EnableLootRuns)
            {
                foreach (var companion in scope.Data.Companions.Where(c => c.BuiltIn != null))
                {
                    if (scope.Data.Runs.GetValueOrDefault(companion.BuiltIn!) is { Unseen: true, Last: { } report })
                    {
                        HasPortrait(scope, companion);
                        return new AttentionResponse { From = Summarize(companion), Kind = AttentionKinds.Run, Key = $"run-{report.At}" };
                    }
                }
            }

            return new AttentionResponse();
        });
    }

    public Task<Companion> GetAsync(string sessionId, string companionId) =>
        store.WithProfileAsync(sessionId, scope => (scope.Find(companionId) ?? throw new CompanionNotFoundException()) with { });

    public Task<Companion> SaveAsync(string sessionId, Companion incoming) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var data = scope.Data;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var target = scope.Find(incoming.Id);
            if (target == null)
            {
                if (data.Companions.Count >= MaxCompanions)
                {
                    throw new ChatException($"You can have up to {MaxCompanions} companions.");
                }

                target = new Companion { Id = Guid.NewGuid().ToString("N"), CreatedAt = now };
                data.Companions.Add(target);
                data.ActiveCompanionId ??= target.Id;
            }

            // Player-editable fields only; ids, counters and portrait data stay server-owned.
            target.Name = Clean(incoming.Name, 40);
            if (target.Name.Length == 0)
            {
                target.Name = "Unnamed";
            }

            target.Callsign = Clean(incoming.Callsign, 30);
            target.Tagline = Clean(incoming.Tagline, 90);
            target.Personality = Clean(incoming.Personality, 12000, multiline: true);
            target.Scenario = Clean(incoming.Scenario, 4000, multiline: true);
            target.SpeechStyle = Clean(incoming.SpeechStyle, 1000, multiline: true);
            target.ExampleDialogue = Clean(incoming.ExampleDialogue, 6000, multiline: true);
            target.Greeting = Clean(incoming.Greeting, 3000, multiline: true);
            target.Memory = Clean(incoming.Memory, Math.Max(config.MemoryMaxChars * 3, 4000), multiline: true);
            target.Traits = (incoming.Traits ?? [])
                .Where(id => traits.Get(id) != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxTraits)
                .ToList();
            target.UpdatedAt = now;

            scope.MarkDataDirty();
            return target with { };
        });

    public Task DeleteAsync(string sessionId, string companionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var data = scope.Data;
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            if (companion.BuiltIn != null)
            {
                throw new ChatException($"{companion.Name} is part of the story and can't be dismissed.", "built_in");
            }

            data.Companions.Remove(companion);
            if (data.ActiveCompanionId == companionId)
            {
                data.ActiveCompanionId = data.Companions.FirstOrDefault()?.Id;
            }

            scope.DeleteChat(companionId);
            DeletePortraitFiles(scope, companionId);
            scope.MarkDataDirty();
        });

    public Task SetActiveAsync(string sessionId, string companionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            _ = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            scope.Data.ActiveCompanionId = companionId;
            scope.MarkDataDirty();
        });

    /// <summary>A companion's portrait: a story character's is one of the card's, anybody else's the picture the player gave them.</summary>
    public async Task<PortraitResponse> GetPortraitAsync(string sessionId, string companionId)
    {
        var (path, version, picture) = await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            if (characters.Get(companion.BuiltIn) is not { } card)
            {
                return (companion.PortraitFile == null ? null : Path.Combine(scope.PortraitFolder, companion.PortraitFile), companion.PortraitVersion, null);
            }

            // Asked out on a loot run or along, she wears her gear until she is back
            var portrait = wardrobe.Portrait(scope, sessionId, companion, card);
            var goingOut = config.EnableLootRuns && scope.Data.Runs.GetValueOrDefault(card.Id)?.Pending != null;
            return ((string?)null, companion.PortraitVersion,
                (goingOut ? Picture(card, portrait?.Geared) ?? Picture(card, card.Portraits.FirstOrDefault()?.Geared) : null) ?? Picture(card, portrait?.Picture));
        });

        if (path != null && File.Exists(path))
        {
            picture = await File.ReadAllBytesAsync(path);
        }

        return new PortraitResponse { CompanionId = companionId, Version = version, DataBase64 = picture == null ? null : Convert.ToBase64String(picture) };
    }

    /// <summary>A story character's portraits to pick from. The first choice, with no id, is the one that goes with what they wear.</summary>
    public Task<PortraitChoicesResponse> PortraitChoicesAsync(string sessionId, string companionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var (companion, card) = Story(scope, companionId);
            var portraits = wardrobe.Portraits(scope, sessionId, companion, card);
            var picked = portraits.FirstOrDefault(p => p.Id == scope.Data.Runs.GetValueOrDefault(card.Id)?.Portrait)?.Id ?? "";
            return new PortraitChoicesResponse
            {
                CompanionId = companionId,
                Choices = portraits.Select(p => (p.Id, p.Name, p.Picture))
                    .Prepend(("", "Goes with her clothes", wardrobe.Matching(scope, companion, card)?.Picture ?? ""))
                    .Select(c => new PortraitChoice { Id = c.Item1, Name = c.Item2, Picked = c.Item1 == picked, DataBase64 = Picture(card, c.Item3) is { } bytes ? Convert.ToBase64String(bytes) : null })
                    .ToList(),
            };
        });

    /// <summary>Gives a story character one of their portraits, whatever they wear. Without an id it goes with their clothes again.</summary>
    public Task<PortraitResponse> PickPortraitAsync(string sessionId, string companionId, string? id) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var (companion, card) = Story(scope, companionId);
            if (string.IsNullOrEmpty(id))
            {
                id = null;
            }
            else if (wardrobe.Portraits(scope, sessionId, companion, card).All(p => p.Id != id))
            {
                throw new ChatException("There's no portrait like that to pick.", "portrait_unknown");
            }

            if (!scope.Data.Runs.TryGetValue(card.Id, out var progress))
            {
                scope.Data.Runs[card.Id] = progress = new RunProgress();
            }

            progress.Portrait = id;
            companion.PortraitVersion++;
            scope.MarkDataDirty();
            return new PortraitResponse { CompanionId = companionId, Version = companion.PortraitVersion };
        });

    private (Companion Companion, CharacterCard Card) Story(CompanionStore.ProfileScope scope, string companionId)
    {
        var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
        return characters.Get(companion.BuiltIn) is { } card ? (companion, card) : throw new ChatException("They have no portraits to pick from.", "portrait_unknown");
    }

    /// <summary>A story character's portraits come with the card, so there is always one for the client to ask for.</summary>
    private static void HasPortrait(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (companion.BuiltIn == null || companion.PortraitFile != null)
        {
            return;
        }

        companion.PortraitFile = "card";
        companion.PortraitVersion++;
        scope.MarkDataDirty();
    }

    /// <summary>A picture that comes with a story character's card. Null when there is none by that name.</summary>
    private byte[]? Picture(CharacterCard card, string? name) => string.IsNullOrEmpty(name) ? null : characters.ReadBytes(card.Id, name);

    private static void NotStory(Companion companion)
    {
        if (companion.BuiltIn != null)
        {
            throw new ChatException($"{companion.Name} has portraits of her own.", "built_in");
        }
    }

    public async Task<PortraitResponse> SetPortraitAsync(string sessionId, SetPortraitRequest request)
    {
        var companionId = request.CompanionId ?? "";
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(request.DataBase64 ?? "");
        }
        catch (FormatException)
        {
            throw new ChatException("That image couldn't be read.");
        }

        var maxBytes = Math.Max(64, config.MaxPortraitKilobytes) * 1024;
        if (bytes.Length == 0 || bytes.Length > maxBytes)
        {
            throw new ChatException($"Portraits must be under {config.MaxPortraitKilobytes / 1024.0:0.#} MB.");
        }

        var extension = DetectImage(bytes) ?? throw new ChatException("Portraits must be PNG or JPG images.");

        var version = await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            NotStory(companion);
            DeletePortraitFiles(scope, companionId);
            Directory.CreateDirectory(scope.PortraitFolder);
            var fileName = $"{CompanionStore.SafeId(companionId)}{extension}";
            File.WriteAllBytes(Path.Combine(scope.PortraitFolder, fileName), bytes);
            companion.PortraitFile = fileName;
            companion.PortraitVersion++;
            companion.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            scope.MarkDataDirty();
            return companion.PortraitVersion;
        });

        return new PortraitResponse { CompanionId = companionId, Version = version, DataBase64 = null };
    }

    public Task<PortraitResponse> ClearPortraitAsync(string sessionId, string companionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            NotStory(companion);
            DeletePortraitFiles(scope, companionId);
            companion.PortraitFile = null;
            companion.PortraitVersion++;
            scope.MarkDataDirty();
            return new PortraitResponse { CompanionId = companionId, Version = companion.PortraitVersion };
        });

    private static CompanionSummary Summarize(Companion c) => new()
    {
        Id = c.Id,
        Name = c.Name,
        Callsign = c.Callsign,
        Tagline = c.Tagline,
        PortraitVersion = c.PortraitFile == null ? 0 : c.PortraitVersion,
    };

    private static void DeletePortraitFiles(CompanionStore.ProfileScope scope, string companionId)
    {
        if (!Directory.Exists(scope.PortraitFolder))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(scope.PortraitFolder, $"{CompanionStore.SafeId(companionId)}.*"))
        {
            try
            {
                File.Delete(file);
            }
            catch
            {
                // best effort
            }
        }
    }

    private static string? DetectImage(byte[] b)
    {
        if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
        {
            return ".png";
        }

        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
        {
            return ".jpg";
        }

        return null;
    }

    /// <summary>Saves how the player describes themselves. Returns it as kept, and the name the companion will use.</summary>
    public async Task<PlayerResponse> SavePlayerAsync(string sessionId, PlayerProfile? incoming)
    {
        var pmc = chat.GetPlayer(sessionId);
        var saved = await store.WithProfileAsync(sessionId, scope =>
        {
            scope.Data.Player = new PlayerProfile
            {
                Name = Clean(incoming?.Name, 40),
                Gender = Clean(incoming?.Gender, 40),
                Pronouns = Clean(incoming?.Pronouns, 30),
                Age = Clean(incoming?.Age, 20),
                Appearance = Clean(incoming?.Appearance, 1500, multiline: true),
                Background = Clean(incoming?.Background, 3000, multiline: true),
            };
            scope.MarkDataDirty();
            return scope.Data.Player with { };
        });

        return new PlayerResponse { Player = saved, PlayerName = saved.Name.Length > 0 ? saved.Name : pmc.Name };
    }

    private static string Clean(string? value, int max, bool multiline = false)
    {
        var text = (value ?? "").Replace("\r\n", "\n").Trim();
        if (!multiline)
        {
            text = text.Replace('\n', ' ');
        }

        return text.Length > max ? text[..max] : text;
    }
}
