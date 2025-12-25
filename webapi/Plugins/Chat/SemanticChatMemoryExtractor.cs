// Copyright (c) Microsoft. All rights reserved.

using System.Globalization;
using CopilotChat.WebApi.Extensions;
using CopilotChat.WebApi.Models.Request;
using CopilotChat.WebApi.Models.Storage;
using CopilotChat.WebApi.Options;
using CopilotChat.WebApi.Plugins.Utils;
using CopilotChat.WebApi.Services;
using Microsoft.KernelMemory;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.Connectors.OpenAI;

namespace CopilotChat.WebApi.Plugins.Chat;

/// <summary>
/// Helper class to extract and create kernel memory from chat history.
/// </summary>
internal static class SemanticChatMemoryExtractor
{
    /// <summary>
    /// Extract and save kernel memory.
    /// </summary>
    /// <param name="chatId">The Chat ID.</param>
    /// <param name="memoryClient">The kernel memory client.</param>
    /// <param name="kernel">The semantic kernel.</param>
    /// <param name="kernelArguments">The Semantic Kernel context.</param>
    /// <param name="options">The prompts options.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="userId">The user ID for user-specific collections.</param>
    /// <param name="contextId">The context ID for context-specific collections.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public static async Task ExtractSemanticChatMemoryAsync(
        string chatId,
        IKernelMemory memoryClient,
        Kernel kernel,
        KernelArguments kernelArguments,
        PromptsOptions options,
        ILogger logger,
        string userId = "",
        string contextId = "default",
        CancellationToken cancellationToken = default)
    {
        foreach (string memoryType in Enum.GetNames(typeof(SemanticMemoryType)))
        {
            try
            {
                if (!options.TryGetMemoryContainerName(memoryType, out var memoryName))
                {
                    logger.LogInformation("Unable to extract kernel memory for invalid memory type {0}. Continuing...", memoryType);
                    continue;
                }

                var semanticMemory = await ExtractCognitiveMemoryAsync(memoryType, memoryName, logger);
                foreach (var item in semanticMemory.Items)
                {
                    await CreateMemoryAsync(memoryName, item.ToFormattedString());
                }
            }
            catch (Exception ex) when (!ex.IsCriticalException())
            {
                // Skip kernel memory extraction for this item if it fails.
                // We cannot rely on the model to response with perfect Json each time.
                logger.LogInformation("Unable to extract kernel memory for {0}: {1}. Continuing...", memoryType, ex.Message);
                continue;
            }
        }

        // <summary>
        // Extracts the semantic chat memory from the chat session.
        // </summary>
        async Task<SemanticChatMemory> ExtractCognitiveMemoryAsync(string memoryType, string memoryName, ILogger logger)
        {
            if (!options.MemoryMap.TryGetValue(memoryName, out var memoryPrompt))
            {
                throw new ArgumentException($"Memory name {memoryName} is not supported.");
            }

            // Token limit for chat history
            var tokenLimit = options.CompletionTokenLimit;
            var remainingToken =
                tokenLimit -
                options.ResponseTokenLimit -
                TokenUtils.TokenCount(memoryPrompt);

            // Use structured outputs with type-safe response format.
            // SK 1.68.0+ supports passing a Type to ResponseFormat which automatically
            // generates the JSON schema and enforces structured output from the model.
#pragma warning disable SKEXP0010 // Type is for evaluation purposes only and is subject to change or removal in future updates.
            var memoryExtractionArguments = new KernelArguments(kernelArguments, executionSettings: new Dictionary<string, PromptExecutionSettings>
            {
                { PromptExecutionSettings.DefaultServiceId, new OpenAIPromptExecutionSettings { ResponseFormat = typeof(SemanticChatMemory) } }
            });
#pragma warning restore SKEXP0010

            memoryExtractionArguments["tokenLimit"] = remainingToken.ToString(new NumberFormatInfo());
            memoryExtractionArguments["memoryName"] = memoryName;
            memoryExtractionArguments["format"] = options.MemoryFormat;
            memoryExtractionArguments["knowledgeCutoff"] = options.KnowledgeCutoffDate;

            var completionFunction = kernel.CreateFunctionFromPrompt(memoryPrompt);
            var result = await completionFunction.InvokeAsync(
                kernel,
                memoryExtractionArguments,
                cancellationToken);

            // Get token usage from ChatCompletion result and add to context
            string? tokenUsage = TokenUtils.GetFunctionTokenUsage(result, logger);
            if (tokenUsage is not null)
            {
                // Since there are multiple memory types, total token usage is calculated by cumulating the token usage of each memory type.
                kernelArguments[TokenUtils.GetFunctionKey($"SystemCognitive_{memoryType}")] = tokenUsage;
            }
            else
            {
                logger.LogError("Unable to determine token usage for {0}", $"SystemCognitive_{memoryType}");
            }

            // Deserialize the structured output response.
            // With structured outputs, the model is guaranteed to return valid JSON
            // matching the SemanticChatMemory schema, eliminating parse errors.
            SemanticChatMemory memory = SemanticChatMemory.FromJson(result.ToString());

            return memory;
        }

        // <summary>
        // Create a memory item in the memory collection.
        // If there is already a memory item that has a high similarity score with the new item, it will be skipped.
        // Uses user-specific collections if a userId is provided.
        // </summary>
        async Task CreateMemoryAsync(string memoryName, string memory)
        {
            try
            {
                // Determine the collection name to use
                string collectionName = options.MemoryIndexName;

                // Use user-specific collection if a userId is provided
                if (!string.IsNullOrEmpty(userId))
                {
                    // Format: cc-userId-contextId-memory
                    collectionName = QdrantCollectionName.NormalizeId($"cc-{userId}-{contextId}-memory");
                    logger.LogInformation("Using user-specific collection {CollectionName} for user {UserId}", collectionName, userId);
                }

                // Search if there is already a memory item that has a high similarity score with the new item.
                var searchResult =
                    await memoryClient.SearchMemoryAsync(
                        collectionName,
                        memory,
                        options.KernelMemoryRelevanceUpper,
                        resultCount: 1,
                        chatId,
                        memoryName,
                        null,
                        null,
                        null,
                        cancellationToken);

                if (searchResult.Results.Count == 0)
                {
                    await memoryClient.StoreMemoryAsync(collectionName, chatId, memoryName, memory, cancellationToken: cancellationToken);
                    logger.LogInformation("Stored memory in collection {CollectionName} for chat {ChatId}", collectionName, chatId);
                }
            }
            catch (Exception exception) when (!exception.IsCriticalException())
            {
                // A store exception might be thrown if the collection does not exist, depending on the memory store connector.
                logger.LogError(exception, "Unexpected failure searching/storing memory. If using user-specific collections (userId={UserId}), ensure the collection exists first", userId);
            }
        }
    }
}
