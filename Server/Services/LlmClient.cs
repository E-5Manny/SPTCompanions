using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTCompanions.Server.Config;

namespace SPTCompanions.Server.Services;

public record LlmMessage(string Role, string Content);

public class LlmException(string userMessage, string? detail = null) : Exception(userMessage)
{
    /// <summary>Extra detail for the server log only.</summary>
    public string? Detail { get; } = detail;
}

/// <summary>
/// Minimal client for OpenAI-compatible /chat/completions endpoints (OpenRouter, OpenAI, DeepSeek,
/// Groq, Together, Mistral, local servers...). Errors are turned into short, player-readable messages.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class LlmClient(CompanionConfig config, ISptLogger<LlmClient> logger)
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public string? GetConfigurationProblem()
    {
        if (string.IsNullOrWhiteSpace(config.EffectiveApiKey) && !IsLocalEndpoint())
        {
            return "No API key set. Add apiKey to the Companions config (SIC config editor or the mod's config.json).";
        }

        if (string.IsNullOrWhiteSpace(config.Model))
        {
            return "No model set. Add a model id to the Companions config (SIC config editor or the mod's config.json).";
        }

        if (!Uri.TryCreate(config.ApiBaseUrl, UriKind.Absolute, out _))
        {
            return "apiBaseUrl in config.json is not a valid URL.";
        }

        return null;
    }

    public string ProviderName => Uri.TryCreate(config.ApiBaseUrl, UriKind.Absolute, out var uri) ? uri.Host : config.ApiBaseUrl;

    private bool IsLocalEndpoint() =>
        Uri.TryCreate(config.ApiBaseUrl, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host == "localhost");

    /// <param name="stop">Optional stop sequence, e.g. "\nPlayerName:" so the model doesn't speak for the player.</param>
    public async Task<string> CompleteAsync(
        IReadOnlyList<LlmMessage> messages,
        int? maxTokens = null,
        double? temperature = null,
        string? stop = null,
        CancellationToken ct = default)
    {
        var problem = GetConfigurationProblem();
        if (problem != null)
        {
            throw new LlmException(problem);
        }

        var body = new JsonObject
        {
            ["model"] = config.Model.Trim(),
            ["messages"] = new JsonArray(messages
                .Select(m => (JsonNode)new JsonObject { ["role"] = m.Role, ["content"] = m.Content })
                .ToArray()),
            ["temperature"] = temperature ?? config.Temperature,
            ["max_tokens"] = maxTokens ?? config.MaxReplyTokens,
        };

        if (!string.IsNullOrEmpty(stop))
        {
            body["stop"] = new JsonArray(JsonValue.Create(stop));
        }

        var json = body.ToJsonString();
        var url = config.ApiBaseUrl.TrimEnd('/') + "/chat/completions";

        // One retry for rate limits / transient provider errors.
        for (var attempt = 0; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(config.RequestTimeoutSeconds, 10, 600)));

            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (!string.IsNullOrWhiteSpace(config.EffectiveApiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.EffectiveApiKey);
            }

            // OpenRouter app attribution headers (ignored by other providers)
            request.Headers.TryAddWithoutValidation("HTTP-Referer", "https://sp-mod.com");
            request.Headers.TryAddWithoutValidation("X-Title", "SPT Companions");

            HttpResponseMessage response;
            string responseText;
            try
            {
                response = await Http.SendAsync(request, timeout.Token);
                responseText = await response.Content.ReadAsStringAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new LlmException("The AI took too long to answer. Try again, or raise requestTimeoutSeconds.");
            }
            catch (HttpRequestException ex)
            {
                throw new LlmException($"Couldn't reach {ProviderName}. Check your internet connection and apiBaseUrl.", ex.Message);
            }

            using (response)
            {
                if (response.IsSuccessStatusCode)
                {
                    return ParseReply(responseText);
                }

                var status = (int)response.StatusCode;
                var providerMessage = ExtractError(responseText);
                var transient = status == 429 || status >= 500;
                if (transient && attempt == 0)
                {
                    logger.Warning($"[Companions] {ProviderName} returned {status}, retrying once: {providerMessage}");
                    await Task.Delay(TimeSpan.FromSeconds(status == 429 ? 4 : 2), ct);
                    continue;
                }

                throw new LlmException(FriendlyError(response.StatusCode, providerMessage), $"HTTP {status}: {Truncate(responseText, 600)}");
            }
        }
    }

    private static string ParseReply(string responseText)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(responseText);
        }
        catch (JsonException)
        {
            throw new LlmException("The AI provider sent back something unreadable.", Truncate(responseText, 600));
        }

        // Some providers return 200 with an error object
        if (root?["error"] is JsonNode error)
        {
            throw new LlmException($"The AI provider reported an error: {error["message"]?.ToString() ?? error.ToJsonString()}");
        }

        var choice = root?["choices"]?[0];
        var content = choice?["message"]?["content"];
        var text = content switch
        {
            JsonValue v => v.TryGetValue<string>(out var str) ? str : v.ToString(),
            // Some providers return content as an array of parts
            JsonArray parts => string.Concat(parts.Select(p => p?["text"]?.ToString() ?? "")),
            _ => null,
        };

        if (string.IsNullOrWhiteSpace(text))
        {
            var reason = choice?["finish_reason"]?.ToString();
            throw new LlmException(reason == "length"
                ? "The model used its whole token budget before answering (common with reasoning models). Raise maxReplyTokens or pick another model."
                : "The model returned an empty reply. Try again or pick another model.",
                Truncate(responseText, 600));
        }

        return text.Trim();
    }

    private static string? ExtractError(string body)
    {
        try
        {
            var root = JsonNode.Parse(body);
            return root?["error"]?["message"]?.ToString() ?? root?["message"]?.ToString();
        }
        catch
        {
            return Truncate(body, 200);
        }
    }

    private static string FriendlyError(HttpStatusCode code, string? providerMessage)
    {
        var suffix = string.IsNullOrWhiteSpace(providerMessage) ? "" : $" ({Truncate(providerMessage, 160)})";
        return (int)code switch
        {
            400 => $"The AI provider rejected the request{suffix}. Check the model id.",
            401 => "Your API key was rejected. Check apiKey in the Companions config.",
            402 => $"Your AI account is out of credits{suffix}.",
            403 => $"The AI provider refused the request{suffix}.",
            404 => $"Model or endpoint not found{suffix}. Check model and apiBaseUrl.",
            408 => "The AI provider timed out. Try again.",
            429 => "Rate limited by the AI provider. Wait a moment and try again.",
            >= 500 => $"The AI provider is having problems{suffix}. Try again shortly.",
            _ => $"AI request failed ({(int)code}){suffix}.",
        };
    }

    private static string Truncate(string? s, int max) =>
        s is null ? "" : s.Length <= max ? s : s[..max] + "...";
}
