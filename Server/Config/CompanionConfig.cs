using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Web.Models.Configs;
using SPTarkov.Server.Web.Services;

namespace SPTCompanions.Server.Config;

/// <summary>
/// User-facing settings. Lives in user/mods/&lt;mod&gt;/config.json and is editable live from the
/// SIC (Server Information Center) config editor. Kept flat on purpose so the editor shows it cleanly.
/// </summary>
public record CompanionConfig
{
    /// <summary>OpenAI-compatible endpoint. OpenRouter by default; any provider exposing /chat/completions works.</summary>
    [JsonPropertyName("apiBaseUrl")]
    public string ApiBaseUrl { get; set; } = "https://openrouter.ai/api/v1";

    /// <summary>
    /// Your API key. Leave empty to read it from the COMPANIONS_API_KEY or OPENROUTER_API_KEY
    /// environment variable instead.
    /// </summary>
    [JsonPropertyName("apiKey")]
    public string ApiKey { get; set; } = "";

    /// <summary>Model id exactly as the provider names it, e.g. an OpenRouter model slug.</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = "";

    [JsonPropertyName("temperature")]
    public double Temperature { get; set; } = 0.9;

    /// <summary>Upper bound on reply length in tokens.</summary>
    [JsonPropertyName("maxReplyTokens")]
    public int MaxReplyTokens { get; set; } = 500;

    [JsonPropertyName("requestTimeoutSeconds")]
    public int RequestTimeoutSeconds { get; set; } = 75;

    /// <summary>
    /// How much recent conversation (in characters, ~4 chars per token) is sent with every message.
    /// Older messages get folded into the companion's long-term memory.
    /// </summary>
    [JsonPropertyName("historyCharBudget")]
    public int HistoryCharBudget { get; set; } = 16000;

    /// <summary>Summarize old conversation into long-term memory instead of forgetting it.</summary>
    [JsonPropertyName("enableLongTermMemory")]
    public bool EnableLongTermMemory { get; set; } = true;

    [JsonPropertyName("memoryMaxChars")]
    public int MemoryMaxChars { get; set; } = 2500;

    /// <summary>How many of the player's recent raids the companion is told about (what could be seen of them from the hideout).</summary>
    [JsonPropertyName("raidsInContext")]
    public int RaidsInContext { get; set; } = 3;

    /// <summary>Post a "back from raid" note into the active companion's chat when a raid ends.</summary>
    [JsonPropertyName("postRaidChatNote")]
    public bool PostRaidChatNote { get; set; } = true;

    /// <summary>Post a note into the active companion's chat when a hideout upgrade completes.</summary>
    [JsonPropertyName("postHideoutChatNote")]
    public bool PostHideoutChatNote { get; set; } = true;

    /// <summary>Post a note into the active companion's chat when you complete a trader's task.</summary>
    [JsonPropertyName("postQuestChatNote")]
    public bool PostQuestChatNote { get; set; } = true;

    /// <summary>
    /// Let the companion comment on new raid, hideout and task notes when you open their chat, without
    /// being asked. Costs one AI reply each time there are new notes.
    /// </summary>
    [JsonPropertyName("reactToEvents")]
    public bool ReactToEvents { get; set; } = true;

    /// <summary>
    /// Loot runs: the story character keeps a kit of her own in your save and goes out with it once her
    /// story allows. Turn off to hide the page; her kit container is then removed from the save at the
    /// next game start, as long as it is empty.
    /// </summary>
    [JsonPropertyName("enableLootRuns")]
    public bool EnableLootRuns { get; set; } = true;

    /// <summary>
    /// Taking her along: once loot runs are open she can come on your next raid from home, as a friendly
    /// bot in her kit. Needs DLC - COD Head Pack 1 (her head) and the game client's part of this mod.
    /// Off hides the choice.
    /// </summary>
    [JsonPropertyName("enableRaidCompanion")]
    public bool EnableRaidCompanion { get; set; } = true;

    /// <summary>
    /// Her scenes about a place play in the raid, at the spot they are about, where that spot has been
    /// marked: the raid is paused while the two of you talk. Off, they all play in the menus, in her chat,
    /// once you are at the place.
    /// </summary>
    [JsonPropertyName("enableRaidScenes")]
    public bool EnableRaidScenes { get; set; } = true;

    /// <summary>
    /// Her work in the hideout: she can be put to work at an area she knows, and crafts there run
    /// faster while she is at it. Off hides the choice and leaves every craft at its own speed.
    /// </summary>
    [JsonPropertyName("enableHerWork")]
    public bool EnableHerWork { get; set; } = true;

    /// <summary>
    /// She can be found standing in the hideout when you walk around it, and F on her opens her chat.
    /// Off, she is only in the menus.
    /// </summary>
    [JsonPropertyName("enableHideoutRhea")]
    public bool EnableHideoutRhea { get; set; } = true;

    /// <summary>Show her in the hideout however early the story is and whatever she is doing (for testing).</summary>
    [JsonPropertyName("debugHideoutRhea")]
    public bool DebugHideoutRhea { get; set; }

    /// <summary>
    /// Her place in the hideout, whatever she is doing (for testing): poses of the card's places ("radio", "read"), several with commas, or
    /// "all". Another one each time the hideout is left for the main menu.
    /// </summary>
    [JsonPropertyName("debugHideoutPlace")]
    public string DebugHideoutPlace { get; set; } = "";

