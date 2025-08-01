# Token Metrics and Management in Chat Copilot

This document provides a comprehensive overview of the token tracking, metrics, and management functionality available in the Chat Copilot webapi.

## Overview

The Chat Copilot webapi implements a sophisticated token tracking system that monitors and manages token consumption throughout AI model interactions. This system is essential for:

- **Cost Management**: Direct correlation between tokens and API costs
- **Context Window Management**: Ensuring conversations stay within model limits
- **Performance Optimization**: Optimizing memory usage and response times
- **Usage Analytics**: Providing insights into token consumption patterns

## Core Components

### 1. TokenUtils Class (`webapi/Plugins/Utils/TokenUtils.cs`)

The central utility class for all token-related operations:

#### Key Functions:
- **Token Counting**: 
  ```csharp
  public static int TokenCount(string text)
  ```
  Uses SharpToken with `cl100k_base` encoding (GPT-compatible)

- **Usage Extraction**:
  ```csharp
  internal static string? GetFunctionTokenUsage(FunctionResult result, ILogger logger)
  ```
  Extracts token usage from AI responses, supporting multiple formats:
  - `TotalTokens` (traditional format)
  - `CompletionTokens + PromptTokens` (newer format)
  - `TotalTokenCount` (alternative format)
  - Fallback estimation based on text length

- **Context Calculation**:
  ```csharp
  internal static int GetContextMessageTokenCount(AuthorRole authorRole, string? content)
  internal static int GetContextMessagesTokenCount(ChatHistory chatHistory)
  ```

#### Semantic Function Registry:
Tracks token usage for different AI operations:
- `SystemAudienceExtraction` - Audience analysis
- `SystemIntentExtraction` - User intent detection
- `SystemMetaPrompt` - Meta prompt template
- `SystemCompletion` - Response generation
- `SystemCognitive_WorkingMemory` - Short-term memory extraction
- `SystemCognitive_LongTermMemory` - Long-term memory extraction

### 2. Token Configuration (`webapi/Options/PromptsOptions.cs`)

Configurable token limits and allocations:

| Setting | Default | Description |
|---------|---------|-------------|
| `CompletionTokenLimit` | 4096 | Total token limit for the chat model |
| `ResponseTokenLimit` | 1024 | Tokens reserved for model responses |
| `FunctionCallingTokenLimit` | Varies | Buffer for function calls and tools |
| `MemoriesResponseContextWeight` | 0.6 | Portion of budget allocated to memories |

### 3. Message Storage (`webapi/Models/Storage/CopilotChatMessage.cs`)

Each chat message stores token usage information:
```csharp
public IDictionary<string, int>? TokenUsage { get; set; }
```

## Token Budget Management

### Budget Calculation Formula

```
Maximum Request Budget = CompletionTokenLimit 
                      - ExtraOpenAiMessageTokens (20)
                      - ResponseTokenLimit
                      - FunctionCallingTokenLimit
```

### Budget Allocation Strategy

1. **System Instructions**: Fixed overhead for system prompts
2. **Audience Extraction**: Dynamic based on chat context
3. **User Intent Analysis**: Variable based on message complexity
4. **Memory Retrieval**: 60% of remaining budget (configurable)
5. **Chat History**: Remaining tokens after above allocations

### Token Flow Through the System

```mermaid
graph TD
    A[User Message] --> B[Token Counting]
    B --> C[Audience Extraction]
    C --> D[Intent Extraction]
    D --> E[Memory Retrieval]
    E --> F[Chat History Loading]
    F --> G[Response Generation]
    G --> H[Token Usage Storage]
    H --> I[Client Update]
```

## Key Features

### 1. Automatic Token Management
- Real-time token counting for all inputs
- Role-aware counting (system/user/assistant messages)
- Automatic prompt trimming when approaching limits

### 2. Memory Optimization
- Dynamic token allocation between memory types
- Relevance-based filtering to maximize token efficiency
- Automatic history truncation to stay within limits

### 3. Comprehensive Tracking
- Per-function token usage tracking
- Aggregate usage statistics
- Real-time usage updates via SignalR

### 4. Error Resilience
- Multiple response format support
- Graceful degradation when metadata unavailable
- Fallback estimation algorithms

## Usage Tracking Points

### ChatPlugin (`webapi/Plugins/Chat/ChatPlugin.cs`)

Primary consumer of token tracking functionality:

1. **Budget Calculation**:
   ```csharp
   private int GetMaxRequestTokenBudget()
   ```

2. **Usage Collection**:
   ```csharp
   private Dictionary<string, int> GetTokenUsages(KernelArguments kernelArguments, string? content = null)
   ```

3. **Memory Budget Allocation**:
   ```csharp
   int chatMemoryTokenBudget = maxRequestTokenBudget
                             - tokensUsed
                             - TokenUtils.GetContextMessageTokenCount(AuthorRole.User, userMessage.ToFormattedString());
   chatMemoryTokenBudget = (int)(chatMemoryTokenBudget * this._promptOptions.MemoriesResponseContextWeight);
   ```

### SemanticChatMemoryExtractor

Tracks tokens during memory extraction:
- Calculates token budgets for memory operations
- Records usage in kernel arguments
- Aggregates usage across memory types

## API Response Structure

Token usage information is included in chat message responses:

```json
{
  "id": "message-id",
  "content": "AI response text",
  "tokenUsage": {
    "audienceExtraction": 150,
    "userIntentExtraction": 200,
    "workingMemoryExtraction": 300,
    "longTermMemoryExtraction": 250,
    "responseCompletion": 500
  }
}
```

## Current Limitations

1. **No Hard Quotas**: System tracks but doesn't enforce user-level token limits
2. **No Cost Calculation**: Token counts aren't translated to monetary costs
3. **Limited Analytics**: No long-term usage trends or cross-session aggregation
4. **Single Model Support**: Optimized for OpenAI GPT models only

## Future Enhancement Opportunities

Based on the codebase documentation:

1. **User Interface Integration**
   - Visual token usage indicators
   - Real-time consumption meters
   - Budget warnings

2. **Cost Management**
   - Token-to-cost conversion
   - Budget alerts
   - Usage reports

3. **Quota System**
   - User-level token limits
   - Rate limiting
   - Usage policies

4. **Multi-Model Support**
   - Token counting for alternative models
   - Model-specific optimizations
   - Cross-model normalization

5. **Advanced Analytics**
   - Historical usage trends
   - Pattern detection
   - Optimization recommendations

## Best Practices

1. **Monitor Token Usage**: Regularly check token consumption patterns
2. **Optimize Prompts**: Minimize system prompt sizes where possible
3. **Configure Limits**: Adjust token limits based on model capabilities
4. **Handle Failures**: Implement fallbacks for token tracking failures
5. **Balance Memory**: Tune memory weight allocation for optimal results

## Configuration Example

```json
{
  "Prompts": {
    "CompletionTokenLimit": 4096,
    "ResponseTokenLimit": 1024,
    "FunctionCallingTokenLimit": 500
  }
}
```

## Conclusion

The Chat Copilot token tracking system provides comprehensive monitoring and management of token usage throughout the AI interaction pipeline. While primarily focused on tracking and optimization within sessions, it provides a solid foundation for future enhancements including quotas, cost tracking, and advanced analytics.