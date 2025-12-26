# Phase 4: Agent Framework Evaluation

## Overview

This document summarizes the Phase 4 proof-of-concept evaluation of the Semantic Kernel Agent Framework as a potential replacement for the current ChatPlugin orchestration pattern.

**Status**: PoC Complete
**Date**: 2025-12-25
**SK Agent Framework Version**: 1.68.0 (GA as of SK 1.45+)

## Executive Summary

The Agent Framework PoC demonstrates that `ChatCompletionAgent` can successfully replace the core orchestration logic in `ChatPlugin`. The agent-based approach offers **22% code reduction** while maintaining equivalent functionality. However, there are trade-offs in explicit control vs. simplicity that should be considered before migration.

**Recommendation**: Consider migration for new features; defer full migration until production testing validates response quality.

## Code Comparison

| Metric | ChatPlugin (Traditional) | Agent Framework PoC | Difference |
|--------|-------------------------|---------------------|------------|
| Total Lines | 898 | 700 | -22% |
| Files | 1 | 2 | +1 |
| LLM Calls per Request | 4-5 | 1-2 | -60% |
| Explicit Token Mgmt | Yes | No (automatic) | Simplified |
| Memory as Plugin | No | Yes | Better separation |

### File Structure

**Traditional Approach:**
```
webapi/Plugins/Chat/
├── ChatPlugin.cs                    (898 lines)
├── KernelMemoryRetriever.cs         (379 lines)
└── SemanticChatMemoryExtractor.cs   (175 lines)
```

**Agent Framework PoC:**
```
webapi/Agents/
├── ChatCopilotAgent.cs              (351 lines)
└── AgentMemoryPlugin.cs             (349 lines)

webapi/Controllers/
└── AgentChatController.cs           (162 lines - new endpoint)
```

## Architecture Comparison

### Traditional ChatPlugin Flow

```
User Message
    │
    ▼
┌─────────────────────┐
│  ChatPlugin.ChatAsync │
└─────────────────────┘
    │
    ├──► SetSystemDescription        (DB query)
    ├──► SaveNewMessage              (DB write)
    ├──► RenderSystemInstructions    (Prompt template)
    ├──► GetAudienceAsync            (LLM call #1)
    ├──► GetUserIntentAsync          (LLM call #2)
    ├──► QueryMemoriesAsync          (Qdrant search)
    ├──► GetAllowedChatHistory       (Token management)
    ├──► StreamResponseToClient      (LLM call #3 - streaming)
    └──► ExtractSemanticMemory       (LLM call #4)
    │
    ▼
Bot Response
```

### Agent Framework Flow

```
User Message
    │
    ▼
┌─────────────────────────┐
│ ChatCopilotAgent.ChatAsync │
└─────────────────────────┘
    │
    ├──► Save User Message           (DB write)
    ├──► Create Agent                (with MemoryPlugin)
    ├──► Build Chat History          (from DB)
    └──► agent.InvokeStreamingAsync  (LLM decides when to call tools)
            │
            ├──► Memory.SearchMemories (tool call - if needed)
            └──► Memory.GetDateTime    (tool call - if needed)
    │
    ▼
Bot Response (streamed)
```

## Key Differences

### 1. Audience/Intent Extraction

**Traditional**: Explicit LLM calls (`GetAudienceAsync`, `GetUserIntentAsync`) before main response
**Agent**: Agent implicitly reasons about context; no separate extraction calls

**Impact**:
- Pros: Fewer LLM calls, faster response time
- Cons: Less explicit control over how context is interpreted

### 2. Memory Retrieval

**Traditional**: Always called with extracted intent as query
**Agent**: Exposed as `Memory.SearchMemories` tool; agent decides when to call

**Impact**:
- Pros: Agent only retrieves memory when relevant; more natural conversation
- Cons: May miss relevant context if agent doesn't invoke tool

### 3. Token Management

**Traditional**: Manual token budgeting for each component
**Agent**: Automatic; agent manages context window

**Impact**:
- Pros: Simpler code, no manual token calculations
- Cons: Less fine-grained control over context prioritization

### 4. Streaming

**Traditional**: Custom `StreamResponseToClientAsync` with SignalR
**Agent**: Built-in `InvokeStreamingAsync` with SignalR integration

**Impact**: Similar functionality, slightly cleaner agent implementation

## API Endpoints

Both endpoints can be used with the same chat sessions for A/B testing:

