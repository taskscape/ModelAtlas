namespace ModelAtlas.Core;

internal static class Reliability
{
    // Cap infrastructure retries and add jitter so recovering dependencies are not hit in lockstep.
    internal static TimeSpan Backoff(int failures) => TimeSpan.FromSeconds(
        Math.Min(300, Math.Pow(2, Math.Min(failures, 9))) + Random.Shared.NextDouble());

    internal static bool StorageFailure(Exception error) => error is IOException or UnauthorizedAccessException;

    // Interactive callers keep their circuit and editor state; mutations are never retried automatically.
    internal static string EditorError(Exception error, ILogger logger)
    {
        logger.LogWarning(error, "Workspace storage operation failed");
        return "Storage is temporarily unavailable. Your change was not confirmed. Refresh the view before retrying.";
    }
}
