using System.Diagnostics;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Resources.PossibleIssues.Contracts;
using TeslaSolarCharger.Server.Scheduling;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Resources.Contracts;

namespace TeslaSolarCharger.Server.Services;

public class StartupService(
    ILogger<StartupService> logger,
    IServiceScopeFactory serviceScopeFactory,
    IHostApplicationLifetime applicationLifetime,
    JobManager jobManager,
    ISettings settings,
    IIssueKeys issueKeys,
    IConstants constants,
    IDateTimeProvider dateTimeProvider) : IStartupService
{
    public async Task RunUntilSuccessful()
    {
        logger.LogInformation("Starting application startup tasks...");
        applicationLifetime.ApplicationStopped.Register(StopAllServices);
        var stoppingToken = applicationLifetime.ApplicationStopping;
        try
        {
            if (!Debugger.IsAttached)//Do not wait on debugging to improve startup time, while debugging UI behaviour is not important
            {
                await Task.Delay(constants.StartupDelay, stoppingToken).ConfigureAwait(false); // Allow kestrel to start properly
            }
            await RepeatStartupUntilSuccessful(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Application is stopping, so startup is not continued.");
        }
    }

    private async Task RepeatStartupUntilSuccessful(CancellationToken stoppingToken)
    {
        //A failed restore is not repeated: it replaces the database, which is in use as soon as the error is displayed.
        if (!await TryRun(routine => routine.RestorePendingBackup(), () => "Restart Solar4Car to try again.").ConfigureAwait(false))
        {
            return;
        }
        while (!await TryRun(PrepareApplicationAndStartJobs, GetNextAttemptHint).ConfigureAwait(false))
        {
            await Task.Delay(constants.StartupRetryInterval, stoppingToken).ConfigureAwait(false);
            if (settings.RestartNeeded)
            {
                logger.LogWarning("Startup is not repeated as a restart is needed.");
                await ReportCrash(settings.StartupCrashMessage, "Restart Solar4Car to apply the uploaded backup.", null).ConfigureAwait(false);
                return;
            }
        }
        MarkStartupAsCompleted();
        await NotifyTelegramEnabled().ConfigureAwait(false);
    }

    /// <summary>
    /// While a step runs the startup page is displayed, so nobody can change the configuration at the same time. After a
    /// failure the UI is available to display the error.
    /// </summary>
    private async Task<bool> TryRun(Func<IStartupRoutine, Task> step, Func<string> getHint)
    {
        settings.IsStartupCompleted = false;
        try
        {
            //A new scope for each attempt, as database contexts of a failed attempt might contain invalid changes.
            using var scope = serviceScopeFactory.CreateScope();
            await step(scope.ServiceProvider.GetRequiredService<IStartupRoutine>()).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Crashed on startup");
            settings.CrashedOnStartup = true;
            settings.StartupCrashMessage = ex.Message;
            await StopPartlyStartedJobs().ConfigureAwait(false);
            await ReportCrash(ex.Message, getHint(), ex.StackTrace).ConfigureAwait(false);
            MarkStartupAsCompleted();
            return false;
        }
    }

    private async Task PrepareApplicationAndStartJobs(IStartupRoutine routine)
    {
        await routine.PrepareApplication().ConfigureAwait(false);
        using (var scope = serviceScopeFactory.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IErrorHandlingService>()
                .HandleErrorResolved(issueKeys.CrashedOnStartup, null).ConfigureAwait(false);
        }
        //Jobs do not start while this is set. Needs to be the last step, so jobs never run after a failed startup.
        settings.CrashedOnStartup = false;
        settings.StartupCrashMessage = null;
        await jobManager.StartJobs().ConfigureAwait(false);
    }

    private async Task StopPartlyStartedJobs()
    {
        try
        {
            await jobManager.StopJobs().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not stop jobs after failed startup");
        }
    }

    private async Task ReportCrash(string? crashMessage, string hint, string? stackTrace)
    {
        try
        {
            using var scope = serviceScopeFactory.CreateScope();
            var errorHandlingService = scope.ServiceProvider.GetRequiredService<IErrorHandlingService>();
            await errorHandlingService.HandleError(nameof(StartupService), "Startup", "Solar4Car crashed on startup",
                $"{hint} Exception Message: {crashMessage}", issueKeys.CrashedOnStartup, null, stackTrace).ConfigureAwait(false);
            //The job that normally sends the messages is not running. Each error is only sent once.
            await errorHandlingService.SendTelegramMessages().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            //The database might be the reason for the crash. This must not prevent the next attempt.
            logger.LogError(ex, "Could not report failed startup");
        }
    }

    private string GetNextAttemptHint()
    {
        var nextAttempt = dateTimeProvider.DateTimeOffSetNow().Add(constants.StartupRetryInterval);
        return $"Next attempt at {nextAttempt:yyyy-MM-dd HH:mm}.";
    }

    private void MarkStartupAsCompleted()
    {
        settings.StartupTime = dateTimeProvider.DateTimeOffSetUtcNow();
        settings.IsStartupCompleted = true;
    }

    private async Task NotifyTelegramEnabled()
    {
        try
        {
            using var scope = serviceScopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ITelegramService>()
                .SendMessage("Error messages via Telegram enabled. Note: Error and error resolved messages are only sent every five minutes.")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send Telegram message after startup");
        }
    }

    private void StopAllServices()
    {
        using var scope = serviceScopeFactory.CreateScope();
        scope.ServiceProvider.GetRequiredService<ICoreService>().KillAllServices().GetAwaiter().GetResult();
    }
}
