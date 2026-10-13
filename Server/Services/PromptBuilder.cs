using System.Text;
using System.Text.RegularExpressions;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

public record PlayerContext(string Name, string Side, int Level);

/// <summary>Facts about the player's game the companion should know: the hideout as built, and quest progress.</summary>
public record WorldState(
    IReadOnlyList<HideoutAreaState> Hideout,
    IReadOnlyDictionary<string, QuestStatusEnum> Quests,
    IReadOnlySet<string> LockedQuests,
    string Runs = "");

/// <summary>
/// Turns a companion's character card + memory + raid debriefs + chat history into the message list
/// sent to the model. Follows character-card conventions ({{char}}/{{user}}, example dialogue, greeting).
/// </summary>
[Injectable(InjectionType.Singleton)]
public partial class PromptBuilder(CompanionConfig config, TraitCatalog traits, CharacterCatalog characters)
{
    public List<LlmMessage> BuildChat(
        Companion companion,
        PlayerContext player,
        IReadOnlyList<RaidReport> raids,
        WorldState world,
        IReadOnlyList<string> storyNotes,
        IReadOnlyList<ChatMessage> log)
    {
        var messages = new List<LlmMessage> { new("system", Fill(BuildSystemPrompt(companion, player, raids, world, storyNotes), companion, player)) };

        // History not yet folded into memory, newest last, trimmed to the budget.
        var start = Math.Clamp(companion.MemorizedMessageCount, 0, log.Count);
        var budget = Math.Max(2000, config.HistoryCharBudget);
        var picked = new List<ChatMessage>();
        var used = 0;
        for (var i = log.Count - 1; i >= start; i--)
        {
            var cost = log[i].Text.Length + 16;
            if (picked.Count > 0 && used + cost > budget)
            {
                break;
            }

            picked.Add(log[i]);
            used += cost;
        }

        picked.Reverse();

        var history = new List<LlmMessage>();
        foreach (var message in picked)
        {
            var (role, content) = message.Role switch
            {
                ChatRoles.Companion => ("assistant", message.Text),
                ChatRoles.Event => ("user", $"[{message.Text}]"),
                _ => ("user", message.Text),
            };
            AppendMerged(history, role, Fill(content, companion, player));
        }

        // Most providers require the conversation to open with a user turn.
        if (history.Count == 0 || history[0].Role == "assistant")
        {
            history.Insert(0, new LlmMessage("user", "[The conversation begins.]"));
        }

        messages.AddRange(history);
        return messages;
    }

    public List<LlmMessage> BuildMemoryUpdate(Companion companion, PlayerContext player, IReadOnlyList<ChatMessage> excerpt)
    {
        var maxChars = Math.Max(500, config.MemoryMaxChars);
        var system = $"""
            You maintain the long-term memory of {companion.Name}, a companion character in an ongoing Escape from Tarkov roleplay chat with {player.Name}.
            Merge the important facts from the new conversation excerpt into the existing memory:
            things learned about {player.Name}, promises and plans, emotional moments, conflicts, running jokes, how their relationship is changing, and notable raids or items discussed.
            Write in third person as short bullet points ("- ..."). Keep important older facts, drop trivia, merge duplicates.
            Stay under {maxChars} characters. Output only the updated memory, nothing else.
            """;

        var transcript = new StringBuilder();
        foreach (var message in excerpt)
        {
            var speaker = message.Role switch
            {
                ChatRoles.Companion => companion.Name,
                ChatRoles.Event => "Note",
                _ => player.Name,
            };
            transcript.Append(speaker).Append(": ").AppendLine(Fill(message.Text, companion, player));
        }

        var user = $"""
            Existing memory:
            {(string.IsNullOrWhiteSpace(companion.Memory) ? "(empty)" : companion.Memory.Trim())}

            New conversation excerpt:
            {transcript}
            """;

        return [new LlmMessage("system", system), new LlmMessage("user", user)];
    }

