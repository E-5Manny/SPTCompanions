using System.Text;
using System.Text.RegularExpressions;
using SPTarkov.DI.Annotations;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

public record PlayerContext(string Name, string Side, int Level);

/// <summary>
/// Turns a companion's character card + memory + raid debriefs + chat history into the message list
/// sent to the model. Follows character-card conventions ({{char}}/{{user}}, example dialogue, greeting).
/// </summary>
[Injectable(InjectionType.Singleton)]
public partial class PromptBuilder(CompanionConfig config, TraitCatalog traits)
{
    public List<LlmMessage> BuildChat(
        Companion companion,
        PlayerContext player,
        IReadOnlyList<RaidReport> raids,
        IReadOnlyList<ChatMessage> log)
    {
        var messages = new List<LlmMessage> { new("system", Fill(BuildSystemPrompt(companion, player, raids), companion, player)) };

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

    private string BuildSystemPrompt(Companion c, PlayerContext player, IReadOnlyList<RaidReport> raids)
    {
        var sb = new StringBuilder();
        sb.AppendLine("This is an ongoing, immersive roleplay chat set in the world of Escape from Tarkov: the Norvinsk region, sealed off after the TerraGroup scandal, where PMCs of USEC and BEAR, Scavs, Rogues, cultists and bosses fight over loot and survival.");
        sb.AppendLine($"You are {{{{char}}}}. {{{{user}}}} is a {player.Side} PMC (level {player.Level}) and {{{{char}}}}'s partner. The two of you talk between raids, back at the hideout.");
        sb.AppendLine();
        sb.AppendLine("## How to write");
        sb.AppendLine("- Write only {{char}}'s side: dialogue, optionally with brief actions in *asterisks*. Never write {{user}}'s words, thoughts or actions.");
        sb.AppendLine("- Stay in character. Don't mention being an AI, a language model or a video game unless {{char}} would.");
        sb.AppendLine("- Keep it conversational: usually one to three short paragraphs. Match {{user}}'s energy; go longer only when asked or when telling a story.");
        sb.AppendLine("- Use your character, memories and the raid debriefs naturally. Don't invent details of {{user}}'s raids beyond the debriefs; if asked about something you weren't told, react in character (ask, guess, or admit it).");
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
