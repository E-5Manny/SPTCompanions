using System.Text;
using System.Text.RegularExpressions;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>Who the companion is talking to: the name they go by (the profile's, or the PMC's), the PMC, and how they describe themselves.</summary>
public record PlayerContext(string Name, string Side, int Level, PlayerProfile? Profile = null);

/// <summary>Facts about the player's game the companion should know: the hideout as built, and quest progress.</summary>
public record WorldState(
    IReadOnlyList<HideoutAreaState> Hideout,
    IReadOnlyDictionary<string, QuestStatusEnum> Quests,
    IReadOnlySet<string> LockedQuests,
    string Runs = "",
    string Presence = "",
    long? Clock = null,
    string Radio = "",
    string Cat = "",
    string Scav = "",
    string Road = "");

/// <summary>
/// Turns a companion's character card + memory + what they saw of the player's raids + chat history
/// into the message list sent to the model. Follows character-card conventions ({{char}}/{{user}},
/// example dialogue, greeting).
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
        var card = characters.Get(companion.BuiltIn);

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

                // The note she is about to answer also says how to take it; older ones are only what she saw
                ChatRoles.Event => ("user", $"[{Note(message, raids, card, answering: ReferenceEquals(message, picked[^1]))}]"),
                _ when message.Radio == true => ("user", $"(On the radio) {message.Text}"),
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

    public List<LlmMessage> BuildMemoryUpdate(Companion companion, PlayerContext player, IReadOnlyList<RaidReport> raids, IReadOnlyList<ChatMessage> excerpt)
    {
        var maxChars = Math.Max(500, config.MemoryMaxChars);
        var system = $"""
            You maintain the long-term memory of {companion.Name}, a companion character in an ongoing Escape from Tarkov roleplay chat with {player.Name}{(string.IsNullOrWhiteSpace(player.Profile?.Pronouns) ? "" : $" ({player.Profile!.Pronouns.Trim()})")}.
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
            } + (message.Radio == true ? " (on the radio)" : "");
            // What goes into her memory of a raid is what she saw of it, not the player's own tally
            var text = message.Role == ChatRoles.Event ? Note(message, raids, characters.Get(companion.BuiltIn), answering: false) : message.Text;
            transcript.Append(speaker).Append(": ").AppendLine(Fill(text, companion, player));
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
        var about = DescribePlayer(player.Profile);
        if (about.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## {{user}}, as {{user}} describes themselves (take it as true)");
            sb.AppendLine(about);
        }
        sb.AppendLine();
        sb.AppendLine("## How to write");
        sb.AppendLine("- Write only {{char}}'s side: dialogue, optionally with brief actions in *asterisks*. Never write {{user}}'s words, thoughts or actions.");
        sb.AppendLine(string.IsNullOrWhiteSpace(player.Profile?.Pronouns)
            ? "- {{user}} hasn't said which pronouns to use: when {{char}} speaks of {{user}}, use their name or \"they\"."
            : $"- {{{{user}}}}'s pronouns are {player.Profile!.Pronouns.Trim()}. Use them whenever {{{{char}}}} speaks of {{{{user}}}}.");
        sb.AppendLine("- Stay in character. Don't mention being an AI, a language model or a video game unless {{char}} would.");
        sb.AppendLine("- Keep it conversational: usually one to three short paragraphs. Match {{user}}'s energy; go longer only when asked or when telling a story.");
        sb.AppendLine("- {{char}} stays at the hideout while {{user}} is out. About a raid {{char}} knows only what could be seen when {{user}} came back (the lines under \"{{user}}'s raids, as {{char}} saw them\") and whatever {{user}} has said about it since. Not how many were killed or who they were, not what happened out there, not the way out, not the minutes. Never state any of that unless {{user}} said it. A guess is spoken as a guess, and what {{char}} wants to know, {{char}} asks.");
        sb.AppendLine("- The same goes for {{user}}'s dealings with the traders: {{char}} can tell that a job was settled, not for which trader or what it was, unless {{user}} says. Only the jobs {{char}} gave are {{char}}'s to know about.");
        sb.AppendLine("- When {{user}} comes back, don't sum the raid up and don't list what was seen. Do what a person who had been waiting would do, in {{char}}'s own way: one thing noticed, one question, or something practical. A line or two is often enough, and not every return is an event.");
        sb.AppendLine("- Lines in [square brackets] are notes about things that just happened (a raid, work on the hideout, time passing), not something {{user}} said. If the conversation ends on such notes, open with {{char}}'s own reaction to them, the way someone who lives there would bring it up. When a note says time has passed, it has: pick up from there, not from where the talk left off.");
        if (card is { Scenes.Count: > 0 })
        {
            // Scripted scenes mark another speaker's paragraphs; the chat draws those as that speaker's own bubble
            sb.AppendLine("- In {{char}}'s earlier lines, a paragraph that opens with a name in square brackets, such as [Tower], was somebody else speaking (a voice on the radio), marked so it is clear who said it. Those words are not {{char}}'s. Never write such a paragraph: in the replies only {{char}} speaks.");
        }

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
        if (hideoutSection.Length > 0 && !string.IsNullOrWhiteSpace(world.Road))
        {
            // Away together: the bunker's furniture is left out, or she borrows it for wherever they are
            sb.AppendLine();
            sb.AppendLine("## The hideout, back home");
            sb.AppendLine("They are away together; neither of them is there, and nothing of the bunker is around them now.");
        }
        else if (hideoutSection.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine(string.IsNullOrWhiteSpace(world.Radio)
                ? "## The hideout right now (this is where the two of you are talking)"
                : "## The hideout right now ({{char}} is here; {{user}} is away and on the radio)");
            sb.AppendLine("Each area is exactly as its line says at its current level, and no better equipped. Never give an area furniture, tools or comforts its line doesn't mention.");
            sb.AppendLine(hideoutSection);
            if (!string.IsNullOrWhiteSpace(world.Cat))
            {
                sb.AppendLine(world.Cat);
            }
        }

        if (!string.IsNullOrWhiteSpace(world.Scav))
        {
            sb.AppendLine();
            sb.AppendLine("## {{user}}'s Scav runs");
            sb.AppendLine(world.Scav);
        }

        if (!string.IsNullOrWhiteSpace(world.Presence))
        {
            sb.AppendLine();
            sb.AppendLine("## What {{char}} is doing right now");
            sb.AppendLine(world.Presence);
        }

        if (!string.IsNullOrWhiteSpace(world.Radio))
        {
            sb.AppendLine();
            sb.AppendLine("## On the radio right now");
            sb.AppendLine(world.Radio);
        }

        if (!string.IsNullOrWhiteSpace(world.Road))
        {
            sb.AppendLine();
            sb.AppendLine("## On the road with {{user}} (this is where the two of you are talking, face to face)");
            sb.AppendLine(world.Road);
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
            sb.AppendLine(recentRaids.Any(r => r.Along != null)
                ? "## {{user}}'s raids, as {{char}} knows them: from the hideout, or out there beside {{user}} when she came along (newest first; this is all {{char}} knows of them unless {{user}} has told more)"
                : "## {{user}}'s raids, as {{char}} saw them from the hideout (newest first; this is all {{char}} knows of them unless {{user}} has told more)");
            foreach (var raid in recentRaids)
            {
                // Dated by the story's clock; reports from before it by the real one
                var when = world.Clock is { } now && raid.StoryAt is { } at ? StoryClock.Ago(now, at) : RelativeTime(raid.EndedAt);
                sb.AppendLine($"- {when}: {Seen(raid)}");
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

    /// <summary>The player's profile as lines for the prompt; empty when they haven't filled it in.</summary>
    public static string DescribePlayer(PlayerProfile? profile)
    {
        if (profile == null)
        {
            return "";
        }

        var sb = new StringBuilder();
        void Line(string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                sb.AppendLine($"- {label}: {value.Trim()}");
            }
        }

        Line("Gender", profile.Gender);
        Line("Pronouns", profile.Pronouns);
        Line("Age", profile.Age);
        Line("Looks", profile.Appearance);
        Line("Before Tarkov, and who they are", profile.Background);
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

    /// <summary>
    /// A raid as someone who stayed at the hideout saw it: where {{user}} said they were going, about
    /// how long they were gone, the state they came back in, whether there had been shooting, and
    /// what stood out as they unpacked. Kills, killers, the way out and the minutes are left out on
    /// purpose: the companion wasn't there, and a model that is given them recites them.
    /// With <paramref name="told"/> it is the raid as {{user}} tells it in a debrief: a raid that went
    /// on somewhere else (a transit, or with travel an extract away from home) is told too, not just
    /// that it happened.
    /// </summary>
    public static string Seen(RaidReport raid, bool told = false)
    {
        if (raid.AsScav)
        {
            return ScavSeen(raid);
        }

        if (raid.Along is { } along)
        {
            return AlongSeen(raid, along);
        }

        var ending = Ending(raid);
        var onward = ending == RaidEndings.Transit || raid.Away == true;
        var sb = new StringBuilder();
        if (!told && raid.TripMaps is { Count: > 0 } before)
        {
            // The last raid of a long trip: she saw them leave for the first place and come home now
            sb.Append($"{{{{user}}}} has been away on a long trip, {before.Count + 1} raids out and back: they set out for {before[0]}"
                      + $" and {(raid.Woke != null ? "the last place they went was" : "came home by way of")} {raid.Map}. They were gone a long time.");
        }
        else
        {
            sb.Append($"{{{{user}}}} went out to {raid.Map}");
            if (onward && !told)
            {
                return sb.Append(" and has gone on from there to somewhere else without coming back first.").ToString();
            }

            sb.Append(raid.Minutes switch
            {
                <= 0 => ".",
                < 8 => told && onward ? " and was there only minutes." : " and was back within minutes.",
                < 20 => told && onward ? " and was there a short while." : " and was gone a short while.",
                < 35 => told && onward ? " and was there about half an hour." : " and was gone about half an hour.",
                < 50 => told && onward ? " and was there the better part of an hour." : " and was gone the better part of an hour.",
                _ => told && onward ? " and was there a long time." : " and was gone a long time.",
            });
        }

        sb.Append(ending switch
        {
            RaidEndings.Killed or RaidEndings.Missing when raid.Woke is { Length: > 0 } woke => " " + woke,
            RaidEndings.Transit => " They went straight on from there to the next place.",
            _ when raid.Away == true => " They got out there and stopped a while before going on.",
            RaidEndings.Survived => " They walked back in on their own feet.",
            RaidEndings.RunThrough => " They had turned around almost at once.",
            RaidEndings.Killed => " It went badly: they came back hurt and without the gear they left with.",
            RaidEndings.Missing => " They did not get out in time, and came back much later without the gear they left with.",
            RaidEndings.Left => " They broke it off and came back early.",
            _ => " They are back.",
        });

        var fought = raid.Kills.Count switch
        {
            0 => "",
            < 3 => " They had used their weapon.",
            < 6 => " They had been in a real fight, by the state of their magazines.",
            _ => " They had been in a lot of shooting, by the state of their magazines.",
        };
        sb.Append(fought);
        if (ending is RaidEndings.Survived or RaidEndings.RunThrough && raid.Away != true)
        {
            sb.Append(raid.Loot.Count == 0 ? " They brought nothing back worth unpacking."
                : (raid.LootValue switch
                {
                    < 40_000 => " They brought a few things back.",
                    < 200_000 => " They brought a decent haul back.",
                    _ => " They brought a heavy haul back.",
                }) + $" What caught the eye as it was unpacked: {StackCount().Replace(raid.Loot[0], "")}.");
        }

        return sb.ToString();
    }

    /// <summary>
    /// A raid {{char}} came on: she was there, so she knows the map, the fight, how {{user}} came out and
    /// her own part. Still no exit names, weapons, distances or minutes: what she saw, not a debrief sheet.
    /// </summary>
    private static string AlongSeen(RaidReport raid, RaidAlong along)
    {
        var sb = new StringBuilder($"{{{{char}}}} went out to {raid.Map} with {{{{user}}}}, in her own kit, on their raid");
        sb.Append(raid.Minutes switch
        {
            <= 0 => ".",
            < 8 => "; it was over within minutes.",
            < 20 => "; they were out a short while.",
            < 35 => "; they were out about half an hour.",
            < 50 => "; they were out the better part of an hour.",
            _ => "; they were out a long time.",
        });

        var fought = raid.Kills.Count + along.Kills;
        sb.Append(fought switch
        {
            0 => " There was no real shooting.",
            < 3 => " There was some shooting.",
            < 6 => " They were in a real fight together.",
            _ => " They were in a lot of shooting together.",
        });
        sb.Append(along.Kills switch
        {
            0 => "",
            1 => " {{char}} put one down herself.",
            _ => $" {{{{char}}}} put {along.Kills} down herself.",
        });

        var ending = Ending(raid);
        var stays = along.Stays == true;
        if (along.Withdrew)
        {
            sb.Append(" Partway through, {{char}} was hit and went down; the last she saw, {{user}} was still on their feet."
                      + " She came to hurt, got herself out and made her own way back to the bunker on her own, and doesn't remember much of the middle.");
            sb.Append(ending switch
            {
                RaidEndings.Killed or RaidEndings.Missing =>
                    " {{user}} did not make it out either: it went wrong for both of them in the same fight."
                    + (raid.Woke is { Length: > 0 } woke
                        ? " " + woke.Replace("It went badly. ", "")
                        : " {{user}} came back hurt and without the gear they left with.")
                    + " They are both home now, both the worse for it, and neither saw how the other got back.",
                RaidEndings.Transit => " {{user}} went on without her, straight through to the next place.",
                _ when raid.Away == true => " {{user}} got out there without her and went on with their trip alone.",
                _ => " {{user}} made it back on their own.",
            });
        }
        else
        {
            sb.Append(ending switch
            {
                RaidEndings.Killed or RaidEndings.Missing => " {{user}} went down out there and {{char}} could not get to them; she made her own way home."
                                                            + (raid.Woke is { Length: > 0 } woke ? " " + woke : " {{user}} came back hurt and without the gear they left with."),
                RaidEndings.Transit when stays => " They got through to the next place together and went straight on; {{char}} is still with {{user}}.",
                RaidEndings.Transit => " They got through to the next place; {{user}} went straight on from there, and {{char}} made her own way back to the bunker.",
                _ when raid.Away == true && stays => $" They got out together at {raid.Map} and are still out there together: {{{{char}}}} did not go home, she stays with {{{{user}}}} for the rest of the trip and comes home only with them.",
                _ when raid.Away == true => " They got out together on the far side; {{user}} went on from there, and {{char}} made her own way back to the bunker.",
                RaidEndings.Left => " They broke it off and came back early together.",
                _ => " They got out together and walked home side by side.",
            });
            if (along.Hurt)
            {
                sb.Append(" {{char}} walked out hurt, though, and knows she is benched for a while.");
            }
        }

        if (ending is RaidEndings.Survived or RaidEndings.RunThrough && raid.Away != true && raid.Loot.Count > 0)
        {
            sb.Append($" {{{{user}}}} came out carrying {StackCount().Replace(raid.Loot[0], "")}, among other things.");
        }

        return sb.ToString();
    }

    /// <summary>
    /// A Scav run as the story has it: {{user}} didn't go out. One of Fence's Scavs went on their word
    /// and left the bag upstairs (or, once there is one, in the Scav case), or didn't come back. Nobody
    /// sees him: the bag is all she saw. A run from before she knew about the arrangement isn't told at all.
    /// </summary>
    private static string ScavSeen(RaidReport raid)
    {
        if (raid.Hidden == true)
        {
            return "{{user}} was busy with business of their own for a while. What it was, nobody has told {{char}}.";
        }

        var sb = new StringBuilder($"One of Fence's Scavs went out to {raid.Map} on {{{{user}}}}'s word; {{{{user}}}} didn't go out themselves.");
        switch (Ending(raid))
        {
            case RaidEndings.Killed or RaidEndings.Missing:
                return sb.Append(" He never came back. {{user}} was never in danger, and Fence will find another man in time.").ToString();
            case RaidEndings.Left:
                return sb.Append(" He came back early with nothing.").ToString();
            case RaidEndings.Transit:
                return sb.Append(" He went on from there to somewhere else instead of coming back.").ToString();
        }

        // Nobody sees him: he leaves the bag upstairs and calls down, or, once there is a Scav case, drops it there and goes
        var when = Ending(raid) == RaidEndings.RunThrough ? "almost at once" : raid.Minutes switch
        {
            <= 0 => "",
            < 8 => "within minutes",
            < 20 => "after a short while",
            < 35 => "after about half an hour",
            < 50 => "after the better part of an hour",
            _ => "after a long time",
        };
        sb.Append(when.Length == 0 ? " He came back" : $" He was back {when}");
        sb.Append(raid.ViaCase == true
            ? ", left the bag in the Scav case and went without a word. Nobody saw him."
            : ", left the bag upstairs for {{user}}, called down the stairs to say so, and went.");
        sb.Append(raid.Kills.Count switch
        {
            < 3 => "",
            < 6 => " There was blood on the bag: wherever he went, there had been a fight.",
            _ => " There was a lot of blood on the bag: wherever he went, there had been a lot of shooting.",
        });
        sb.Append(raid.Loot.Count == 0 ? " The bag had nothing in it worth unpacking."
            : (raid.LootValue switch
            {
                < 40_000 => " It was a light bag.",
                < 200_000 => " It was a decent haul.",
                _ => " It was a heavy haul.",
            }) + $" What caught the eye as it was unpacked: {StackCount().Replace(raid.Loot[0], "")}.");
        return sb.ToString();
    }

    /// <summary>
    /// A chat note as the model is given it. The notes about a raid and about a finished task are
    /// written for the player and carry what only the player knows (kills and minutes; which trader
    /// and which task), so here they are swapped for what the companion could tell. The note being
    /// answered also carries a way of taking it: for a raid a different one from raid to raid, so
    /// that every return doesn't get the same greeting.
    /// </summary>
    public static string Note(ChatMessage message, IReadOnlyList<RaidReport> raids, CharacterCard? card, bool answering)
    {
        // A note that carries its own words for the model (she was let sleep, time passed)
        if (!string.IsNullOrWhiteSpace(message.About))
        {
            return message.About + (answering && message.Debrief == true
                ? " Take it as a whole: a few lines, the one thing that matters to {{char}}, never a list back."
                : "");
        }

        if (TaskNote().Match(message.Text) is { Success: true } task)
        {
            // A job of the character's own is theirs to know about, and the jobs list says how it went
            var name = task.Groups[1].Value;
            return card?.Jobs.Any(j => j.Name == name) == true
                ? $"{{{{user}}}} has delivered on the job {{{{char}}}} gave them, \"{name}\"."
                : "{{user}} has settled a job with one of the traders and come back paid. Which trader and what the job was, nobody has told {{char}}."
                  + (answering ? " It is {{user}}'s own business: it rates a passing line at most, and {{char}} may as well talk about something else." : "");
        }

        var raid = raids.FirstOrDefault(r => r.Headline.Length > 0 && r.Headline == message.Text && r.EndedAt == message.CreatedAt)
                   ?? raids.FirstOrDefault(r => r.Headline.Length > 0 && r.Headline == message.Text);
        if (raid == null)
        {
            // A raid too old to still be on record: that it happened is all that is left of it
            return RaidNote().IsMatch(message.Text) ? "{{user}} came back from a raid." : message.Text;
        }

        var seen = Seen(raid);
        if (answering && raid.Along is { } came)
        {
            var end = Ending(raid);
            if (end is RaidEndings.Killed or RaidEndings.Missing || came.Withdrew)
            {
                // Home, one or both of them hurt, and the first time they have seen each other since it went wrong
                return $"{seen} This is the first {{{{char}}}} and {{{{user}}}} have seen of each other since. {{{{char}}}} looks {{{{user}}}} over before anything else, and keeps her own part short.";
            }

            // She was there: no homecoming to greet, a raid to look back on together
            var alongTakes = new[]
            {
                "This time {{char}} goes over one moment of it the way she would in an after-action, briefly, and asks what {{user}} saw.",
                "This time {{char}} checks {{user}} over first, then her own kit, and says little.",
                "This time {{char}} says once what she would do differently next time, and leaves it there.",
                "This time {{char}} is quiet about the fight and talks about something small from out there instead.",
            };
            var where = came.Stays == true && (raid.Away == true || end == RaidEndings.Transit)
                ? " There is no door and no homecoming: they are still out there together, stopped somewhere near where they got out, catching their breath. {{char}} was beside {{user}} the whole raid; nothing needs telling her."
                : "";
            return $"{seen}{where} {alongTakes[Pick(raid.Id, alongTakes.Length)]}";
        }

        if (!answering || raid.Away == true || raid.Hidden == true || Ending(raid) is RaidEndings.Killed or RaidEndings.Missing or RaidEndings.Transit)
        {
            return seen;
        }

        if (raid.AsScav)
        {
            // It was the player's arrangement and not a homecoming: it rates less than a raid of their own
            var scavTakes = new[]
            {
                "This time {{char}} has an opinion about Scavs in the bunker, and it gets a line at most.",
                "This time {{char}} cares more about what is in the bag than about the man who brought it.",
                "This time {{char}} mentions Fence's man in passing and talks about something else.",
                "This time {{char}} says little about it: it is {{user}}'s arrangement, not hers.",
            };
            return $"{seen} {{{{user}}}} was at the hideout all along: this is no homecoming. {scavTakes[Pick(raid.Id, scavTakes.Length)]}";
        }

        var takes = new[]
        {
            "This time {{char}} looks {{user}} over before saying a word about it.",
            "This time {{char}} is plainly glad to have {{user}} back, and lets it show for a moment before anything else.",
            "This time {{char}} says little about it and leaves it to {{user}} to tell it or not.",
            "This time {{char}} asks about the one thing that stood out, and nothing else.",
            "This time {{char}} makes one dry remark and goes back to what {{char}} was doing.",
            "This time {{char}} is busy with something else, and the raid gets a line at most.",
        };
        return $"{seen} {takes[Pick(raid.Id, takes.Length)]}";
    }

    /// <summary>One of <paramref name="count"/> ways of taking a raid, the same every time for the same raid.</summary>
    private static int Pick(string id, int count) => (int)((uint)id.Aggregate(17, (hash, c) => unchecked(hash * 31 + c)) % count);

    /// <summary>How a raid ended; reports saved before that was kept say it in words only.</summary>
    private static string Ending(RaidReport raid) =>
        raid.Ending.Length > 0 ? raid.Ending
        : raid.Outcome.StartsWith("survived", StringComparison.Ordinal) ? RaidEndings.Survived
        : raid.Outcome.StartsWith("extracted, but", StringComparison.Ordinal) ? RaidEndings.RunThrough
        : raid.Outcome.StartsWith("transited", StringComparison.Ordinal) ? RaidEndings.Transit
        : raid.Outcome.StartsWith("was killed", StringComparison.Ordinal) ? RaidEndings.Killed
        : raid.Outcome.StartsWith("went missing", StringComparison.Ordinal) ? RaidEndings.Missing
        : raid.Outcome.StartsWith("left", StringComparison.Ordinal) ? RaidEndings.Left
        : "";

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

    [GeneratedRegex(@" x\d+$")]
    private static partial Regex StackCount();

    [GeneratedRegex(@"^(Raid|Scav run) on .+: ")]
    private static partial Regex RaidNote();

    // As QuestReportService writes it: "Task completed for <trader>: <task>."
    [GeneratedRegex(@"^Task completed for .+?: (.+)\.$")]
    private static partial Regex TaskNote();
}
