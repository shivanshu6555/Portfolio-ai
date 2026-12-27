using System.Diagnostics;
using Microsoft.Extensions.AI;
using PortfolioAi.AiPipeline.Abstractions;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.AiPipeline.Middleware;

/// <summary>
/// Microsoft.Extensions.AI DelegatingChatClient middleware.
/// Automatically records prompt tokens, completion tokens, latency, and estimated cost
/// for every LLM call — enabling instant observability and future quota/billing enforcement.
/// </summary>
public sealed class MeteringChatClient(
    IChatClient innerClient,
    ILlmUsageLedger ledger,
    LlmCallContext context,
    string modelName,
    decimal inputCostPerMillionTokens = 0m,
    decimal outputCostPerMillionTokens = 0m) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var response = await base.GetResponseAsync(messages, options, cancellationToken);
        sw.Stop();

        var inputTokens = (int)(response.Usage?.InputTokenCount ?? EstimateTokens(messages));
        var outputTokens = (int)(response.Usage?.OutputTokenCount ?? EstimateTokens(response.Text));

        var cost =
            (inputTokens / 1_000_000m) * inputCostPerMillionTokens +
            (outputTokens / 1_000_000m) * outputCostPerMillionTokens;

        await ledger.RecordAsync(new LlmUsageRecord(
            Id: Guid.NewGuid(),
            UserId: context.UserId,
            PortfolioId: context.PortfolioId,
            Operation: context.Operation,
            ModelName: response.ModelId ?? modelName,
            PromptTokens: inputTokens,
            CompletionTokens: outputTokens,
            EstimatedCostUsd: decimal.Round(cost, 6),
            LatencyMs: sw.ElapsedMilliseconds,
            CreatedAt: DateTimeOffset.UtcNow), cancellationToken);

        return response;
    }

    private static int EstimateTokens(IEnumerable<ChatMessage> messages) =>
        EstimateTokens(string.Join(" ", messages.Select(m => m.Text)));

    private static int EstimateTokens(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, text.Length / 4);
}
