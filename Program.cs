using System.Text.Json;

try
{
    if (args is ["--csa-init", var localConfig])
    {
        CsaSettings.CreateLocal(localConfig);
        return 0;
    }
    if (args is ["--csa-check", var checkConfig])
    {
        CsaConnection.Probe(CsaSettings.Load(checkConfig)).GetAwaiter().GetResult();
        return 0;
    }
    if (args is ["--csa-play", var playConfig])
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, input) => { input.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            var completed = CsaRemoteMatch.Run(CsaSettings.Load(playConfig), cancellation: cancellation.Token).GetAwaiter().GetResult();
            return completed.Result?.Code == "error" ? 1 : 0;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }
    if (args is ["--random-usi"])
    {
        UsiMatch.RandomEngine();
        return 0;
    }
    if (args is ["--engine-match", var blackEngine, var whiteEngine, .. var matchOptions])
    {
        if (matchOptions.Length > 1 || matchOptions.Length == 1 && matchOptions[0] != "--headless")
            throw new FormatException("Expected --engine-match <black executable|random> <white executable|random> [--headless].");
        if (matchOptions.Length == 1)
        {
            var completed = UsiMatch.Run(blackEngine, whiteEngine).GetAwaiter().GetResult();
            return completed.Result?.Code == "error" ? 1 : 0;
        }
        using var cancellation = new CancellationTokenSource();
        using var matchGame = new ShogiBoardGame(BoardRecord.Create(null, []) with
        {
            BlackPlayer = new("先手エンジン（起動待ち）"), WhitePlayer = new("後手エンジン（起動待ち）"),
        });
        var task = Task.Run(() => UsiMatch.Run(blackEngine, whiteEngine, matchGame.ShowRecord,
            cancellation.Token, moveDelayMilliseconds: 150));
        try { matchGame.Run(); }
        finally
        {
            cancellation.Cancel();
            try { task.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
        }
        return 0;
    }
    string? blackName = null, whiteName = null;
    GameResult? result = null;
    while (args.Length > 0 && args[0] is "--players" or "--result")
    {
        if (args is ["--players", var blackHandle, var whiteHandle, .. var rest])
        {
            blackName = blackHandle;
            whiteName = whiteHandle;
            args = rest;
        }
        else if (args is ["--result", var code, .. var remaining])
        {
            result = GameResult.Parse(code);
            args = remaining;
        }
        else throw new FormatException("Expected --players <black> <white> or --result <code>.");
    }
    BoardRecord record;
    if (args is ["--launch-request", var path, ..])
    {
        if (args.Length > 3 || args.Length == 3 && args[2] != "--contract-smoke")
            throw new FormatException("Expected --launch-request <file> [--contract-smoke].");
        var request = ReviewLaunch.Read(path);
        record = request.Record;
        if (result is not null) record = record with { Result = result };
        if (blackName is not null) record = record with
        {
            BlackPlayer = record.BlackPlayer with { Name = blackName },
            WhitePlayer = record.WhitePlayer with { Name = whiteName! },
        };
        void Ready()
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ready = true, requestId = request.RequestId, roomTypeId = "review", boardSize = 9
            }));
            Console.Out.Flush();
        }
        if (args.Length == 3) Ready();
        else
        {
            using var game = new ShogiBoardGame(record, Ready);
            game.Run();
        }
    }
    else
    {
        record = args switch
        {
            [] => BoardRecord.Create(null, []),
            ["--demo"] => BoardRecord.Create(null, ["7g7f", "3c3d", "2g2f", "8c8d", "2f2e", "8d8e"]),
            ["--sfen", var sfen] => BoardRecord.Create(sfen, []),
            ["--moves", .. var moves] => BoardRecord.Create(null, moves),
            _ => throw new FormatException("Expected --demo, --sfen <sfen>, --moves <moves>, or --launch-request <file>."),
        };
        if (blackName is not null) record = record with
        {
            BlackPlayer = record.BlackPlayer with { Name = blackName },
            WhitePlayer = record.WhitePlayer with { Name = whiteName! },
        };
        if (result is not null) record = record with { Result = result };
        using var game = new ShogiBoardGame(record);
        game.Run();
    }
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or JsonException or
    System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

internal sealed record ReviewLaunch(string RequestId, BoardRecord Record)
{
    private const string ShogiGame = "io.github.muzudho.kifuwarabego2026.games.shogi";

    public static ReviewLaunch Read(string path)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<LaunchRequest>(File.ReadAllText(path), json);
        if (request is not { Version: 1, RoomTypeId: "review", GameId: ShogiGame } ||
            string.IsNullOrWhiteSpace(request.RequestId) ||
            request.PlaySpaceTypeId?.Value != ShogiGame || request.InitialPosition is not null ||
            request.Configuration is not { MediaType: "application/json", SchemaId: ShogiGame + ".review-configuration.v1", Content: not null })
            throw new FormatException("Unsupported Game Oasis Shogi review request.");
        var config = JsonSerializer.Deserialize<Configuration>(request.Configuration.Content, json);
        if (config is not { Version: 1 }) throw new FormatException("Expected review configuration version 1.");
        return new(request.RequestId, BoardRecord.Create(config.Sfen, config.Moves ?? []) with
        {
            BlackPlayer = config.BlackPlayer ?? new("先手プレイヤー"),
            WhitePlayer = config.WhitePlayer ?? new("後手プレイヤー"),
            Result = GameResult.Parse(config.Result),
        });
    }

    private sealed record LaunchRequest(int Version, string? RequestId, string? RoomTypeId, string? GameId,
        Identifier? PlaySpaceTypeId, Document? Configuration, Document? InitialPosition);
    private sealed record Identifier(string? Value);
    private sealed record Document(string? MediaType, string? SchemaId, string? Content);
    private sealed record Configuration(int Version, string? Sfen, string[]? Moves,
        PlayerDisplay? BlackPlayer, PlayerDisplay? WhitePlayer, string? Result);
}
