using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace PortfolioAi.AiPipeline.Services;

/// <summary>
/// Lightweight, zero-extra-dependency OpenAI-compatible IChatClient.
/// Works seamlessly with Groq (https://api.groq.com/openai/v1), OpenAI, OpenRouter, Together AI, etc.
/// Automatically omits json_object response_format when the prompt asks for a top-level JSON array (e.g. RFC 6902 patch).
/// </summary>
public sealed class OpenAiCompatibleChatClient : IChatClient
{
    private readonly HttpClient _http;
    private readonly string _model;
    private readonly string _endpointPath;

    public ChatClientMetadata Metadata { get; }

    public OpenAiCompatibleChatClient(string baseUrl, string apiKey, string model, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Ai:OpenAi:ApiKey (or GROQ_API_KEY) is required when Ai:Provider is set to OpenAI/Groq.");
        }

        var normalizedBase = baseUrl.TrimEnd('/') + "/";
        _endpointPath = "chat/completions";
        _model = model;
        _http = new HttpClient
        {
            BaseAddress = new Uri(normalizedBase),
            Timeout = timeout ?? TimeSpan.FromMinutes(2)
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        Metadata = new ChatClientMetadata("openai-compatible", new Uri(normalizedBase), model);
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var msgList = messages.ToList();
        var mappedMessages = msgList.Select(m => new OpenAiMessage
        {
            Role = m.Role == ChatRole.System ? "system" : m.Role == ChatRole.Assistant ? "assistant" : "user",
            Content = m.Text ?? string.Empty
        }).ToList();

        // Groq/OpenAI json_object mode rejects top-level JSON arrays (used by RFC 6902 patch prompts)
        var expectsJsonArray = mappedMessages.Any(m =>
            m.Role == "system" &&
            (m.Content?.Contains("JSON array", StringComparison.OrdinalIgnoreCase) ?? false));

        var useJsonObjectMode =
            options?.ResponseFormat is ChatResponseFormatJson &&
            !expectsJsonArray;

        var response = await SendWithRetryAsync(mappedMessages, useJsonObjectMode, includeReasoningEffort: true, cancellationToken);

        // Fallback cleanly if a provider rejects response_format or reasoning_effort for a specific model (400/422)
        if (!response.IsSuccessStatusCode && (int)response.StatusCode is 400 or 422)
        {
            response = await SendWithRetryAsync(mappedMessages, useJsonObjectMode, includeReasoningEffort: false, cancellationToken);
        }
        if (!response.IsSuccessStatusCode && useJsonObjectMode && (int)response.StatusCode is 400 or 422)
        {
            response = await SendWithRetryAsync(mappedMessages, includeJsonMode: false, includeReasoningEffort: false, cancellationToken);
        }

        var rawBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"LLM API error ({(int)response.StatusCode}): {rawBody}");
        }

        var parsed = JsonSerializer.Deserialize<OpenAiChatResponse>(rawBody)
            ?? throw new InvalidOperationException("LLM API returned an empty or unreadable JSON body.");

        var firstChoice = parsed.Choices?.FirstOrDefault()?.Message;
        var text = !string.IsNullOrWhiteSpace(firstChoice?.Content)
            ? firstChoice!.Content
            : firstChoice?.Reasoning ?? firstChoice?.ReasoningContent ?? string.Empty;

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = parsed.Model ?? _model,
            Usage = parsed.Usage is null
                ? null
                : new UsageDetails
                {
                    InputTokenCount = parsed.Usage.PromptTokens,
                    OutputTokenCount = parsed.Usage.CompletionTokens
                }
        };
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        List<OpenAiMessage> messages,
        bool includeJsonMode,
        bool includeReasoningEffort,
        CancellationToken ct)
    {
        const int maxRateLimitRetries = 2;
        for (var attempt = 0; ; attempt++)
        {
            var response = await SendAsync(messages, includeJsonMode, includeReasoningEffort, ct);
            if ((int)response.StatusCode != 429 || attempt >= maxRateLimitRetries)
            {
                return response;
            }

            var delay = ParseRetryDelay(response);
            response.Dispose();
            await Task.Delay(delay, ct);
        }
    }

    private static TimeSpan ParseRetryDelay(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta <= TimeSpan.FromSeconds(30) ? delta + TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(20);
        }

        return TimeSpan.FromSeconds(15);
    }

    private Task<HttpResponseMessage> SendAsync(
        List<OpenAiMessage> messages,
        bool includeJsonMode,
        bool includeReasoningEffort,
        CancellationToken ct)
    {
        // Reasoning models like openai/gpt-oss-20b spend tokens thinking before emitting JSON.
        // "low" effort + balanced max_tokens (3500) avoids truncation while staying inside Groq's 8,000 TPM free limit.
        var isReasoningModel = _model.Contains("gpt-oss", StringComparison.OrdinalIgnoreCase);
        var payload = new OpenAiChatRequest
        {
            Model = _model,
            Messages = messages,
            Temperature = 0.2,
            MaxTokens = isReasoningModel ? 3500 : 2500,
            ReasoningEffort = includeReasoningEffort && isReasoningModel ? "low" : null,
            ResponseFormat = includeJsonMode ? new OpenAiResponseFormat { Type = "json_object" } : null
        };

        return _http.PostAsJsonAsync(_endpointPath, payload, JsonOpts, ct);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming is not implemented in OpenAiCompatibleChatClient.");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() => _http.Dispose();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private sealed class OpenAiChatRequest
    {
        [JsonPropertyName("model")] public required string Model { get; set; }
        [JsonPropertyName("messages")] public required List<OpenAiMessage> Messages { get; set; }
        [JsonPropertyName("temperature")] public double Temperature { get; set; }
        [JsonPropertyName("max_tokens")] public int? MaxTokens { get; set; }
        [JsonPropertyName("reasoning_effort")] public string? ReasoningEffort { get; set; }
        [JsonPropertyName("response_format")] public OpenAiResponseFormat? ResponseFormat { get; set; }
    }

    private sealed class OpenAiResponseFormat
    {
        [JsonPropertyName("type")] public required string Type { get; set; }
    }

    private sealed class OpenAiMessage
    {
        [JsonPropertyName("role")] public required string Role { get; set; }
        [JsonPropertyName("content")] public string? Content { get; set; }
        [JsonPropertyName("reasoning")] public string? Reasoning { get; set; }
        [JsonPropertyName("reasoning_content")] public string? ReasoningContent { get; set; }
    }

    private sealed class OpenAiChatResponse
    {
        [JsonPropertyName("model")] public string? Model { get; set; }
        [JsonPropertyName("choices")] public List<OpenAiChoice>? Choices { get; set; }
        [JsonPropertyName("usage")] public OpenAiUsage? Usage { get; set; }
    }

    private sealed class OpenAiChoice
    {
        [JsonPropertyName("message")] public OpenAiMessage? Message { get; set; }
    }

    private sealed class OpenAiUsage
    {
        [JsonPropertyName("prompt_tokens")] public long PromptTokens { get; set; }
        [JsonPropertyName("completion_tokens")] public long CompletionTokens { get; set; }
    }
}
