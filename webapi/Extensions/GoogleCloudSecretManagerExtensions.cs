// Copyright (c) Microsoft. All rights reserved.

using Google.Apis.Auth.OAuth2;
using Google.Cloud.SecretManager.V1;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CopilotChat.WebApi.Extensions;

/// <summary>
/// Extension methods for Google Cloud Secret Manager integration
/// </summary>
public static class GoogleCloudSecretManagerExtensions
{
    /// <summary>
    /// Configuration for secrets to fetch from GCP Secret Manager.
    /// KnownPrefixes are advisory: a mismatch logs a warning but the key is still used,
    /// because providers evolve their key formats faster than this list (issue #20 —
    /// Google moved from "AIza" to "AQ." and the old hard rejection silently discarded
    /// a working key). Placeholder detection in FetchSecret still rejects outright.
    /// </summary>
    private static readonly (string SecretName, string ConfigPath, string[] KnownPrefixes)[] SecretConfigs =
    {
        ("OPENAI_API_KEY", "KernelMemory:Services:OpenAI:APIKey", new[] { "sk-", "org-" }),
        ("GOOGLE_AI_API_KEY", "GoogleAI:ApiKey", new[] { "AIza", "AQ." }),
        ("ANTHROPIC_API_KEY", "Anthropic:ApiKey", new[] { "sk-ant-" }),
        ("XAI_API_KEY", "XAI:ApiKey", new[] { "xai-" }),
    };

    /// <summary>
    /// Add Google Cloud Secret Manager as a configuration source
    /// </summary>
    /// <param name="configBuilder">The configuration builder</param>
    /// <param name="projectId">Google Cloud project ID</param>
    /// <param name="logger">Optional logger</param>
    /// <returns>True if at least one valid API key was successfully retrieved and added to the configuration, false otherwise</returns>
    public static bool AddGoogleCloudSecretManager(
        this IConfigurationBuilder configBuilder,
        string projectId,
        ILogger? logger = null)
    {
        if (string.IsNullOrEmpty(projectId))
        {
            logger?.LogWarning("GCP ProjectId is empty. Skipping Google Cloud Secret Manager integration.");
            return false;
        }

        try
        {
            // Check if we have a key file path configured
            string? keyFilePath = configBuilder.Build().GetValue<string>("GCP:ServiceAccountKeyPath");

            logger?.LogInformation("Fetching secrets from Google Cloud Secret Manager for project {ProjectId}", projectId);

            // Create the Secret Manager client with the appropriate credentials
            SecretManagerServiceClient? client = CreateSecretManagerClient(keyFilePath, logger);
            if (client == null)
            {
                return false;
            }

            var secrets = new Dictionary<string, string?>();
            bool anyKeyRetrieved = false;

            // Fetch all configured secrets
            foreach (var (secretName, configPath, knownPrefixes) in SecretConfigs)
            {
                var secretValue = FetchSecret(client, projectId, secretName, knownPrefixes, logger);
                if (!string.IsNullOrEmpty(secretValue))
                {
                    secrets[configPath] = secretValue;
                    anyKeyRetrieved = true;
                    logger?.LogInformation("Successfully retrieved {SecretName} from GCP Secret Manager", secretName);
                }
            }

            if (anyKeyRetrieved)
            {
                configBuilder.AddInMemoryCollection(secrets);
            }

            return anyKeyRetrieved;
        }
        catch (Exception ex)
        {
            // Log the error but don't throw - allow the app to start
            // and potentially use other configuration sources
            logger?.LogError(ex, "Error accessing Google Cloud Secret Manager");
            return false;
        }
    }

    /// <summary>
    /// Creates a Secret Manager client with the appropriate credentials
    /// </summary>
    private static SecretManagerServiceClient? CreateSecretManagerClient(string? keyFilePath, ILogger? logger)
    {
        if (!string.IsNullOrEmpty(keyFilePath))
        {
            logger?.LogInformation("Using service account key file from: {KeyFilePath}", keyFilePath);

            try
            {
                if (!File.Exists(keyFilePath))
                {
                    logger?.LogWarning("Service account key file not found at: {KeyFilePath}", keyFilePath);
                    return null;
                }

                var credential = CredentialFactory.FromFile<Google.Apis.Auth.OAuth2.ServiceAccountCredential>(keyFilePath)
                    .ToGoogleCredential()
                    .CreateScoped(SecretManagerServiceClient.DefaultScopes);

                return new SecretManagerServiceClientBuilder
                {
                    Credential = credential
                }.Build();
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error loading service account key file from {KeyFilePath}", keyFilePath);
                return null;
            }
        }
        else
        {
            // Fall back to default credentials - for local development
            logger?.LogInformation("No service account key file specified, using default credentials");
            return new SecretManagerServiceClientBuilder().Build();
        }
    }

