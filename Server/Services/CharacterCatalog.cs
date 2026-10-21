using System.Reflection;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// The characters that ship with the mod. Each one is seeded into every profile as a companion and
/// kept up to date when its card changes; the card also supplies the parts of the prompt that move
/// with the story (relationship stage, how the hideout feels).
/// </summary>
[Injectable(InjectionType.Singleton)]
public class CharacterCatalog
{
    private const string ResourceRoot = "Characters/";

    private readonly ISptLogger<CharacterCatalog> _logger;
    private readonly Dictionary<string, CharacterCard> _cards = new(StringComparer.OrdinalIgnoreCase);

    // "<card id>/<path>" -> embedded resource name
    private Dictionary<string, string> _resources = new(StringComparer.OrdinalIgnoreCase);

    public CharacterCatalog(ISptLogger<CharacterCatalog> logger)
    {
        _logger = logger;
        Load();
    }

    public IReadOnlyCollection<CharacterCard> All => _cards.Values;

    public CharacterCard? Get(string? id) => id != null && _cards.TryGetValue(id, out var card) ? card : null;

    /// <summary>A file shipped next to a card, e.g. ("rhea", "trader/base.json"). Null when the card has no such file.</summary>
    public string? ReadText(string cardId, string path)
    {
        var bytes = ReadBytes(cardId, path);
        return bytes == null ? null : new StreamReader(new MemoryStream(bytes)).ReadToEnd();
    }

