// Copyright (c) Microsoft. All rights reserved.

#pragma warning disable SKEXP0080 // ProcessBuilder and KernelProcess are for evaluation purposes only

using Microsoft.SemanticKernel;

namespace CopilotChat.WebApi.Processes.DocumentIngest;

/// <summary>
/// Static factory for the DocumentIngest <see cref="KernelProcess"/>.
/// Encapsulates ProcessBuilder construction to isolate Process Framework alpha API churn (Pitfall #5).
/// The process graph: PrepareDocumentStep → IngestDocumentStep.
/// </summary>
internal static class DocumentIngestProcess
{
    /// <summary>
    /// Builds and returns the DocumentIngest KernelProcess.
    /// Graph: Start event → PrepareDocumentStep → IngestDocumentStep → StopProcess.
    /// </summary>
    /// <returns>A <see cref="KernelProcess"/> ready for invocation via <c>LocalKernelProcessFactory.StartAsync</c>.</returns>
    public static KernelProcess Build()
    {
        ProcessBuilder builder = new("DocumentIngest");

        ProcessStepBuilder<PrepareDocumentStep> prepare = builder.AddStepFromType<PrepareDocumentStep>();
        ProcessStepBuilder<IngestDocumentStep> ingest = builder.AddStepFromType<IngestDocumentStep>();

        builder.OnInputEvent("Start").SendEventTo(new ProcessFunctionTargetBuilder(prepare));
        prepare.OnFunctionResult().SendEventTo(new ProcessFunctionTargetBuilder(ingest));
        ingest.OnFunctionResult().StopProcess();

        return builder.Build();
    }
}

#pragma warning restore SKEXP0080