    /// <summary>
    /// Travel: where you extract is where you are. Each trader keeps to their own map, home (Ground Zero
    /// and Streets) is where the hideout, the stash, the flea market and Rhea are, and away from it you
    /// trade from what you carry. Off, every map and trader is open from the menus as in the base game.
    /// </summary>
    [JsonPropertyName("enableTravel")]
    public bool EnableTravel { get; set; } = true;

    /// <summary>
    /// Puts the player at a place at every game start (for testing): a place from travel.json such as
    /// "customs", or "home". Empty leaves them where they are.
    /// </summary>
    [JsonPropertyName("debugTravelAt")]
    public string DebugTravelAt { get; set; } = "";

    /// <summary>
    /// Travel: the road. The player may walk on foot to a neighbouring place (or home), as often as they
    /// have the energy and hydration for (road.json's cost), and something may happen on the way: a trading
    /// post, the BTR driver, a friendly group, trouble. The road ends at the place set out for. Nothing
    /// happens with travel off.
    /// </summary>
    [JsonPropertyName("enableRoad")]
    public bool EnableRoad { get; set; } = true;

    /// <summary>
    /// Forces what happens on the road (for testing): an encounter id from road.json, or "quiet". A
    /// comma-separated list is used in turn, one entry per road walked on the save. Empty rolls as usual.
    /// An entry may end in ":pass" or ":fail" to decide every gamble on that road.
    /// </summary>
    [JsonPropertyName("debugRoadEncounter")]
    public string DebugRoadEncounter { get; set; } = "";

    /// <summary>
    /// Roads as they were before tiredness and the night (for the older road tests): walking never tires
    /// the player, nor does a raid, and a road takes the same time by night as by day. Sleeping still works.
    /// </summary>
    [JsonPropertyName("debugPlainRoads")]
    public bool DebugPlainRoads { get; set; }

    /// <summary>
    /// Road perks counted as earned whatever the save has built (for testing): a comma-separated list of
    /// perk ids from road.json, or "all". Empty: only what the save has earned.
    /// </summary>
    [JsonPropertyName("debugRoadPerks")]
    public string DebugRoadPerks { get; set; } = "";

    /// <summary>An order from a trader away comes in after this many seconds, not the perk's minutes (for testing). 0: as the perk says.</summary>
    [JsonPropertyName("debugOrderSeconds")]
    public int DebugOrderSeconds { get; set; } = 0;

    /// <summary>Open the Loot Runs page before the story has unlocked it (for testing).</summary>
    [JsonPropertyName("debugUnlockRuns")]
    public bool DebugUnlockRuns { get; set; } = false;

    /// <summary>Let her go to every place at once, however few runs she has come home from (for testing).</summary>
    [JsonPropertyName("debugOpenPlaces")]
    public bool DebugOpenPlaces { get; set; } = false;

    /// <summary>
    /// Force how every loot run ends: "haul", "empty" or "hurt" (for testing). Empty means the dice
    /// decide. A forced haul also finds everything on the wish list that fits in her bag.
    /// </summary>
    [JsonPropertyName("debugRunOutcome")]
    public string DebugRunOutcome { get; set; } = "";

    [JsonPropertyName("maxPortraitKilobytes")]
    public int MaxPortraitKilobytes { get; set; } = 4096;

    /// <summary>Print the full prompt sent to the model in the server console (for tuning characters).</summary>
    [JsonPropertyName("debugLogPrompts")]
    public bool DebugLogPrompts { get; set; } = false;

    [JsonIgnore]
    public string EffectiveApiKey =>
        !string.IsNullOrWhiteSpace(ApiKey)
            ? ApiKey.Trim()
            : Environment.GetEnvironmentVariable("COMPANIONS_API_KEY")
              ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY")
              ?? "";
}

/// <summary>Loads config.json (creating it with defaults on first run) and registers it for DI.</summary>
public class CompanionConfigRegistration : IOnDIConstruct
{
    public static readonly JsonSerializerOptions FileJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string ModFolder =>
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? throw new InvalidOperationException("Mod folder not found");

    public static string ConfigPath => Path.Combine(ModFolder, "config.json");

    public static async Task OnDIConstructAsync(IServiceCollection serviceCollection, CancellationToken cancellationToken)
    {
        var config = await LoadAsync(cancellationToken);
        serviceCollection.AddSingleton(config);
    }

    private static async Task<CompanionConfig> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(ConfigPath))
        {
            var defaults = new CompanionConfig();
            await using var created = File.Create(ConfigPath);
            await JsonSerializer.SerializeAsync(created, defaults, FileJson, ct);
            return defaults;
        }

        try
        {
            await using var stream = File.OpenRead(ConfigPath);
            return await JsonSerializer.DeserializeAsync<CompanionConfig>(stream, FileJson, ct) ?? new CompanionConfig();
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"[Companions] config.json is not valid JSON ({ex.Message}). Using defaults until it is fixed.");
            return new CompanionConfig();
        }
    }
}

/// <summary>Exposes config.json in the SIC config editor.</summary>
[Injectable(InjectionType.Singleton)]
public class CompanionConfigEditorProvider(CompanionConfig config) : IConfigEditorConfigProvider
{
    public IEnumerable<ConfigEditorConfigRegistration> GetConfigs()
    {
        // The editor expects a path relative to the server root (e.g. user/mods/<folder>/config.json)
        var relativePath = Path.GetRelativePath(Directory.GetCurrentDirectory(), CompanionConfigRegistration.ConfigPath);
        yield return ConfigEditorConfigRegistration.Create(ModMetadata.Guid, ModMetadata.DisplayName, config, relativePath);
    }
}