    /// <summary>
    /// Fetches a single secret from GCP Secret Manager
    /// </summary>
    private static string? FetchSecret(
        SecretManagerServiceClient client,
        string projectId,
        string secretName,
        string[] knownPrefixes,
        ILogger? logger)
    {
        var secretPath = $"projects/{projectId}/secrets/{secretName}/versions/latest";
        logger?.LogInformation("Attempting to access secret: {SecretPath}", secretPath);

        try
        {
            var response = client.AccessSecretVersion(secretPath);
            var secretValue = response.Payload.Data.ToStringUtf8();

            // Debug output - safely show part of the key
            string keyForLogging = FormatKeyForLogging(secretValue);
            logger?.LogInformation("Retrieved {SecretName} from GCP Secret Manager: {KeyExcerpt}", secretName, keyForLogging);

            // Check for placeholder or invalid key patterns
            if (secretValue.Contains("your-") || secretValue.Contains("placeholder") || secretValue.Contains("dummy"))
            {
                logger?.LogWarning("The retrieved {SecretName} appears to be a placeholder: {KeyExcerpt}", secretName, keyForLogging);
                return null;
            }

            // Advisory format check only — an unrecognized prefix is logged but the key is
            // still used, because provider key formats change over time (issue #20).
            if (knownPrefixes.Length > 0 && !knownPrefixes.Any(prefix => secretValue.StartsWith(prefix, StringComparison.Ordinal)))
            {
                logger?.LogWarning(
                    "Retrieved {SecretName} doesn't match any known prefix ({KnownPrefixes}) — using it anyway; update SecretConfigs if the provider changed its key format: {KeyExcerpt}",
                    secretName, string.Join(", ", knownPrefixes), keyForLogging);
            }

            return secretValue;
        }
        catch (Exception ex)
        {
            logger?.LogWarning("Could not retrieve {SecretName}: {Reason}", secretName, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Formats an API key for safe logging (shows only prefix and suffix)
    /// </summary>
    private static string FormatKeyForLogging(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return "<empty>";
        }

        return key.Length > 10
            ? $"{key.Substring(0, 5)}...{key.Substring(key.Length - 3)}"
            : "key too short";
    }

    /// <summary>
    /// Fallback to use environment variables or direct keys for development/testing when Secret Manager is unavailable
    /// </summary>
    public static IConfigurationBuilder AddFallbackApiKeys(
        this IConfigurationBuilder configBuilder,
        ILogger? logger = null)
    {
        try
        {
            logger?.LogInformation("Checking for fallback API key sources (environment variables)...");

            var secrets = new Dictionary<string, string?>();
            var config = configBuilder.Build();

            // Check each provider's environment variable
            var envVarMappings = new (string EnvVar, string ConfigPath, string ProviderName)[]
            {
                ("OPENAI_API_KEY", "KernelMemory:Services:OpenAI:APIKey", "OpenAI"),
                ("GOOGLE_AI_API_KEY", "GoogleAI:ApiKey", "Google AI"),
                ("ANTHROPIC_API_KEY", "Anthropic:ApiKey", "Anthropic"),
                ("XAI_API_KEY", "XAI:ApiKey", "xAI"),
            };

            foreach (var (envVar, configPath, providerName) in envVarMappings)
            {
                string? envKey = Environment.GetEnvironmentVariable(envVar);

                if (!string.IsNullOrEmpty(envKey))
                {
                    string keyForLogging = FormatKeyForLogging(envKey);
                    logger?.LogWarning("Using {ProviderName} API key from environment variable {EnvVar}: {KeyExcerpt}", providerName, envVar, keyForLogging);
                    secrets[configPath] = envKey;
                }
                else
                {
                    logger?.LogInformation("Environment variable {EnvVar} not set", envVar);
                }
            }

            // Also check for OpenAI DirectKey fallback (legacy support)
            string? directKey = config.GetValue<string>("OpenAI:DirectKey");
            if (!string.IsNullOrEmpty(directKey) && !secrets.ContainsKey("KernelMemory:Services:OpenAI:APIKey"))
            {
                logger?.LogWarning("Using direct OpenAI key from configuration (for development only)");
                secrets["KernelMemory:Services:OpenAI:APIKey"] = directKey;
            }

            if (secrets.Count > 0)
            {
                configBuilder.AddInMemoryCollection(secrets);
            }

            return configBuilder;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Error applying fallback API keys");
            return configBuilder;
        }
    }

    /// <summary>
    /// Legacy method for backward compatibility - calls AddFallbackApiKeys
    /// </summary>
    public static IConfigurationBuilder AddFallbackOpenAIKey(
        this IConfigurationBuilder configBuilder,
        ILogger? logger = null)
    {
        return configBuilder.AddFallbackApiKeys(logger);
    }
}
