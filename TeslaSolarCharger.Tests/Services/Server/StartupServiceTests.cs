using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Quartz;
using TeslaSolarCharger.Server;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Resources.PossibleIssues;
using TeslaSolarCharger.Server.Resources.PossibleIssues.Contracts;
using TeslaSolarCharger.Server.Scheduling;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Resources.Contracts;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server;

public sealed class StartupServiceTests : IAsyncDisposable
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);

    private readonly DateTimeOffset _now = new(2026, 12, 15, 1, 28, 0, TimeSpan.Zero);
    private readonly Settings _settings = new();
    private readonly IIssueKeys _issueKeys = new IssueKeys();
    private readonly Mock<IStartupRoutine> _routine = new();
    private readonly Mock<IErrorHandlingService> _errorHandlingService = new();
    private readonly Mock<ITelegramService> _telegramService = new();
    private readonly Mock<ICoreService> _coreService = new();
    private readonly Mock<IConfigurationWrapper> _configurationWrapper = new();
    private readonly Mock<IConstants> _constants = new();
    private readonly FakeApplicationLifetime _lifetime = new();
    private readonly List<string> _reportedErrors = [];
    private readonly ServiceProvider _provider;

    public StartupServiceTests()
    {
        _constants.Setup(c => c.StartupDelay).Returns(TimeSpan.Zero);
        _constants.Setup(c => c.StartupRetryInterval).Returns(TimeSpan.FromMilliseconds(1));
        _constants.Setup(c => c.TokenRefreshIntervalSeconds).Returns(59);
        _constants.Setup(c => c.ChargingDetailsAddTriggerEveryXSeconds).Returns(11);
        _constants.Setup(c => c.SpotPriceRefreshIntervalHours).Returns(1);
        _constants.Setup(c => c.FleetTelemetryReconfigurationBufferHours).Returns(3);
        _constants.Setup(c => c.WeatherDateRefreshIntervallHours).Returns(3);
        _constants.Setup(c => c.MeterValueDatabaseSaveIntervalMinutes).Returns(6);
        _constants.Setup(c => c.HomeBatteryMinSocRefreshIntervalMinutes).Returns(8);
        _constants.Setup(c => c.HomeBatteryModeJobIntervalSeconds).Returns(15);
        _constants.Setup(c => c.RefreshableValuesRefreshIntervalSeconds).Returns(1);
        _constants.Setup(c => c.ManualCarMinutesUntilForgetSoc).Returns(10);
        _configurationWrapper.Setup(c => c.ChargingValueJobUpdateIntervall()).Returns(TimeSpan.FromSeconds(30));
        _configurationWrapper.Setup(c => c.PvValueJobUpdateIntervall()).Returns(TimeSpan.FromSeconds(2));
        _configurationWrapper.Setup(c => c.BleDataRefreshIntervalSeconds()).Returns(20);
        _configurationWrapper.Setup(c => c.CarRefreshAfterCommandSeconds()).Returns(13);
        var dateTimeProvider = new Mock<IDateTimeProvider>();
        dateTimeProvider.Setup(d => d.DateTimeOffSetNow()).Returns(_now);
        dateTimeProvider.Setup(d => d.DateTimeOffSetUtcNow()).Returns(_now);
        _errorHandlingService
            .Setup(e => e.HandleError(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), _issueKeys.CrashedOnStartup, null, It.IsAny<string?>()))
            .Callback((string _, string _, string _, string message, string _, string? _, string? _) => _reportedErrors.Add(message))
            .Returns(Task.CompletedTask);
        _telegramService.Setup(t => t.SendMessage(It.IsAny<string>())).ReturnsAsync(HttpStatusCode.OK);

        _provider = new ServiceCollection()
            .AddLogging()
            .AddJobScheduler()
            .AddSingleton<ISettings>(_settings)
            .AddSingleton(_issueKeys)
            .AddSingleton(_configurationWrapper.Object)
            .AddSingleton(_constants.Object)
            .AddSingleton(dateTimeProvider.Object)
            .AddSingleton<IHostApplicationLifetime>(_lifetime)
            .AddSingleton<JobManager>()
            .AddSingleton<IStartupService, StartupService>()
            .AddScoped(_ => _routine.Object)
            .AddScoped(_ => _errorHandlingService.Object)
            .AddScoped(_ => _telegramService.Object)
            .AddScoped(_ => _coreService.Object)
            .BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.GetRequiredService<JobManager>().StopJobs();
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task FirstAttemptSucceeds_StartsJobsWithoutReportingAnError()
    {
        var wasUiBlocked = false;
        _routine.Setup(r => r.PrepareApplication())
            .Callback(() => wasUiBlocked = !_settings.IsStartupCompleted)
            .Returns(Task.CompletedTask);

        await Run();

        Assert.True(wasUiBlocked);
        await AssertRunning();
        Assert.Empty(_reportedErrors);
        _routine.Verify(r => r.PrepareApplication(), Times.Once);
        _telegramService.Verify(t => t.SendMessage(It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task AttemptsFail_RetriesUntilSuccessfulAndRestoresOnlyOnce()
    {
        var attempts = 0;
        var blockedUiCount = 0;
        _routine.Setup(r => r.PrepareApplication()).Returns(() =>
        {
            blockedUiCount += _settings.IsStartupCompleted ? 0 : 1;
            //HttpClient timeouts are cancellations as well, they must not end the startup
            return ++attempts < 4 ? Task.FromException(new TaskCanceledException("backend timeout")) : Task.CompletedTask;
        });

        await Run();

        Assert.Equal(4, attempts);
        Assert.Equal(4, blockedUiCount);
        await AssertRunning();
        _routine.Verify(r => r.RestorePendingBackup(), Times.Once);
        Assert.Equal(3, _reportedErrors.Count);
        _errorHandlingService.Verify(e => e.SendTelegramMessages(), Times.Exactly(3));
        _errorHandlingService.Verify(e => e.HandleErrorResolved(_issueKeys.CrashedOnStartup, null), Times.Once);
        _telegramService.Verify(t => t.SendMessage(It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task AttemptFails_OpensUiWithErrorAndNextAttemptWhileJobsDoNotRun()
    {
        _constants.Setup(c => c.StartupRetryInterval).Returns(TimeSpan.FromMinutes(10));
        _routine.Setup(r => r.PrepareApplication()).ThrowsAsync(new InvalidOperationException("broken"));

        var run = Run();
        await WaitUntil(() => _settings.IsStartupCompleted);

        Assert.False(run.IsCompleted);
        Assert.True(_settings.CrashedOnStartup);
        Assert.Equal("Next attempt at 2026-12-15 01:38. Exception Message: broken", Assert.Single(_reportedErrors));
        //Saving the configuration between two attempts must not start the jobs
        await _provider.GetRequiredService<JobManager>().StartJobs();
        Assert.NotEqual(SchedulerStatus.Running, (await GetScheduler()).Status);

        _lifetime.StopApplication();
        await run.WaitAsync(TestTimeout, TestContext.Current.CancellationToken);
        _routine.Verify(r => r.PrepareApplication(), Times.Once);
    }

    [Fact]
    public async Task StartingJobsFails_NextAttemptStartsThem()
    {
        //Called after the scheduler was created
        _configurationWrapper.SetupSequence(c => c.ShouldUseFakeSolarValues())
            .Throws(new InvalidOperationException("can not schedule"))
            .Returns(false);

        await Run();

        await AssertRunning();
        Assert.Single(_reportedErrors);
        _routine.Verify(r => r.PrepareApplication(), Times.Exactly(2));
    }

    [Fact]
    public async Task ReportingTheErrorFails_StillRetries()
    {
        _routine.SetupSequence(r => r.PrepareApplication())
            .ThrowsAsync(new IOException("database is damaged"))
            .Returns(Task.CompletedTask);
        _errorHandlingService
            .Setup(e => e.HandleError(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .ThrowsAsync(new IOException("database is damaged"));

        await Run();

        await AssertRunning();
    }

    [Fact]
    public async Task RestoreFails_DoesNotRetry()
    {
        _routine.Setup(r => r.RestorePendingBackup()).ThrowsAsync(new IOException("broken zip"));

        await Run();

        _routine.Verify(r => r.PrepareApplication(), Times.Never);
        Assert.True(_settings.CrashedOnStartup);
        Assert.True(_settings.IsStartupCompleted);
        Assert.Contains("Restart Solar4Car", Assert.Single(_reportedErrors));
    }

    [Fact]
    public async Task BackupUploadedAfterFailedAttempt_StopsRetrying()
    {
        _routine.Setup(r => r.PrepareApplication()).ThrowsAsync(new InvalidOperationException("broken"));
        _errorHandlingService.Setup(e => e.SendTelegramMessages())
            .Callback(() => _settings.RestartNeeded = true)
            .Returns(Task.CompletedTask);

        await Run();

        _routine.Verify(r => r.PrepareApplication(), Times.Once);
        Assert.Equal(2, _reportedErrors.Count);
        Assert.Contains("uploaded backup", _reportedErrors.Last());
    }

    [Fact]
    public async Task TelegramMessageAfterStartupFails_JobsKeepRunning()
    {
        _telegramService.Setup(t => t.SendMessage(It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("no telegram"));

        await Run();

        await AssertRunning();
    }

    [Fact]
    public async Task ApplicationStopped_StopsAllServicesOnceEvenAfterSeveralAttempts()
    {
        _routine.SetupSequence(r => r.PrepareApplication())
            .ThrowsAsync(new InvalidOperationException("broken"))
            .ThrowsAsync(new InvalidOperationException("broken"))
            .Returns(Task.CompletedTask);
        await Run();

        _lifetime.NotifyStopped();

        _coreService.Verify(c => c.KillAllServices(), Times.Once);
    }

    private Task Run() => _provider.GetRequiredService<IStartupService>().RunUntilSuccessful()
        .WaitAsync(TestTimeout, TestContext.Current.CancellationToken);

    private async Task AssertRunning()
    {
        Assert.Equal(SchedulerStatus.Running, (await GetScheduler()).Status);
        Assert.True(_settings.IsStartupCompleted);
        Assert.False(_settings.CrashedOnStartup);
        Assert.Null(_settings.StartupCrashMessage);
        Assert.Equal(_now, _settings.StartupTime);
    }

    private async Task<IScheduler> GetScheduler() =>
        await _provider.GetRequiredKeyedService<ISchedulerFactory>(JobManager.SchedulerName).GetScheduler();

    private static async Task WaitUntil(Func<bool> condition)
    {
        var end = DateTime.UtcNow + TestTimeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "Condition was not reached in time.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    private sealed class FakeApplicationLifetime : IHostApplicationLifetime
    {
        private readonly CancellationTokenSource _stopping = new();
        private readonly CancellationTokenSource _stopped = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => _stopped.Token;
        public void StopApplication() => _stopping.Cancel();
        public void NotifyStopped() => _stopped.Cancel();
    }
}