    public byte[]? ReadBytes(string cardId, string path)
    {
        if (!_resources.TryGetValue($"{cardId}/{path}", out var resource))
        {
            return null;
        }

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (stream == null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// Makes sure every shipped character exists in this profile with the current card text.
    /// Call inside a profile scope before reading the roster.
    /// </summary>
    public void EnsureSeeded(CompanionStore.ProfileScope scope)
    {
        var data = scope.Data;
        foreach (var card in _cards.Values)
        {
            var companion = data.Companions.FirstOrDefault(c => c.BuiltIn == card.Id);
            if (companion != null && companion.CardVersion >= card.Version)
            {
                continue;
            }

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (companion == null)
            {
                // A companion the player wrote by hand under the same name becomes the shipped
                // character (keeping their chat and portrait). Their own text is saved aside first.
                companion = data.Companions.FirstOrDefault(c =>
                    c.BuiltIn == null && string.Equals(c.Name.Trim(), card.Name, StringComparison.OrdinalIgnoreCase));
                if (companion != null)
                {
                    BackUp(scope, companion);
                }
                else
                {
                    companion = new Companion { Id = Guid.NewGuid().ToString("N"), CreatedAt = now };
                    data.Companions.Insert(0, companion);
                }
            }

            companion.BuiltIn = card.Id;
            companion.CardVersion = card.Version;
            companion.Name = card.Name;
            companion.Callsign = card.Callsign;
            companion.Tagline = card.Tagline;
            companion.Traits = card.Traits.ToList();
            companion.Personality = card.Personality;
            companion.SpeechStyle = card.SpeechStyle;
            companion.ExampleDialogue = card.ExampleDialogue;
            companion.Greeting = card.Greeting;
            companion.Scenario = ""; // the scene comes from the card and the real hideout
            companion.UpdatedAt = now;
            data.ActiveCompanionId ??= companion.Id;
            scope.MarkDataDirty();
        }
    }

    private void BackUp(CompanionStore.ProfileScope scope, Companion companion)
    {
        try
        {
            Directory.CreateDirectory(scope.Folder);
            var path = Path.Combine(scope.Folder, $"{CompanionStore.SafeId(companion.Id)}.before-builtin.json");
            if (!File.Exists(path))
            {
                File.WriteAllText(path, JsonSerializer.Serialize(companion, Json.Pretty));
                _logger.Info($"[Companions] {companion.Name} now uses the shipped character card. Your own text was kept in {path}.");
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"[Companions] Could not back up {companion.Name}'s old card: {ex.Message}");
        }
    }

    private void Load()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resources = assembly.GetManifestResourceNames()
            .Select(name => (Name: name, Path: name.Replace('\\', '/')))
            .Where(r => r.Path.StartsWith(ResourceRoot, StringComparison.Ordinal))
            .ToDictionary(r => r.Path[ResourceRoot.Length..], r => r.Name, StringComparer.OrdinalIgnoreCase);
        _resources = resources;

        foreach (var (path, resource) in resources.Where(r => r.Key.EndsWith("/card.json", StringComparison.OrdinalIgnoreCase)))
        {
            var folder = path[..^"card.json".Length];
            try
            {
                var card = JsonSerializer.Deserialize<CharacterCard>(Read(assembly, resource), CompanionConfigRegistration.FileJson);
                if (card == null || string.IsNullOrWhiteSpace(card.Id) || string.IsNullOrWhiteSpace(card.Name))
                {
                    _logger.Warning($"[Companions] Character card {path} has no id or name; skipped.");
                    continue;
                }

                card.Personality = Text(card.Personality, folder + "personality.md");
                card.Greeting = Text(card.Greeting, folder + "greeting.md");
                card.ExampleDialogue = Text(card.ExampleDialogue, folder + "examples.md");
                card.LocalNotes = ReadLocalNotes(card.Id);
                LoadScenes(card, assembly, resources, folder + "scenes/");
                if (resources.TryGetValue(folder + "runs.json", out var runs))
                {
                    card.Runs = JsonSerializer.Deserialize<RunRules>(Read(assembly, runs), CompanionConfigRegistration.FileJson);
                }

                if (resources.TryGetValue(folder + "travel.json", out var travel))
                {
                    card.Travel = JsonSerializer.Deserialize<TravelRules>(Read(assembly, travel), CompanionConfigRegistration.FileJson);
                    if (card.Travel != null && resources.TryGetValue(folder + "road.json", out var road))
                    {
                        card.Travel.Road = JsonSerializer.Deserialize<RoadRules>(Read(assembly, road), CompanionConfigRegistration.FileJson);
                    }
                }

                _cards[card.Id] = card;
            }
            catch (Exception ex)
            {
                _logger.Error($"[Companions] Could not load character card {path}: {ex.Message}");
            }
        }

        string Text(string inline, string file) =>
            !string.IsNullOrWhiteSpace(inline) ? inline.Trim()
            : resources.TryGetValue(file, out var name) ? Read(assembly, name).Replace("\r\n", "\n").Trim()
            : "";
    }

    private void LoadScenes(CharacterCard card, Assembly assembly, Dictionary<string, string> resources, string folder)
    {
        foreach (var (path, resource) in resources.Where(r =>
                     r.Key.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && r.Key.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            var scene = JsonSerializer.Deserialize<StoryScene>(Read(assembly, resource), CompanionConfigRegistration.FileJson);
            if (scene == null || string.IsNullOrWhiteSpace(scene.Id) || !scene.Nodes.ContainsKey(scene.Start))
            {
                _logger.Warning($"[Companions] Scene {path} has no id or no start node; skipped.");
                continue;
            }

            // A reply or a node that points nowhere would strand the player mid-scene
            var targets = scene.Nodes.Values.SelectMany(n => n.Choices.Select(c => c.Next).Append(n.Next)).Where(t => !string.IsNullOrEmpty(t));
            var missing = targets.FirstOrDefault(t => !scene.Nodes.ContainsKey(t!));
            if (missing != null)
            {
                _logger.Warning($"[Companions] Scene {path} points to a missing node '{missing}'; skipped.");
                continue;
            }

            card.Scenes[scene.Id] = scene;
        }
    }

    private string ReadLocalNotes(string id)
    {
        try
        {
            var path = Path.Combine(CompanionConfigRegistration.ModFolder, "characters", $"{id}.local.md");
            if (!File.Exists(path))
            {
                return "";
            }

            _logger.Info($"[Companions] Using your local additions for {id} ({path}).");
            return File.ReadAllText(path).Replace("\r\n", "\n").Trim();
        }
        catch (Exception ex)
        {
            _logger.Warning($"[Companions] Could not read local notes for {id}: {ex.Message}");
            return "";
        }
    }

    private static string Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource) ?? throw new FileNotFoundException(resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
