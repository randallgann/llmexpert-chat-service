// Copyright (c) Microsoft. All rights reserved.

using System.Text;

namespace CopilotChat.WebApi.Models.Storage;

/// <summary>
/// Represents a Qdrant collection name with component parts.
/// This provides a structured way to create, parse, and manipulate collection names.
/// Collection names follow the format: cc-userId-contextId-type where special characters in IDs are replaced with dashes.
/// </summary>
public class QdrantCollectionName
{
    /// <summary>
    /// The user ID component of the collection name.
    /// </summary>
    public string UserId { get; }

    /// <summary>
    /// The context ID component of the collection name.
    /// </summary>
    public string ContextId { get; }

    /// <summary>
    /// Optional collection type (chat, document, etc.).
    /// </summary>
    public string Type { get; }

    /// <summary>
    /// Constructor for creating a new collection name from components.
    /// </summary>
    /// <param name="userId">The user ID</param>
    /// <param name="contextId">The context ID</param>
    /// <param name="type">Optional type (chat, document, etc.)</param>
    public QdrantCollectionName(string userId, string contextId, string type = "default")
    {
        UserId = userId;
        ContextId = contextId;
        Type = type;
    }

    /// <summary>
    /// Try to parse a string into a QdrantCollectionName.
    /// </summary>
    /// <param name="collectionName">The collection name to parse</param>
    /// <param name="result">The parsed result, if successful</param>
    /// <returns>True if parsing was successful</returns>
    public static bool TryParse(string collectionName, out QdrantCollectionName? result)
    {
        result = null;

        // Expected format: cc-{userId}-{contextId}-{type}
        string[] parts = collectionName.Split('-');
        if (parts.Length < 4 || parts[0] != "cc")
        {
            return false;
        }

        // Handle cases where the collection name might have more parts due to IDs containing dashes
        // We need at least: cc, userId, contextId, type (4 parts minimum)
        if (parts.Length == 4)
        {
            result = new QdrantCollectionName(parts[1], parts[2], parts[3]);
        }
        else if (parts.Length > 4)
        {
            // The userId or contextId might contain dashes, so we need to reconstruct them
            // Assume the last part is the type and the second-to-last is at least part of contextId
            string type = parts[parts.Length - 1];
            string contextId = parts[parts.Length - 2];
            
            // Reconstruct userId from remaining parts (skip "cc" and the last two parts)
            string userId = string.Join("-", parts.Skip(1).Take(parts.Length - 3));
            
            result = new QdrantCollectionName(userId, contextId, type);
        }
        else
        {
            return false;
        }
        return true;
    }

    /// <summary>
    /// Normalize an ID to be valid for Qdrant collection names.
    /// </summary>
    /// <param name="id">The ID to normalize</param>
    /// <returns>A normalized ID with only letters, numbers, and dashes</returns>
    public static string NormalizeId(string id)
    {
        // Replace invalid characters with dashes to match Microsoft.KernelMemory.MemoryDb.Qdrant behavior
        StringBuilder sb = new StringBuilder();
        foreach (char c in id)
        {
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('-');
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Convert the object to a valid Qdrant collection name string.
    /// </summary>
    /// <returns>A properly formatted collection name using the format cc-userId-contextId-type</returns>
    public override string ToString()
    {
        string normalizedUserId = NormalizeId(UserId);
        string normalizedContextId = NormalizeId(ContextId);
        string normalizedType = NormalizeId(Type);
        
        // Format: cc-userId-contextId-type (where special characters in IDs are replaced with dashes)
        return $"cc-{normalizedUserId}-{normalizedContextId}-{normalizedType}";
    }
}