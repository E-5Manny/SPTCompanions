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
    TraderAvatarService avatars,
    CompanionConfig config,
    LlmClient llm,
    ChatService chat,
    SceneService scenes,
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
                avatars.GiveDefaultPortrait(scope, companion);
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
                    avatars.GiveDefaultPortrait(scope, companion);
                    return new AttentionResponse { From = Summarize(companion), Kind = AttentionKinds.Scene, Key = scene, SceneId = scene };
                }
            }

            if (config.EnableLootRuns)
            {
                foreach (var companion in scope.Data.Companions.Where(c => c.BuiltIn != null))
                {
                    if (scope.Data.Runs.GetValueOrDefault(companion.BuiltIn!) is { Unseen: true, Last: { } report })
                    {
                        avatars.GiveDefaultPortrait(scope, companion);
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

    public async Task<PortraitResponse> GetPortraitAsync(string sessionId, string companionId)
    {
        var (path, version, geared, dressed) = await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            var file = companion.PortraitFile == null ? null : Path.Combine(scope.PortraitFolder, companion.PortraitFile);

            // A story character asked out on a loot run wears their gear until they are back
            var goingOut = companion.BuiltIn != null && config.EnableLootRuns && scope.Data.Runs.GetValueOrDefault(companion.BuiltIn)?.Pending != null;
            var outfit = Outfit(scope, companion);
            return (file, companion.PortraitVersion,
                goingOut ? Picture(companion, outfit?.Geared) ?? Picture(companion, "portrait-geared.jpg") : null,
                goingOut ? null : Dressed(companion, outfit));
        });

        string? data = null;
        if (geared != null)
        {
            data = Convert.ToBase64String(geared);
        }
        else if (path != null && File.Exists(path))
        {
            var picture = await File.ReadAllBytesAsync(path);

            // What she wears shows only in the picture she came with: one the player chose stays as it is
            if (dressed is { } outfit && picture.AsSpan().SequenceEqual(outfit.Usual))
            {
                picture = outfit.Picture;
            }

            data = Convert.ToBase64String(picture);
        }

        return new PortraitResponse { CompanionId = companionId, Version = version, DataBase64 = data };
    }

    /// <summary>What a story character wears. Null for anybody without outfits.</summary>
    private CharacterOutfit? Outfit(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (characters.Get(companion.BuiltIn) is not { } card)
        {
            return null;
        }

        var has = card.Outfits.Where(o => o.Needs.Length == 0 || scenes.IsUnlocked(scope, companion, o.Needs));
        return CharacterOutfit.Choose(has, scope.Data.Runs.GetValueOrDefault(card.Id)?.Outfit);
    }

    /// <summary>A picture that comes with a story character's card. Null when there is none by that name.</summary>
    private byte[]? Picture(Companion companion, string? name) =>
        companion.BuiltIn == null || string.IsNullOrEmpty(name) ? null : characters.ReadBytes(companion.BuiltIn, name);

    /// <summary>A story character's portrait in the outfit they wear, with the usual one it stands in for. Null when the outfit has none.</summary>
    private (byte[] Usual, byte[] Picture)? Dressed(Companion companion, CharacterOutfit? outfit) =>
        Picture(companion, outfit?.Portrait) is { } picture && Picture(companion, "portrait.jpg") is { } usual ? (usual, picture) : null;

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

        string? builtIn = null;
        var version = await store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            builtIn = companion.BuiltIn;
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

        // Remembered for the next save the story character turns up in
        avatars.Update(builtIn, bytes, extension);

        return new PortraitResponse { CompanionId = companionId, Version = version, DataBase64 = null };
    }

    public Task<PortraitResponse> ClearPortraitAsync(string sessionId, string companionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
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
