using GameOasis.Shared.EngineSelector;

internal static class LeagueEngineProtocol
{
    internal const string Id = "usi";

    internal static Task<EngineProtocolCheckResult> CheckAsync(EngineLaunchConfiguration launch, TimeSpan? maximumWait, CancellationToken cancellation)
    {
        if (launch.Executable == "random") return Task.FromResult(new EngineProtocolCheckResult(true, ""));
        return EngineProtocolCheck.RunAsync(launch, "usi", line => line == "usiok",
            Limit(TimeSpan.FromMinutes(2), maximumWait), cancellation);
    }

    private static TimeSpan Limit(TimeSpan timeout, TimeSpan? maximumWait) =>
        maximumWait is { } wait && wait < timeout ? wait : timeout;

}