| Endpoint | Controller | Description |
|----------|------------|-------------|
| `POST /chats/{chatId}/messages` | ChatController | Traditional ChatPlugin |
| `POST /agent/chats/{chatId}/messages` | AgentChatController | Agent Framework PoC |
| `GET /agent/info` | AgentChatController | Agent info endpoint |

### Request Format

Both endpoints use the same `Ask` model:

```json
{
  "input": "Your message here",
  "variables": [
    { "key": "messageType", "value": "Message" }  // Required for traditional
  ],
  "contextId": "default",
  "images": [
    { "url": "https://example.com/image.png" }   // Optional multimodal
  ]
}
```

**Note**: The agent endpoint does NOT require the `messageType` variable.

## Features Comparison

| Feature | Traditional | Agent PoC | Notes |
|---------|-------------|-----------|-------|
| Chat Response | ✅ | ✅ | Equivalent |
| Streaming | ✅ | ✅ | Equivalent |
| Memory Search | ✅ | ✅ | Agent uses tool |
| Multimodal (Images) | ✅ | ✅ | Equivalent |
| Audience Extraction | ✅ | ⚠️ | Implicit in agent |
| Intent Extraction | ✅ | ⚠️ | Implicit in agent |
| Token Management | ✅ | ⚠️ | Automatic |
| Memory Extraction (post) | ✅ | ❌ | Not implemented |
| Citations | ✅ | ✅ | Via MemoryPlugin |
| Plugin Registration | ✅ | ⚠️ | Different pattern |

## Recommendations

### Short-term (Recommended)

1. **Keep both implementations** for comparison testing
2. **Add feature flag** to route specific users/contexts to agent endpoint
3. **Collect metrics** comparing response quality, latency, and user satisfaction
4. **Implement missing features** in agent PoC (post-response memory extraction)

### Medium-term

1. **Evaluate agent response quality** - Does implicit reasoning match explicit extraction?
2. **Consider hybrid approach** - Use agents for simpler flows, traditional for complex
3. **Refine MemoryPlugin** - Add more granular search options

### Long-term

1. **Full migration** if agent quality meets or exceeds traditional approach
2. **Explore multi-agent patterns** for complex workflows (e.g., separate Intent Agent)
3. **Leverage Process Framework** when it reaches GA (Q2 2025)

## Testing the PoC

### Prerequisites
- Running Qdrant instance
- Configured OpenAI/Azure OpenAI credentials
- Existing chat session

### Test Commands

```bash
# Get agent info
curl http://localhost:5000/agent/info

# Send message via agent endpoint
curl -X POST http://localhost:5000/agent/chats/{chatId}/messages \
  -H "Content-Type: application/json" \
  -H "X-User-Id: test-user" \
  -d '{
    "input": "What documents have I uploaded?",
    "contextId": "default"
  }'

# Compare with traditional endpoint
curl -X POST http://localhost:5000/chats/{chatId}/messages \
  -H "Content-Type: application/json" \
  -H "X-User-Id: test-user" \
  -d '{
    "input": "What documents have I uploaded?",
    "variables": [{"key": "messageType", "value": "Message"}],
    "contextId": "default"
  }'
```

## Files Added/Modified

### New Files
- `webapi/Agents/ChatCopilotAgent.cs` - Main agent implementation
- `webapi/Agents/AgentMemoryPlugin.cs` - Memory search as SK plugin
- `webapi/Controllers/AgentChatController.cs` - API endpoint for testing
- `docs/phase4-agent-framework-evaluation.md` - This document

### Modified Files
- `Directory.Packages.props` - Added `Microsoft.SemanticKernel.Agents.Core`
- `webapi/CopilotChatWebApi.csproj` - Added package reference

## Known Limitations

1. **Post-response memory extraction** not implemented in PoC
2. **Plugin registration** (GitHub, Jira, Graph) not integrated
3. **Agent thread persistence** not implemented (uses in-memory chat history)
4. **Experimental API warnings** (`SKEXP0110`) - Agent API still marked as preview

## References

- [SK Agent Framework Documentation](https://learn.microsoft.com/en-us/semantic-kernel/frameworks/agent/)
- [ChatCompletionAgent Guide](https://learn.microsoft.com/en-us/semantic-kernel/frameworks/agent/agent-types/chat-completion-agent)
- [SK Agents GA Announcement](https://devblogs.microsoft.com/semantic-kernel/semantic-kernel-agents-are-now-generally-available/)
- [Original Upgrade Plan](../plans/feat-semantic-kernel-upgrade.md)