    private string BuildSystemPrompt(Companion c, PlayerContext player, IReadOnlyList<RaidReport> raids, WorldState world, IReadOnlyList<string> storyNotes)
    {
        var card = characters.Get(c.BuiltIn);
        var sb = new StringBuilder();
        sb.AppendLine("This is an ongoing, immersive roleplay chat set in the world of Escape from Tarkov: the Norvinsk region, sealed off after the TerraGroup scandal, where PMCs of USEC and BEAR, Scavs, Rogues, cultists and bosses fight over loot and survival.");
        sb.AppendLine($"You are {{{{char}}}}. {{{{user}}}} is a {player.Side} PMC (level {player.Level}) and {{{{char}}}}'s partner. The two of you talk between raids, back at the hideout.");
        sb.AppendLine();
        sb.AppendLine("## How to write");
        sb.AppendLine("- Write only {{char}}'s side: dialogue, optionally with brief actions in *asterisks*. Never write {{user}}'s words, thoughts or actions.");
        sb.AppendLine("- Stay in character. Don't mention being an AI, a language model or a video game unless {{char}} would.");
        sb.AppendLine("- Keep it conversational: usually one to three short paragraphs. Match {{user}}'s energy; go longer only when asked or when telling a story.");
        sb.AppendLine("- Use your character, memories and the raid debriefs naturally. Don't invent details of {{user}}'s raids beyond the debriefs; if asked about something you weren't told, react in character (ask, guess, or admit it).");
        sb.AppendLine("- Lines in [square brackets] are notes about things that just happened (a raid, work on the hideout), not something {{user}} said. If the conversation ends on such notes, open with {{char}}'s own reaction to them, the way someone who lives there would bring it up.");
        sb.AppendLine("- Tarkov is brutal: profanity, dark humor and talk of violence are fine when they fit the character.");
        if (!string.IsNullOrWhiteSpace(c.SpeechStyle))
        {
            sb.AppendLine($"- Speech style: {c.SpeechStyle.Trim()}");
        }

        sb.AppendLine();
        sb.AppendLine("## {{char}}");
        sb.AppendLine($"Name: {c.Name}");
        if (!string.IsNullOrWhiteSpace(c.Callsign))
        {
            sb.AppendLine($"Callsign: {c.Callsign.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(c.Tagline))
        {
            sb.AppendLine(c.Tagline.Trim());
        }

        if (!string.IsNullOrWhiteSpace(c.Personality))
        {
            sb.AppendLine(c.Personality.Trim());
        }

        if (!string.IsNullOrWhiteSpace(card?.LocalNotes))
        {
            sb.AppendLine();
            sb.AppendLine(card!.LocalNotes);
        }

        var traitLines = c.Traits
            .Select(traits.Get)
            .Where(t => t != null)
            .Select(t => $"- {t!.Label}: {t.Prompt}")
            .ToList();
        if (traitLines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Traits");
            traitLines.ForEach(line => sb.AppendLine(line));
        }

        if (!string.IsNullOrWhiteSpace(c.Scenario))
        {
            sb.AppendLine();
            sb.AppendLine("## Scenario");
            sb.AppendLine(c.Scenario.Trim());
        }

        if (card is { Stages.Count: > 0 })
        {
            var stage = card.Stages[Math.Clamp(c.StoryStage, 0, card.Stages.Count - 1)];
            if (!string.IsNullOrWhiteSpace(stage.Relationship))
            {
                sb.AppendLine();
                sb.AppendLine("## Where things stand between {{char}} and {{user}} right now");
                sb.AppendLine(stage.Relationship.Trim());
            }
        }

        if (storyNotes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## How {{user}} has dealt with {{char}} so far (she remembers)");
            foreach (var note in storyNotes)
            {
                sb.AppendLine($"- {note.Trim()}");
            }
        }

        var jobs = DescribeJobs(card, world.Quests, world.LockedQuests);
        if (jobs.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Jobs {{char}} has given {{user}} (through the trade screen; these are the only ones)");
            sb.AppendLine(jobs);
        }

        var hideoutSection = DescribeHideout(card?.Hideout, world.Hideout);
        if (hideoutSection.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## The hideout right now (this is where the two of you are talking)");
            sb.AppendLine("Each area is exactly as its line says at its current level, and no better equipped. Never give an area furniture, tools or comforts its line doesn't mention.");
            sb.AppendLine(hideoutSection);
        }

        if (!string.IsNullOrWhiteSpace(world.Runs))
        {
            sb.AppendLine();
            sb.AppendLine("## {{char}}'s own runs (these are facts; notes starting \"Loot run\" are about them, not about {{user}}'s raids)");
            sb.AppendLine(world.Runs);
        }

        if (!string.IsNullOrWhiteSpace(c.Memory))
        {
            sb.AppendLine();
            sb.AppendLine("## Memories ({{char}} remembers these from earlier conversations)");
            sb.AppendLine(c.Memory.Trim());
        }

        var recentRaids = raids.OrderByDescending(r => r.EndedAt).Take(Math.Max(0, config.RaidsInContext)).ToList();
        if (recentRaids.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Recent raids (debriefs of {{user}}'s raids, newest first; {{char}} was not in them)");
            foreach (var raid in recentRaids)
            {
                sb.AppendLine($"- {RelativeTime(raid.EndedAt)}: {Describe(raid)}");
            }
        }

        if (!string.IsNullOrWhiteSpace(c.ExampleDialogue))
        {
            sb.AppendLine();
            sb.AppendLine("## Example dialogue (style reference only, not real past events)");
            sb.AppendLine(c.ExampleDialogue.Trim());
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// The character's own quests and where the player stands on each, so chat never contradicts the
    /// quest log. The quests themselves are run by the game; this only describes them. Quests the
    /// player can't take yet are left out: they belong to parts of the story that haven't happened.
    /// </summary>
    public static string DescribeJobs(CharacterCard? card, IReadOnlyDictionary<string, QuestStatusEnum> quests, IReadOnlySet<string> locked)
    {
        if (card == null || card.Jobs.Count == 0)
        {
            return "";
        }

        var sb = new StringBuilder();
        foreach (var job in card.Jobs.Where(j => !locked.Contains(j.QuestId)))
        {
            var known = quests.TryGetValue(job.QuestId, out var status);
            var (state, text) = !known || status is QuestStatusEnum.Locked or QuestStatusEnum.AvailableForStart or QuestStatusEnum.AvailableAfter
                ? ("offered, {{user}} has not taken it yet", job.Brief)
                : status is QuestStatusEnum.Success
                    ? ("done", string.IsNullOrWhiteSpace(job.Done) ? job.Brief : job.Done)
                    : status is QuestStatusEnum.Started or QuestStatusEnum.AvailableForFinish
                        ? ("{{user}} took it and has not delivered yet", job.Brief)
                        : ("it fell through", job.Brief);
            sb.AppendLine($"- {job.Name} ({state}): {text.Trim()}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// The hideout as it really is in the player's profile. A character card can say what each area
    /// (or its absence) is like to live with; anything it doesn't mention is listed plainly.
    /// </summary>
    public static string DescribeHideout(HideoutScene? scene, IReadOnlyList<HideoutAreaState> areas)
    {
        if (areas.Count == 0)
        {
            return "";
        }

        var sb = new StringBuilder();
        var described = new HashSet<HideoutAreas>();
        if (scene != null)
        {
            if (!string.IsNullOrWhiteSpace(scene.Intro))
            {
                sb.AppendLine(scene.Intro.Trim());
            }

            foreach (var (areaName, text) in scene.Areas)
            {
                if (!Enum.TryParse<HideoutAreas>(areaName, ignoreCase: true, out var type))
                {
                    continue;
                }

                var level = areas.FirstOrDefault(a => a.Type == type)?.Level ?? 0;
                if (level > 0 && text.At(level) is { Length: > 0 } built)
                {
                    sb.AppendLine($"- {HideoutReportService.AreaName(type)} (level {level}): {built}");
                    described.Add(type);
                }
                else if (level == 0 && !string.IsNullOrWhiteSpace(text.Missing))
                {
                    sb.AppendLine($"- {text.Missing.Trim()}");
                }
            }
        }

        var others = areas
            .Where(a => a.Level > 0 && !described.Contains(a.Type))
            .Select(a => $"{HideoutReportService.AreaName(a.Type)} (level {a.Level})")
            .ToList();
        if (others.Count > 0)
        {
            sb.AppendLine($"{(described.Count > 0 ? "Also built" : "Built so far")}: {string.Join(", ", others)}.");
        }

        var building = areas.Where(a => a.Constructing).Select(a => HideoutReportService.AreaName(a.Type)).ToList();
        if (building.Count > 0)
        {
            sb.AppendLine($"Under construction right now: {string.Join(", ", building)}.");
        }

        return sb.ToString().TrimEnd();
    }

    public static string Describe(RaidReport raid)
    {
        var sb = new StringBuilder();
        sb.Append($"{raid.Map}{(raid.AsScav ? " (as a Scav)" : "")}: {raid.Outcome}");
        if (raid.Minutes > 0)
        {
            sb.Append($" after {raid.Minutes} min");
        }

        sb.Append('.');
        if (!string.IsNullOrEmpty(raid.KilledBy))
        {
            sb.Append($" Killed by {raid.KilledBy}.");
        }

        if (raid.Kills.Count > 0)
        {
            sb.Append($" Kills ({raid.Kills.Count}): {string.Join("; ", raid.Kills.Take(8))}{(raid.Kills.Count > 8 ? "; ..." : "")}.");
        }

        if (raid.Loot.Count > 0)
        {
            sb.Append($" Notable found-in-raid loot: {string.Join(", ", raid.Loot)}");
            if (raid.LootValue > 0)
            {
                sb.Append($" (~{raid.LootValue:N0} roubles total)");
            }

            sb.Append('.');
        }

        return sb.ToString();
    }

    private static string RelativeTime(long unixSeconds)
    {
        var ago = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        return ago.TotalMinutes switch
        {
            < 2 => "Just now",
            < 60 => $"{(int)ago.TotalMinutes} minutes ago",
            < 120 => "An hour ago",
            < 60 * 24 => $"{(int)ago.TotalHours} hours ago",
            < 60 * 48 => "Yesterday",
            _ => $"{(int)ago.TotalDays} days ago",
        };
    }

    private static void AppendMerged(List<LlmMessage> list, string role, string content)
    {
        if (list.Count > 0 && list[^1].Role == role)
        {
            list[^1] = list[^1] with { Content = list[^1].Content + "\n\n" + content };
            return;
        }

        list.Add(new LlmMessage(role, content));
    }

    /// <summary>Replaces {{char}}/{{user}} (and the &lt;BOT&gt;/&lt;USER&gt; variants some cards use).</summary>
    public static string Fill(string text, Companion companion, PlayerContext player)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var charName = string.IsNullOrWhiteSpace(companion.Name) ? "Companion" : companion.Name.Trim();
        text = CharToken().Replace(text, charName);
        return UserToken().Replace(text, player.Name);
    }

    [GeneratedRegex(@"\{\{char\}\}|<BOT>|<CHAR>", RegexOptions.IgnoreCase)]
    private static partial Regex CharToken();

    [GeneratedRegex(@"\{\{user\}\}|<USER>", RegexOptions.IgnoreCase)]
    private static partial Regex UserToken();
}
