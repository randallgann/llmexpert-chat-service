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
    /// Configuration for secrets to fetch from GCP Secret Manager
    /// </summary>
    private static readonly (string SecretName, string ConfigPath, string? KeyPrefix)[] SecretConfigs =
    {
        ("OPENAI_API_KEY", "KernelMemory:Services:OpenAI:APIKey", "sk-"),
        ("GOOGLE_AI_API_KEY", "GoogleAI:ApiKey", "AIza"),
        ("ANTHROPIC_API_KEY", "Anthropic:ApiKey", "sk-ant-"),
        ("XAI_API_KEY", "XAI:ApiKey", "xai-"),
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
            foreach (var (secretName, configPath, keyPrefix) in SecretConfigs)
            {
                var secretValue = FetchSecret(client, projectId, secretName, keyPrefix, logger);
                if (!string.IsNullOrEmpty(secretValue))
                {
                    secrets[configPath] = secretValue;
                    anyKeyRetrieved = true;
                    logger?.LogInformation("Successfully retrieved {SecretName} from GCP Secret Manager", secretName);
                    Console.WriteLine($"Successfully retrieved {secretName} from GCP Secret Manager");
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
            var message = $"Error accessing Google Cloud Secret Manager: {ex.Message}";
            logger?.LogError(ex, message);
            Console.WriteLine(message);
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
                    Console.WriteLine($"Service account key file not found at: {keyFilePath}");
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
                Console.WriteLine($"Error loading service account key file: {ex.Message}");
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
        string? expectedPrefix,
        ILogger? logger)
    {
        var secretPath = $"projects/{projectId}/secrets/{secretName}/versions/latest";
        Console.WriteLine($"Attempting to access secret: {secretPath}");

        try
        {
            var response = client.AccessSecretVersion(secretPath);
            var secretValue = response.Payload.Data.ToStringUtf8();

            // Debug output - safely show part of the key
            string keyForLogging = FormatKeyForLogging(secretValue);
            Console.WriteLine($"Retrieved {secretName} from GCP Secret Manager: {keyForLogging}");

            // Check for placeholder or invalid key patterns
            if (secretValue.Contains("your-") || secretValue.Contains("placeholder") || secretValue.Contains("dummy"))
            {
                Console.WriteLine($"WARNING: The retrieved {secretName} appears to be a placeholder: {keyForLogging}");
                return null;
            }

            // Validate key format if a prefix is specified
            if (!string.IsNullOrEmpty(expectedPrefix) && !secretValue.StartsWith(expectedPrefix))
            {
                // Special case for OpenAI which can also start with "org-"
                if (secretName == "OPENAI_API_KEY" && secretValue.StartsWith("org-"))
                {
                    return secretValue;
                }

                Console.WriteLine($"WARNING: Retrieved {secretName} doesn't match expected format (should start with '{expectedPrefix}'): {keyForLogging}");
                return null;
            }

            return secretValue;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not retrieve {secretName}: {ex.Message}");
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
            Console.WriteLine("Checking for fallback API key sources (environment variables)...");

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
                    logger?.LogWarning("Using {ProviderName} API key from environment variable {EnvVar}", providerName, envVar);
                    Console.WriteLine($"Using {providerName} API key from environment variable {envVar}: {keyForLogging}");
                    secrets[configPath] = envKey;
                }
                else
                {
                    Console.WriteLine($"Environment variable {envVar} not set");
                }
            }

            // Also check for OpenAI DirectKey fallback (legacy support)
            string? directKey = config.GetValue<string>("OpenAI:DirectKey");
            if (!string.IsNullOrEmpty(directKey) && !secrets.ContainsKey("KernelMemory:Services:OpenAI:APIKey"))
            {
                logger?.LogWarning("Using direct OpenAI key from configuration (for development only)");
                Console.WriteLine("Using direct OpenAI key from configuration");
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
            Console.WriteLine($"Error applying fallback API keys: {ex.Message}");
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
