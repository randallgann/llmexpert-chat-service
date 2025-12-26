# Frontend API Guide: Agent Framework Integration

This document provides guidance for the frontend team on integrating with the new Agent Framework PoC endpoint, including API differences, request/response formats, and implementation recommendations.

## Overview

The backend now supports two chat endpoints:

| Endpoint | Controller | Implementation | Status |
|----------|------------|----------------|--------|
| `POST /chats/{chatId}/messages` | ChatController | Traditional ChatPlugin | Production |
| `POST /agent/chats/{chatId}/messages` | AgentChatController | Agent Framework PoC | Experimental |

Both endpoints work with the same chat sessions and produce compatible responses, allowing for A/B testing and gradual migration.

---

## API Comparison

### Traditional Endpoint

**URL:** `POST /chats/{chatId}/messages`

**Request:**
```json
{
  "input": "Your message here",
  "variables": [
    {
      "key": "messageType",
      "value": "Message"
    }
  ],
  "contextId": "default",
  "images": []
}
```

**Required Fields:**
- `input` (string): The user's message
- `variables` (array): **Must include `messageType`** with value `"Message"`, `"Plan"`, or `"Document"`

**Optional Fields:**
- `contextId` (string): Context/channel identifier (defaults to `"default"`)
- `images` (array): For multimodal support (vision-capable models)

---

### Agent Framework Endpoint

**URL:** `POST /agent/chats/{chatId}/messages`

**Request:**
```json
{
  "input": "Your message here",
  "contextId": "default",
  "images": []
}
```

**Required Fields:**
- `input` (string): The user's message

**Optional Fields:**
- `contextId` (string): Context/channel identifier (defaults to `"default"`)
- `images` (array): For multimodal support (vision-capable models)
- `variables` (array): Accepted but **`messageType` is NOT required**

---

## Key Differences

| Feature | Traditional | Agent PoC |
|---------|-------------|-----------|
| `messageType` variable | **Required** | Not required |
| Memory retrieval | Always performed | Agent decides when needed |
| Response latency | 4-5 LLM calls | 1-2 LLM calls |
| Audience/intent extraction | Explicit | Implicit (agent reasoning) |

---

## Response Format

Both endpoints return the same response structure:

```json
{
  "value": "The assistant's response text...",
  "variables": [
    { "key": "chatId", "value": "guid-here" },
    { "key": "userId", "value": "user-id-here" },
    { "key": "contextId", "value": "default" },
    { "key": "agentFramework", "value": true }
  ]
}
```

**Note:** The agent endpoint includes `"agentFramework": true` in the variables to identify agent-generated responses.

---

## SignalR Events

Both endpoints use the same SignalR events for real-time updates:

| Event | Payload | Description |
|-------|---------|-------------|
| `ReceiveMessage` | `(chatId, userId, message)` | Initial message placeholder |
| `ReceiveMessageUpdate` | `(message)` | Streamed content updates |
| `ReceiveBotResponseStatus` | `(chatId, status)` | Status updates (e.g., "Generating response") |

No changes are required to SignalR handling.

---

## Image Upload (Multimodal)

Both endpoints support the same image format:

```json
{
  "input": "What's in this image?",
  "images": [
    {
      "url": "https://example.com/image.png",
      "mimeType": "image/png"
    },
    {
      "url": "data:image/jpeg;base64,/9j/4AAQ...",
      "mimeType": "image/jpeg"
    }
  ]
}
```

**Supported formats:**
- URL references (https://)
- Base64 data URIs (data:image/...)

---

## Implementation Recommendations

### Option 1: Feature Flag (Recommended for A/B Testing)

```typescript
const CHAT_API_ENDPOINT = featureFlags.useAgentFramework
  ? `/agent/chats/${chatId}/messages`
  : `/chats/${chatId}/messages`;

const payload = featureFlags.useAgentFramework
  ? { input: message, contextId }
  : { input: message, contextId, variables: [{ key: 'messageType', value: 'Message' }] };

await fetch(CHAT_API_ENDPOINT, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(payload)
});
```

### Option 2: Configuration-Based

```typescript
// config.ts
export const chatConfig = {
  useAgentFramework: process.env.REACT_APP_USE_AGENT_FRAMEWORK === 'true',
  baseUrl: process.env.REACT_APP_API_URL || 'http://localhost:5000'
};

// chatService.ts
export async function sendMessage(chatId: string, message: string, contextId: string = 'default') {
  const endpoint = chatConfig.useAgentFramework
    ? `${chatConfig.baseUrl}/agent/chats/${chatId}/messages`
    : `${chatConfig.baseUrl}/chats/${chatId}/messages`;

  const body: any = { input: message, contextId };

  if (!chatConfig.useAgentFramework) {
    body.variables = [{ key: 'messageType', value: 'Message' }];
  }

  return fetch(endpoint, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body)
  });
}
```

### Option 3: User Preference Toggle

Allow users to switch between modes in the UI:

```typescript
// In user settings or chat interface
const [useAgentMode, setUseAgentMode] = useState(false);

// Toggle component
<Switch
  label="Use Agent Mode (Experimental)"
  checked={useAgentMode}
  onChange={setUseAgentMode}
/>
```

---

## Agent Info Endpoint

A new endpoint is available to check agent status:

**URL:** `GET /agent/info`

**Response:**
```json
{
  "name": "ChatCopilotAgent",
  "framework": "Semantic Kernel Agent Framework",
  "version": "1.68.0",
  "status": "Proof of Concept",
  "description": "Agent-based chat implementation using ChatCompletionAgent",
  "features": [
    "Automatic memory retrieval via tool calling",
    "Simplified orchestration",
    "Built-in function calling",
    "Multimodal support (images)"
  ],
  "comparison": {
    "traditionalEndpoint": "/chats/{chatId}/messages",
    "agentEndpoint": "/agent/chats/{chatId}/messages",
    "note": "Both endpoints can be used with the same chat sessions for comparison"
  }
}
```

---

## Testing Checklist

Before switching to the agent endpoint in production:

- [ ] Verify chat responses are comparable in quality
- [ ] Test memory retrieval (ask about previous conversations/documents)
- [ ] Test image upload with vision-capable models
- [ ] Verify SignalR streaming works correctly
- [ ] Check response latency differences
- [ ] Test error handling (timeouts, invalid requests)
- [ ] Validate citations are returned correctly

---

## Rollback Plan

If issues arise with the agent endpoint, the frontend can immediately switch back by:

1. Changing the endpoint URL from `/agent/chats/...` to `/chats/...`
2. Re-adding the `messageType` variable to the request payload

No backend changes are required for rollback.

---

## Questions?

For backend-related questions about the Agent Framework, refer to:
- [Phase 4 Evaluation Document](./phase4-agent-framework-evaluation.md)
- [Semantic Kernel Upgrade Plan](../plans/feat-semantic-kernel-upgrade.md)
