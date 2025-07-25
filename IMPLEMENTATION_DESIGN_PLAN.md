# Chat Copilot PostgreSQL Persistence Implementation Plan

## Executive Summary

The Chat Copilot application currently loses all kernel configurations, chat sessions, and messages when restarted due to in-memory storage. This design document outlines a comprehensive plan to implement PostgreSQL persistence, ensuring full state recovery across application restarts.

## Current State Analysis

### Issues Identified
1. **Kernel Storage**: Kernels stored in-memory only (`ConcurrentDictionary`), lost on restart
2. **Chat Storage**: Using "volatile" storage type, all data lost on restart
3. **Configuration**: `ChatStore.Type = "volatile"` in appsettings.json
4. **No PostgreSQL Integration**: Currently supports only Volatile, FileSystem, and Cosmos DB

### What Persists Currently
- Qdrant vector collections (separate service)
- Nothing else with current configuration

## Implementation Design

### Architecture Overview

```mermaid
graph TB
    subgraph "Application Layer"
        API[Web API Controllers]
        KM[Kernel Manager]
        Repos[Repositories]
    end
    
    subgraph "Storage Abstraction"
        IStorage[IStorageContext Interface]
        Volatile[VolatileContext]
        FileSystem[FileSystemContext]
        Cosmos[CosmosDbContext]
        Postgres[PostgresContext - NEW]
    end
    
    subgraph "Data Layer"
        PG[(PostgreSQL Database)]
        Qdrant[(Qdrant Vector DB)]
    end
    
    API --> KM
    API --> Repos
    KM --> IStorage
    Repos --> IStorage
    IStorage --> Postgres
    Postgres --> PG
    KM --> Qdrant
```

### Key Components to Implement

#### 1. PostgresContext<T> Storage Provider
Create a new storage provider following the existing pattern:

```csharp
public class PostgresContext<T> : IStorageContext<T>
{
    // Implement CRUD operations using Npgsql
    // Support transactions for consistency
    // Handle JSON serialization for complex types
}
```

#### 2. PostgreSQL Configuration
Extend configuration to support PostgreSQL:

```json
"ChatStore": {
    "Type": "postgres",
    "Postgres": {
        "ConnectionString": "Host=postgres-service;Database=chatcopilot;..."
    }
}
```

#### 3. Repository Updates
Update repositories to handle PostgreSQL-specific operations:
- Efficient batch operations
- Transaction support
- Optimized queries for large datasets

### Implementation Phases

#### Phase 1: Infrastructure Setup (Week 1)
1. **Create PostgresContext<T> Implementation**
   - Implement IStorageContext interface
   - Add Npgsql dependency
   - Create connection management
   - Implement CRUD operations

2. **Configuration Updates**
   - Add PostgreSQL configuration section
   - Update ServiceCollection registration
   - Add connection string from K8s secrets

3. **Database Migration Tools**
   - Create schema initialization scripts
   - Add migration support for schema updates
   - Create health check endpoints

#### Phase 2: Kernel Persistence (Week 2)
1. **UserKernelConfig Storage**
   - Migrate from in-memory to PostgreSQL
   - Implement proper serialization for JSONB fields
   - Add retry logic for transient failures

2. **Kernel State Management**
   - Optionally store kernel state snapshots
   - Implement kernel recovery logic
   - Add last-access-time tracking

3. **Testing**
   - Unit tests for PostgresContext
   - Integration tests with test database
   - Performance benchmarks

#### Phase 3: Chat Data Migration (Week 3)
1. **Repository Updates**
   - Update ChatSessionRepository
   - Update ChatMessageRepository
   - Update ChatParticipantRepository
   - Update ChatMemorySourceRepository

2. **Transaction Support**
   - Implement transactional chat creation
   - Ensure message consistency
   - Add rollback capabilities

3. **Data Migration**
   - Create migration tools for existing data
   - Support gradual migration from volatile storage
   - Implement data validation

#### Phase 4: Startup Recovery (Week 4)
1. **Application Startup Logic**
   ```csharp
   public class StartupRecoveryService : IHostedService
   {
       // Load active kernel configurations
       // Restore recent chat sessions
       // Warm up caches
       // Verify database connectivity
   }
   ```

2. **Graceful Degradation**
   - Fallback to in-memory if DB unavailable
   - Queue operations during DB outages
   - Implement circuit breaker pattern

3. **Performance Optimization**
   - Connection pooling configuration
   - Query optimization
   - Caching strategy for hot data

### Technical Considerations

#### 1. Connection Management
```csharp
services.AddDbContext<ChatCopilotDbContext>(options =>
{
    options.UseNpgsql(connectionString, npgsqlOptions =>
    {
        npgsqlOptions.EnableRetryOnFailure(3);
        npgsqlOptions.CommandTimeout(30);
    });
});
```

#### 2. JSON Serialization
```csharp
// Configure JSON serialization for JSONB columns
options.UseNpgsql(connectionString, npgsqlOptions =>
{
    npgsqlOptions.UseJsonNet();
});
```

#### 3. Performance Optimizations
- Use prepared statements
- Implement connection pooling
- Add appropriate indexes
- Use async/await throughout

#### 4. Error Handling
```csharp
public async Task<T> CreateAsync(T entity)
{
    try
    {
        // Implementation
    }
    catch (PostgresException ex) when (ex.SqlState == "23505")
    {
        // Handle unique constraint violations
    }
    catch (NpgsqlException ex)
    {
        // Handle connection issues
    }
}
```

### Deployment Considerations

#### 1. Kubernetes Configuration
```yaml
env:
  - name: ChatStore__Type
    value: "postgres"
  - name: ChatStore__Postgres__ConnectionString
    valueFrom:
      secretKeyRef:
        name: postgres-secrets
        key: connection-string
```

#### 2. Database Initialization
- Use init containers for schema creation
- Implement database readiness checks
- Support rolling updates without downtime

#### 3. Monitoring and Observability
- Add metrics for database operations
- Implement structured logging
- Create dashboards for key metrics

### Testing Strategy

#### 1. Unit Tests
- Mock IStorageContext for existing tests
- Test PostgresContext implementation
- Validate serialization/deserialization

#### 2. Integration Tests
- Use Testcontainers for PostgreSQL
- Test full CRUD operations
- Validate transaction behavior

#### 3. Performance Tests
- Benchmark bulk operations
- Test concurrent access patterns
- Validate connection pool behavior

### Rollback Plan

1. **Feature Toggle**
   ```csharp
   var storageType = configuration["ChatStore:Type"];
   if (featureManager.IsEnabled("UsePostgres"))
   {
       storageType = "postgres";
   }
   ```

2. **Gradual Rollout**
   - Start with kernel configs only
   - Monitor performance and errors
   - Gradually migrate chat data

3. **Data Export**
   - Implement export to JSON
   - Support migration between storage types
   - Maintain backward compatibility

### Success Metrics

1. **Reliability**
   - Zero data loss on restart
   - 99.9% availability during deployments
   - < 100ms latency for read operations

2. **Performance**
   - < 500ms for chat session creation
   - < 50ms for message retrieval
   - Support 1000+ concurrent users

3. **Operational**
   - Automated backup/restore
   - Self-healing capabilities
   - Clear error messages and logs

## Conclusion

This implementation plan provides a robust path to PostgreSQL persistence while maintaining the existing architecture's flexibility. The phased approach allows for gradual migration with minimal risk, and the design supports future scalability requirements.