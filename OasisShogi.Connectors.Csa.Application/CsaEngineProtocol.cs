namespace OasisShogi.Connectors.Csa.Application;

using GameOasis.Shared.EngineSelector;

public sealed record CsaEngineCandidate(string EntryId, string? EngineId, EngineLaunchConfiguration Launch);

public static class CsaEngineProtocol
{
    public const string Id = "usi";

    public static Task<EngineProtocolCheckResult> CheckAsync(EngineLaunchConfiguration engine, CancellationToken cancellation) =>
        engine.Executable == "random"
            ? Task.FromResult(new EngineProtocolCheckResult(true, ""))
            : EngineProtocolCheck.RunAsync(engine, "usi", line => line == "usiok", TimeSpan.FromMinutes(2), cancellation);
}
