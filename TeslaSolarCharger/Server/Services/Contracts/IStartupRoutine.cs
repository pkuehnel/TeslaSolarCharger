namespace TeslaSolarCharger.Server.Services.Contracts;

/// <summary>
/// The steps that need to be done before the jobs can be started.
/// </summary>
public interface IStartupRoutine
{
    /// <summary>
    /// Replaces the configuration files including the database, so it must only run once, before anything else uses them.
    /// </summary>
    Task RestorePendingBackup();

    /// <summary>
    /// Migrates the database and loads everything the jobs need. Can be repeated after it failed at any point.
    /// </summary>
    Task PrepareApplication();
}
