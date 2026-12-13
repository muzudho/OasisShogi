using GameOasis.Shared.LocalApplications;
using OasisShogi.LocalMatch;

internal static class LeagueMatchService
{
    public static async Task<LeagueGameResult> Play(LeagueGameRequest request, CancellationToken stop)
    {
        static LocalEngine Engine(LeaguePlayer player) =>
            new(player.Name, player.Executable, player.Arguments, player.WorkingDirectory, player.Options, ["USI"]);

        string? folder = null;
        BoardRecord record;
        try
        {
            record = await LocalUsiMatch.Run(new LocalMatchSettings
            {
                Black = Engine(request.First),
                White = Engine(request.Second),
                RecordDirectory = request.RecordDirectory,
            }, cancellation: stop, saved: directory => folder = directory, leagueRecordDirectory: request.RecordDirectory);
        }
        catch (LocalUsiMatch.RecordStorageException error)
        {
            return new(null, null, error.Message, FileOperationFailed: true);
        }
        var result = record.Result?.Code switch
        {
            "black-win" or "white-time-loss" or "white-illegal-loss" => LeagueOutcome.FirstWin,
            "white-win" or "black-time-loss" or "black-illegal-loss" => LeagueOutcome.SecondWin,
            "repetition" or "move-limit" => LeagueOutcome.Draw,
            _ => (LeagueOutcome?)null,
        };
        return new(result, folder is null ? null : Path.Combine(folder, "record.json"),
            result is null ? record.Result?.Caption : null);
    }
}
