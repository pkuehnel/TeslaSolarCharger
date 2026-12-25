namespace TeslaSolarCharger.Server.Services.Contracts;

public interface IStartupService
{
    /// <summary>
    /// Starts the application and repeats a failed startup until it succeeds. Never throws.
    /// </summary>
    Task RunUntilSuccessful();
}
