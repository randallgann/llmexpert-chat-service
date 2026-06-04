// Copyright (c) Microsoft. All rights reserved.

#pragma warning disable SKEXP0080 // ProcessBuilder and KernelProcess are for evaluation purposes only

using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Processes.TranscriptIngest;

/// <summary>
/// Static factory for the TranscriptIngest <see cref="KernelProcess"/>.
/// Encapsulates ProcessBuilder construction to isolate Process Framework alpha API churn (Pitfall #5).
/// The process graph: PrepareTranscriptStep → IngestTranscriptStep.
/// One process invocation per transcript segment (segment iteration at controller level).
/// </summary>
internal static class TranscriptIngestProcess
{
    /// <summary>
    /// Builds and returns the TranscriptIngest KernelProcess.
    /// Graph: Start event → PrepareTranscriptStep → IngestTranscriptStep → StopProcess.
    /// </summary>
    /// <returns>A <see cref="KernelProcess"/> ready for invocation via <c>LocalKernelProcessFactory.StartAsync</c>.</returns>
    public static KernelProcess Build()
    {
        ProcessBuilder builder = new("TranscriptIngest");

        var prepare = builder.AddStepFromType<PrepareTranscriptStep>();
        var ingest = builder.AddStepFromType<IngestTranscriptStep>();

        builder.OnInputEvent("Start").SendEventTo(new ProcessFunctionTargetBuilder(prepare));
        prepare.OnFunctionResult().SendEventTo(new ProcessFunctionTargetBuilder(ingest));
        ingest.OnFunctionResult().StopProcess();

        return builder.Build();
    }
}

#pragma warning restore SKEXP0080
