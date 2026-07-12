// Copyright (c) Microsoft. All rights reserved.

using System.Diagnostics.Metrics;
using CopilotChat.WebApi.Agents;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Xunit;

namespace CopilotChat.IntegrationTests;

/// <summary>
/// Unit tests for <see cref="AgentTelemetry"/> (OBS-03, D-04/D-05/D-09) — verifies that a
/// ChatCopilotAgent turn always records the turn-duration histogram, and only records
/// prompt/completion token counters when usage metadata is actually present (D-05: the
/// Anthropic streaming path never populates usage metadata, so those turns must be
/// duration-only).
///
/// Uses <see cref="MetricCollector{T}"/>'s raw-Meter constructor overload against
/// AgentTelemetry's internal test-only constructor (takes a Meter directly), avoiding
/// the need for an IMeterFactory/DI fake.
/// </summary>
public class AgentTelemetryTests
{
    /// <summary>
    /// D-05 (Anthropic case): duration always records; token counters record nothing when
    /// usage metadata is absent (null prompt/completion tokens).
    /// </summary>
    [Fact]
    public void RecordTurn_NullTokens_RecordsDurationOnly_NoTokenMeasurements()
    {
        // Arrange
        using var meter = new Meter(AgentTelemetry.MeterName);
        var telemetry = new AgentTelemetry(meter);

        using var durationCollector = new MetricCollector<double>(meter, "copilotchat.agent.turn.duration");
        using var promptCollector = new MetricCollector<long>(meter, "copilotchat.agent.turn.tokens.prompt");
        using var completionCollector = new MetricCollector<long>(meter, "copilotchat.agent.turn.tokens.completion");

        // Act
        telemetry.RecordTurn(1.23, "anthropic", "claude-3", null, null);

        // Assert
        var lastDuration = durationCollector.LastMeasurement;
        Assert.NotNull(lastDuration);
        Assert.Equal(1.23, lastDuration!.Value, precision: 2);

        Assert.Empty(promptCollector.GetMeasurementSnapshot());
        Assert.Empty(completionCollector.GetMeasurementSnapshot());
    }

    /// <summary>
    /// Populated usage metadata (e.g. OpenAI): both token counters record the supplied values,
    /// tagged with provider/model.
    /// </summary>
    [Fact]
    public void RecordTurn_PopulatedTokens_RecordsBothCounters_TaggedWithProviderAndModel()
    {
        // Arrange
        using var meter = new Meter(AgentTelemetry.MeterName);
        var telemetry = new AgentTelemetry(meter);

        using var promptCollector = new MetricCollector<long>(meter, "copilotchat.agent.turn.tokens.prompt");
        using var completionCollector = new MetricCollector<long>(meter, "copilotchat.agent.turn.tokens.completion");

        // Act
        telemetry.RecordTurn(0.5, "openai", "gpt-4o", 100, 50);

        // Assert
        var lastPrompt = promptCollector.LastMeasurement;
        Assert.NotNull(lastPrompt);
        Assert.Equal(100, lastPrompt!.Value);
        Assert.Equal("openai", lastPrompt.Tags["provider"]);
        Assert.Equal("gpt-4o", lastPrompt.Tags["model"]);

        var lastCompletion = completionCollector.LastMeasurement;
        Assert.NotNull(lastCompletion);
        Assert.Equal(50, lastCompletion!.Value);
        Assert.Equal("openai", lastCompletion.Tags["provider"]);
        Assert.Equal("gpt-4o", lastCompletion.Tags["model"]);
    }

    /// <summary>
    /// Zero-value token counts must not record a measurement (only values &gt; 0 are added) —
    /// duration still records unconditionally.
    /// </summary>
    [Fact]
    public void RecordTurn_ZeroTokens_RecordsDurationOnly_NoTokenMeasurements()
    {
        // Arrange
        using var meter = new Meter(AgentTelemetry.MeterName);
        var telemetry = new AgentTelemetry(meter);

        using var durationCollector = new MetricCollector<double>(meter, "copilotchat.agent.turn.duration");
        using var promptCollector = new MetricCollector<long>(meter, "copilotchat.agent.turn.tokens.prompt");
        using var completionCollector = new MetricCollector<long>(meter, "copilotchat.agent.turn.tokens.completion");

        // Act
        telemetry.RecordTurn(0.5, "openai", "gpt-4o", 0, 0);

        // Assert
        var lastDuration = durationCollector.LastMeasurement;
        Assert.NotNull(lastDuration);
        Assert.Equal(0.5, lastDuration!.Value, precision: 2);

        Assert.Empty(promptCollector.GetMeasurementSnapshot());
        Assert.Empty(completionCollector.GetMeasurementSnapshot());
    }
}
