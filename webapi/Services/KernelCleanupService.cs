// Copyright (c) Microsoft. All rights reserved.

namespace CopilotChat.WebApi.Services;

/// <summary>
/// Background service that cleans up inactive kernels.
/// </summary>
public class KernelCleanupService : BackgroundService
{
    private readonly IKernelManager _kernelManager;
    private readonly ILogger<KernelCleanupService> _logger;
    private readonly TimeSpan _cleanupInterval;
    private readonly TimeSpan _kernelMaxInactiveTime;

    /// <summary>
    /// Initializes a new instance of the KernelCleanupService class.
    /// </summary>
    /// <param name="kernelManager">The kernel manager.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="configuration">The configuration.</param>
    public KernelCleanupService(
        IKernelManager kernelManager,
        ILogger<KernelCleanupService> logger,
        IConfiguration configuration)
    {
        this._kernelManager = kernelManager;
        this._logger = logger;

        // Get configuration values or use defaults
        this._cleanupInterval = TimeSpan.FromMinutes(
            configuration.GetValue("KernelManagement:CleanupIntervalMinutes", 30));

        this._kernelMaxInactiveTime = TimeSpan.FromMinutes(
            configuration.GetValue("KernelManagement:MaxInactiveTimeMinutes", 60));
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        this._logger.LogInformation("Kernel cleanup service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(this._cleanupInterval, stoppingToken);
                await this.CleanupKernelsAsync();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Normal shutdown
                break;
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Error during kernel cleanup");
            }
        }

        this._logger.LogInformation("Kernel cleanup service stopped");
    }

    /// <summary>
    /// Clean up inactive kernels.
    /// </summary>
    private async Task CleanupKernelsAsync()
    {
        this._logger.LogInformation("Starting kernel cleanup");

        try
        {
            var inactiveKeys = this._kernelManager.GetInactiveKernelKeys(this._kernelMaxInactiveTime).ToList();

            if (inactiveKeys.Count > 0)
            {
                this._logger.LogInformation("Cleaning up {Count} inactive kernels", inactiveKeys.Count);

                foreach (var key in inactiveKeys)
                {
                    string[] parts = key.Split(':');
                    if (parts.Length == 2)
                    {
                        string userId = parts[0];
                        string contextId = parts[1];
                        this._logger.LogInformation("Releasing inactive kernel {Key}", key);
                        await this._kernelManager.ReleaseUserKernelAsync(userId, contextId);
                    }
                }
            }
            else
            {
                this._logger.LogInformation("No inactive kernels found");
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error during kernel cleanup");
        }
    }
}
