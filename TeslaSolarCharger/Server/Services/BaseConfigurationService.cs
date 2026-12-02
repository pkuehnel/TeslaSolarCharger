using Microsoft.Data.Sqlite;
using System.IO.Compression;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Scheduling;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Resources.Contracts;
using TeslaSolarCharger.Server.SignalR.Notifiers.Contracts;
using TeslaSolarCharger.Shared.SignalRClients;

namespace TeslaSolarCharger.Server.Services;

public class BaseConfigurationService(
    ILogger<BaseConfigurationService> logger,
    IConfigurationWrapper configurationWrapper,
    JobManager jobManager,
    ITeslaMateMqttService teslaMateMqttService,
    ISettings settings,
    IDbConnectionStringHelper dbConnectionStringHelper,
    IConstants constants,
    IDateTimeProvider dateTimeProvider,
    IAppStateNotifier appStateNotifier,
    IFileLogLevelService fileLogLevelService)
    : IBaseConfigurationService
{
    public async Task UpdateBaseConfigurationAsync(DtoBaseConfiguration baseConfiguration)
    {
        logger.LogTrace("{method}({@baseConfiguration})", nameof(UpdateBaseConfigurationAsync), baseConfiguration);
        var restartNeeded = await jobManager.StopJobs().ConfigureAwait(false);
        await teslaMateMqttService.DisconnectClient("configuration change").ConfigureAwait(false);
        //The configuration may come from the client, whose copy of the persisted file log level can be stale.
        fileLogLevelService.SetPersistedFileLogLevel(baseConfiguration);
        await configurationWrapper.UpdateBaseConfigurationAsync(baseConfiguration).ConfigureAwait(false);
        if (!configurationWrapper.GetVehicleDataFromTesla())
        {
            await teslaMateMqttService.ConnectClientIfNotConnected().ConfigureAwait(false);
        }

        if (restartNeeded)
        {
            await jobManager.StartJobs().ConfigureAwait(false);
        }
        var changes = new StateUpdateDto()
        {
            DataType = DataTypeConstants.DynamicHomeBatteryMinSocChangeTrigger,
            Timestamp = dateTimeProvider.DateTimeOffSetUtcNow(),
        };
        await appStateNotifier.NotifyStateUpdateAsync(changes).ConfigureAwait(false);
    }

    public async Task UpdateMaxCombinedCurrent(int? maxCombinedCurrent)
    {
        var baseConfiguration = await configurationWrapper.GetBaseConfigurationAsync().ConfigureAwait(false);
        baseConfiguration.MaxCombinedCurrent = maxCombinedCurrent;
        await configurationWrapper.UpdateBaseConfigurationAsync(baseConfiguration).ConfigureAwait(false);
    }

    public async Task UpdatePowerBuffer(int powerBuffer)
    {
        var config = await configurationWrapper.GetBaseConfigurationAsync();
        config.PowerBuffer = powerBuffer;
        await configurationWrapper.UpdateBaseConfigurationAsync(config);
    }

    public async Task<(Stream stream, string fileName)> DownloadBackupStream(string? backupZipDestinationDirectory)
    {
        logger.LogTrace("{method}({backupZipDestinationDirectory})", nameof(DownloadBackupStream), backupZipDestinationDirectory);
        var destinationArchiveFileName = await CreateLocalBackupZipFile(string.Empty, backupZipDestinationDirectory, true).ConfigureAwait(false);

        var stream = new FileStream(destinationArchiveFileName, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, useAsync: true);
        logger.LogTrace("Starting filestream");
        return (stream, $"TSCBackup_{dateTimeProvider.DateTimeOffSetUtcNow().ToLocalTime().ToString("yy-MM-dd-HH-mm-ss")}.zip");
    }

    public async Task<string> CreateLocalBackupZipFile(string backupFileNamePrefix, string? backupZipDestinationDirectory, bool clearBackupDirectoryBeforeBackup)
    {
        logger.LogTrace("{method}({backupFileNamePrefix}, {backupZipDestinationDirectory}, {clearBackupDirectoryBeforeBackup})",
            nameof(CreateLocalBackupZipFile), backupFileNamePrefix, backupZipDestinationDirectory, clearBackupDirectoryBeforeBackup);
        var restartNeeded = false;
        try
        {
            restartNeeded = await jobManager.StopJobs().ConfigureAwait(false);
            var backupCopyDestinationDirectory = configurationWrapper.BackupCopyDestinationDirectory();
            CreateDirectory(backupCopyDestinationDirectory);

            logger.LogTrace("Starting SQLite backup.");
            //Backup Sqlite database
            using (var source = new SqliteConnection(dbConnectionStringHelper.GetTeslaSolarChargerDbPath()))
            using (var destination = new SqliteConnection(string.Format($"Data Source={Path.Combine(backupCopyDestinationDirectory, configurationWrapper.GetSqliteFileNameWithoutPath())};Pooling=False")))
            {
                source.Open();
                destination.Open();
                source.BackupDatabase(destination, "main", "main");
            }
            logger.LogTrace("SQLite backup completed successfully.");
            //Backup config files
            var baseConfigFileFullName = configurationWrapper.BaseConfigFileFullName();
            File.Copy(baseConfigFileFullName, Path.Combine(backupCopyDestinationDirectory, Path.GetFileName(baseConfigFileFullName)), true);
            logger.LogTrace("Base configuration file copied to backup directory: {fileName}", baseConfigFileFullName);

            var backupFileName = backupFileNamePrefix + constants.BackupZipBaseFileName ;
            var backupZipDirectory = backupZipDestinationDirectory ?? configurationWrapper.BackupZipDirectory();
            if (Directory.Exists(backupZipDirectory) && clearBackupDirectoryBeforeBackup)
            {
                Directory.Delete(backupZipDirectory, true);
            }
            Directory.CreateDirectory(backupZipDirectory);
            var destinationArchiveFileName = Path.Combine(backupZipDirectory, backupFileName);
            logger.LogTrace("Creating backup zip file: {destinationArchiveFileName}", destinationArchiveFileName);
            await ZipFile.CreateFromDirectoryAsync(backupCopyDestinationDirectory, destinationArchiveFileName);
            logger.LogTrace("Backup zip file created successfully: {destinationArchiveFileName}", destinationArchiveFileName);
            return destinationArchiveFileName;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't create backup zip file");
            throw;
        }
        finally
        {
            if (restartNeeded)
            {
                await jobManager.StartJobs().ConfigureAwait(false);
            }
        }
    }


    public async Task RestoreBackup(IFormFile file, string fileName, int chunkNumber, int totalChunks)
    {
        logger.LogTrace("{method}({file}, {chunkNumber}, {totalChunks})", nameof(RestoreBackup), file.FileName, chunkNumber, totalChunks);

        try
        {
            var pendingRestoreDirectory = configurationWrapper.PendingRestoreDirectory();
            if (chunkNumber == 1)
            {
                CreateDirectory(pendingRestoreDirectory);
            }
            else if (!Directory.Exists(pendingRestoreDirectory))
            {
                Directory.CreateDirectory(pendingRestoreDirectory);
            }

            var tempFilePath = Path.Combine(pendingRestoreDirectory, $"{Path.GetFileName(fileName)}.part");

            var fs = new FileStream(tempFilePath, FileMode.Append, FileAccess.Write);
            await using (fs.ConfigureAwait(false))
            {
                await file.CopyToAsync(fs).ConfigureAwait(false);
            }

            if (chunkNumber == totalChunks)
            {
                var pendingRestoreFileName = $"pending-restore-{dateTimeProvider.DateTimeOffSetUtcNow().ToLocalTime():yyyy-MM-dd-HH-mm-ss}.zip";
                var pendingRestoreFilePath = Path.Combine(pendingRestoreDirectory, pendingRestoreFileName);
                if (File.Exists(pendingRestoreFilePath))
                {
                    File.Delete(pendingRestoreFilePath);
                }
                File.Move(tempFilePath, pendingRestoreFilePath);
                settings.RestartNeeded = true;
                logger.LogInformation("Backup file saved for restore after container restart: {filePath}", pendingRestoreFilePath);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't save backup file for restore");
            throw;
        }
    }

    public bool ProcessPendingRestore()
    {
        logger.LogTrace("{method}()", nameof(ProcessPendingRestore));
        var pendingRestorePath = configurationWrapper.PendingRestoreDirectory();
        if (!Directory.Exists(pendingRestorePath))
        {
            logger.LogInformation("No pending restore found at: {pendingRestorePath}", pendingRestorePath);
            return false;
        }
        var files = Directory.GetFiles(pendingRestorePath, "*.zip");
        if (files.Length == 0)
        {
            logger.LogInformation("No pending restore files found in: {pendingRestorePath}", pendingRestorePath);
            try
            {
                foreach (var file in Directory.GetFiles(pendingRestorePath))
                {
                    File.Delete(file);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Couldn't clean up pending restore directory: {pendingRestorePath}", pendingRestorePath);
            }
            return false;
        }

        if (files.Length > 1)
        {
            logger.LogWarning("Multiple pending restore files found in: {pendingRestorePath}. Delete all files", pendingRestorePath);
            foreach (var file in files)
            {
                File.Delete(file);
            }
            return false;
        }

        var fileToRestore = files.Single();
        logger.LogInformation("Processing pending restore from: {filePath}", fileToRestore);

        try
        {
            var restoreTempDirectory = configurationWrapper.RestoreTempDirectory();
            CreateDirectory(restoreTempDirectory);

            var extractedFilesDirectory = Path.Combine(restoreTempDirectory, "RestoredFiles");
            CreateDirectory(extractedFilesDirectory);

            // Extract the pending restore file
            ZipFile.ExtractToDirectory(fileToRestore, extractedFilesDirectory);

            // Delete existing config files
            var configFileDirectoryPath = configurationWrapper.ConfigFileDirectory();
            var directoryInfo = new DirectoryInfo(configFileDirectoryPath);
            foreach (var fileInfo in directoryInfo.GetFiles())
            {
                fileInfo.Delete();
            }

            // Copy restored files
            CopyFiles(extractedFilesDirectory, configFileDirectoryPath);
            configurationWrapper.InvalidateBaseConfigurationCache();

            // Clean up pending restore file
            File.Delete(fileToRestore);

            logger.LogInformation("Pending restore completed successfully");
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to process pending restore");
            throw;
        }
    }

    public bool HomeBatteryValuesAvailable()
    {
        logger.LogTrace("{method}()", nameof(HomeBatteryValuesAvailable));
        return settings.HomeBatteryPower != default && settings.HomeBatterySoc != default;
    }

    public DtoDynamicMinSocSettings GetDynamicMinSocSettings()
    {
        var minSocSettings = new DtoDynamicMinSocSettings
        {
            DynamicHomeBatteryMinSoc = configurationWrapper.DynamicHomeBatteryMinSoc(),
            HomeBatteryMinSoc = configurationWrapper.HomeBatteryMinSoc(),
            HomeBatteryMinDynamicMinSoc = configurationWrapper.HomeBatteryMinDynamicMinSoc(),
            HomeBatteryMaxDynamicMinSoc = configurationWrapper.HomeBatteryMaxDynamicMinSoc(),
        };
        return minSocSettings;
    }

    public List<DtoBackupFileInformation> GetAutoBackupFileInformations()
    {
        var backupZipDirectory = configurationWrapper.AutoBackupsZipDirectory();
        var backupFiles = Directory.GetFiles(backupZipDirectory, "*.zip");
        var backupFileInformations = new List<DtoBackupFileInformation>();
        foreach (var backupFile in backupFiles)
        {
            var fileInfo = new FileInfo(backupFile);
            backupFileInformations.Add(new DtoBackupFileInformation
            {
                FileName = fileInfo.Name,
                CreationDate = fileInfo.CreationTime,
            });
        }
        return backupFileInformations.OrderByDescending(f => f.CreationDate).ToList();
    }

    public async Task<byte[]> DownloadAutoBackup(string fileName)
    {
        var directory = configurationWrapper.AutoBackupsZipDirectory();
        var path = Path.Combine(directory, Path.GetFileName(fileName));
        var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        return bytes;
    }

    private static void CreateDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }

        Directory.CreateDirectory(path);
    }

    private void CopyFiles(string sourceDir, string targetDir)
    {
        // Create the target directory if it doesn't already exist
        Directory.CreateDirectory(targetDir);

        // Get the files in the source directory
        var files = Directory.GetFiles(sourceDir);

        foreach (var file in files)
        {
            // Extract the file name
            var fileName = Path.GetFileName(file);

            // Combine the target directory with the file name
            var targetFilePath = Path.Combine(targetDir, fileName);

            // Copy the file
            File.Copy(file, targetFilePath, true); // true to overwrite if the file already exists
        }
    }

}
