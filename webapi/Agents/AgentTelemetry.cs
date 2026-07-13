// Copyright (c) Microsoft. All rights reserved.

using System.Diagnostics.Metrics;

namespace CopilotChat.WebApi.Agents;

/// <summary>
/// Owns the "CopilotChat.Agents" custom Meter and its instruments, used to record
/// agent-turn-level telemetry that Semantic Kernel's own KernelFunction-based
/// instrumentation does not cover (ChatCompletionAgent.InvokeStreamingAsync calls
/// the connector's IChatCompletionService directly, bypassing KernelFunction
/// instrumentation — see 06-RESEARCH.md Pitfall 4).
///
/// Registered as a DI singleton (Pitfall 6): the Meter is created once via
/// IMeterFactory rather than per-request, avoiding meter-instance churn.
/// </summary>
public sealed class AgentTelemetry
{
    /// <summary>
    /// The name of the custom Meter subscribed by the OTel MeterProvider in Program.cs.
    /// </summary>
    public const string MeterName = "CopilotChat.Agents";

    private readonly Histogram<double> _turnDuration;
    private readonly Counter<long> _promptTokens;
    private readonly Counter<long> _completionTokens;

    public AgentTelemetry(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);

        this._turnDuration = meter.CreateHistogram<double>(
            "copilotchat.agent.turn.duration",
            unit: "s",
            description: "Duration of a ChatCopilotAgent chat turn (agent invocation to final response).");

        this._promptTokens = meter.CreateCounter<long>(
            "copilotchat.agent.turn.tokens.prompt",
            unit: "{token}",
            description: "Prompt tokens consumed per agent turn, when the connector reports usage metadata.");

        this._completionTokens = meter.CreateCounter<long>(
            "copilotchat.agent.turn.tokens.completion",
            unit: "{token}",
            description: "Completion tokens produced per agent turn, when the connector reports usage metadata.");
    }

    /// <summary>
    /// Test-only constructor: accepts a raw Meter directly, bypassing IMeterFactory/DI plumbing.
    /// Public (rather than internal) because the integration-tests project is a separate
    /// assembly with no InternalsVisibleTo grant.
    /// </summary>
    public AgentTelemetry(Meter meter)
    {
        this._turnDuration = meter.CreateHistogram<double>(
            "copilotchat.agent.turn.duration",
            unit: "s",
            description: "Duration of a ChatCopilotAgent chat turn (agent invocation to final response).");

        this._promptTokens = meter.CreateCounter<long>(
            "copilotchat.agent.turn.tokens.prompt",
            unit: "{token}",
            description: "Prompt tokens consumed per agent turn, when the connector reports usage metadata.");

        this._completionTokens = meter.CreateCounter<long>(
            "copilotchat.agent.turn.tokens.completion",
            unit: "{token}",
            description: "Completion tokens produced per agent turn, when the connector reports usage metadata.");
    }

    /// <summary>
    /// Records a completed (or aborted) agent turn. Duration is always recorded; prompt/completion
    /// token counters are only incremented when the connector supplied usage metadata (D-05 — the
    /// Anthropic streaming path never populates it, so those turns are duration-only).
    /// </summary>
    /// <remarks>
    /// Tags are restricted to provider/model only — never prompt/response content (T-02-07/T-06-04).
    /// </remarks>
    public void RecordTurn(double durationSeconds, string? provider, string? modelId, int? promptTokens, int? completionTokens)
    {
        var tags = new KeyValuePair<string, object?>[]
        {
            new("provider", provider ?? "unknown"),
            new("model", modelId ?? "unknown"),
        };

        this._turnDuration.Record(durationSeconds, tags);

        if (promptTokens is > 0)
        {
            this._promptTokens.Add(promptTokens.Value, tags);
        }

        if (completionTokens is > 0)
        {
            this._completionTokens.Add(completionTokens.Value, tags);
        }
    }
}
