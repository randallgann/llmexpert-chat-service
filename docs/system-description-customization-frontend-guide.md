# System Description Customization - Frontend Implementation Guide

## Overview

This document provides the frontend engineering team with the information needed to implement user interface components for kernel-specific system description customization in Chat Copilot.

## Background

Each kernel/channel can now have its own unique and configurable system description that:

- Provides identification and summary info about the channel
- Describes the purpose of each channel chat kernel (responding to questions about channel contents)
- Can be customized by users through the dashboard UI
- Has a default context-specific description that gets populated upon kernel creation

## API Endpoints

The backend provides the following REST API endpoints for system description management:

### 1. Get System Description

```
GET /userconfig/systemdescription?contextId={contextId}
```

**Query Parameters:**

- `contextId` (optional): The context ID (e.g., channel ID). Defaults to "default" if not provided.

**Response:**

```json
{
  "contextId": "youtube-channel-123",
  "systemDescription": "Custom system description text...",
  "hasCustomSystemDescription": true
}
```

### 2. Update System Description

```
POST /userconfig/systemdescription
```

**Request Body:**

```json
{
  "contextId": "youtube-channel-123",
  "systemDescription": "New custom system description..."
}
```

**Response:**

```json
{
  "contextId": "youtube-channel-123",
  "systemDescription": "New custom system description...",
  "safeSystemDescription": "New custom system description..."
}
```

### 3. Reset System Description

```
POST /userconfig/systemdescription/reset?contextId={contextId}
```

**Query Parameters:**

- `contextId` (optional): The context ID to reset. Defaults to "default" if not provided.

**Response:**

```json
{
  "success": true,
  "contextId": "youtube-channel-123",
  "message": "System description reset to default"
}
```

## Authentication

All endpoints require user authentication. The system automatically determines the user ID from the authenticated session using the `IAuthInfo` service.

When authentication type is set to `None`, you can use these custom headers for testing:

- `X-User-Id`: Custom user ID for the request
- `X-User-Name`: Custom user name for the request

## Default System Descriptions

### Default Context

```
"This is a chat between an intelligent AI bot named Copilot and one or more participants. SK stands for Semantic Kernel, the AI platform used to build the bot. The AI was trained on data through 2021 and is not aware of events that have occurred since then. It also has no ability to access data on the Internet, so it should not claim that it can or say that it will go and look things up. Try to be concise with your answers, though it is not required. Knowledge cutoff: {{$knowledgeCutoff}} / Current date: {{TimePlugin.Now}}."
```

### Channel-Specific Context

```
"This is a specialized AI assistant for the '{contextId}' channel/context. I have access to information and documents specific to this channel and can answer questions about the content and topics discussed here. I can help analyze, summarize, and provide insights based on the available channel information. My knowledge is based on the uploaded documents and transcripts for this specific channel context. Knowledge cutoff: {{$knowledgeCutoff}} / Current date: {{TimePlugin.Now}}."
```

## UI Components to Implement

### 1. System Description Settings Panel

**Location:** Channel/Context settings page or dashboard

**Components:**

- **Text Area**: Multi-line input for system description
- **Character Counter**: Show current length and any limits
- **Preview Section**: Show how the description will appear to the AI
- **Save Button**: Save changes
- **Reset Button**: Reset to default description
- **Cancel Button**: Discard changes

**Example Layout:**

```
┌─────────────────────────────────────────────────┐
│ System Description Settings                     │
├─────────────────────────────────────────────────┤
│ Context: youtube-channel-123                    │
│                                                 │
│ ┌─────────────────────────────────────────────┐ │
│ │ [Text Area - Multi-line input]              │ │
│ │ This is a specialized AI assistant for...   │ │
│ │                                             │ │
│ │                                             │ │
│ └─────────────────────────────────────────────┘ │
│ Characters: 250/2000                            │
│                                                 │
│ [Save] [Reset to Default] [Cancel]             │
└─────────────────────────────────────────────────┘
```

### 2. System Description Indicator

**Location:** Chat interface header or channel selector

**Purpose:** Show users if a channel has a custom system description

**Components:**

- **Icon/Badge**: Visual indicator of customization
- **Tooltip**: Brief description on hover
- **Quick Edit Link**: Direct access to settings

### 3. Channel List Enhancement

**Location:** Channel/context selection list

**Enhancement:** Add visual indicators for channels with custom system descriptions

**Components:**

- **Custom Badge**: Small indicator next to channel names
- **Quick Preview**: Hover tooltip showing first few lines of description

## Implementation Steps

### Phase 1: Basic Functionality

1. Create system description settings component
2. Implement API integration for GET/POST operations
3. Add basic validation and error handling
4. Implement save/cancel functionality

### Phase 2: Enhanced UX

1. Add reset to default functionality
2. Implement character counting and validation
3. Add preview functionality
4. Implement auto-save or draft saving

### Phase 3: Visual Indicators

1. Add system description indicators to channel list
2. Implement quick edit access from chat interface
3. Add bulk operations for multiple channels

## State Management

### Required State

```javascript
interface SystemDescriptionState {
  contextId: string;
  originalDescription: string | null;
  currentDescription: string | null;
  hasCustomDescription: boolean;
  isLoading: boolean;
  isDirty: boolean;
  error: string | null;
}
```

### State Updates

- **Load**: Fetch current description on component mount
- **Edit**: Update current description as user types
- **Save**: POST to API and update state
- **Reset**: POST to reset endpoint and reload
- **Cancel**: Revert to original description

## Error Handling

### Common Error Scenarios

1. **Network Errors**: Connection issues during API calls
2. **Authentication Errors**: User session expired
3. **Validation Errors**: Description too long or invalid content
4. **Permission Errors**: User lacks access to modify context

### Error Display

- **Inline Validation**: Real-time feedback as user types
- **Toast Notifications**: Success/error messages for actions
- **Form Validation**: Prevent submission of invalid data

## Testing Scenarios

### Unit Tests

1. Component renders correctly with/without custom description
2. Form validation works correctly
3. API calls are made with correct parameters
4. State updates correctly on user actions

### Integration Tests

1. Full save/load cycle works correctly
2. Reset functionality works as expected
3. Error handling displays appropriate messages
4. Authentication integration works correctly

### User Acceptance Tests

1. User can customize system description for a channel
2. User can reset description to default
3. Custom descriptions persist across sessions
4. Visual indicators show customization status

## Performance Considerations

1. **Debounced Input**: Avoid excessive API calls during typing
2. **Lazy Loading**: Load descriptions only when needed
3. **Caching**: Cache descriptions for frequently accessed channels
4. **Batch Operations**: If implementing bulk editing

## Accessibility

1. **Keyboard Navigation**: All components accessible via keyboard
2. **Screen Readers**: Proper ARIA labels and descriptions
3. **Color Contrast**: Visual indicators meet accessibility standards
4. **Focus Management**: Logical tab order and focus indicators

## Security Considerations

1. **Input Sanitization**: Validate and sanitize all user input
2. **XSS Prevention**: Escape content when displaying descriptions
3. **CSRF Protection**: Include CSRF tokens in API requests
4. **Content Length**: Enforce reasonable limits on description length

## Additional Notes

- System descriptions support template variables like `{{$knowledgeCutoff}}` and `{{TimePlugin.Now}}`
- The backend automatically handles the TimeSkill → TimePlugin replacement for backward compatibility
- Changes take effect immediately for new chat sessions
- Existing chat sessions continue using their original system description until a new kernel is created
