using System.Text.Json;
using GameOasis.Shared.GameRecords;
using GameOasis.Shared.LocalApplications;

const string localRecordReport = "reports/oasisshogi-local/record-folders.json";
static bool ReportLocalFolders(string name, OasisShogi.LocalMatch.LocalMatchSettings settings) =>
    RecordFolderReportWriter.TryPublish(name, [("default", "ローカル対局", LocalUsiMatch.RecordRoot(settings))]);

try
{
    if(args is ["--human-ui-smoke",var humanScreenshots])
    {
        const string sfen="k8/9/4P4/9/9/9/9/9/4K4 b R 1";
        var position=OasisShogi.Rules.Position.FromCommand(["sfen",..sfen.Split(' ')]);
        var input=new OasisShogi.LocalMatch.HumanMoveSession();using var stop=new CancellationTokenSource();
        var waiting=input.ReadAsync(new(true,0,position.LegalMoves().Select(m=>m.ToUsi()).ToArray()),stop.Token);
        using var game=new ShogiBoardGame(BoardRecord.Create(sfen,[]) with{BlackPlayer=new("人間（操作確認）",600,600),WhitePlayer=new("相手（操作確認）",600,600)},humanMoves:input){HumanSmokeDirectory=humanScreenshots};
        try{game.Run();}finally{stop.Cancel();try{waiting.GetAwaiter().GetResult();}catch(OperationCanceledException){}}
        return 0;
    }
    if(args is ["--register-with-game-oasis"] || args is ["--register-with-game-oasis","--data-directory",_])
    {
        var root=args.Length==3?Path.GetFullPath(args[2]):Environment.GetEnvironmentVariable("GAMEOASIS_DATA_DIRECTORY")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KifuwarabeGo2026");
        var catalog=new GameOasis.Shared.LocalApplications.LocalApplicationCatalog(Path.Combine(root,"local-applications.local.json"));
        var entry=catalog.Register(Path.Combine(AppContext.BaseDirectory,"local-app.json"));
        Console.WriteLine($"Registered {entry.Title}: {catalog.StoragePath}");return 0;
    }
    if (args is [EngineProtocolServiceRequest.Command, var protocolRequest])
        return LocalApplicationEngineProtocolService.RunAsync(protocolRequest, LeagueEngineProtocol.Id, LeagueEngineProtocol.CheckAsync).GetAwaiter().GetResult();

    if (args is [GameOasis.Shared.LocalApplications.LeagueGameRequest.Command, var leagueJob])
        return GameOasis.Shared.LocalApplications.LocalLeague.RunMatch(leagueJob, LeagueMatchService.Play).GetAwaiter().GetResult();

    if (args is ["--report-record-folders"])
        return ReportLocalFolders(localRecordReport, new()) ? 0 : 1;

    IReadOnlyList<OasisShogi.LocalMatch.LocalEngine>? lobbyEngines=null;
    string? lobbySmoke=null;
    if(args is ["--game-oasis-launch",_,"--ui-smoke",var smokePath])lobbySmoke=smokePath;
    if(args.Length is 2 or 4 && args[0]=="--game-oasis-launch")
    {
        if(args.Length==4 && lobbySmoke is null)throw new FormatException("Invalid lobby launch options.");
        var lobbyRequest=args[1];
        lobbyEngines=OasisShogi.LocalMatch.LocalApplicationPlayers.FromRequest(GameOasis.Shared.LocalApplications.LocalApplicationRequest.Read(lobbyRequest));
        // The request is a private, one-shot projection; retain only the data needed by this process.
        File.Delete(lobbyRequest);args=["--local-match"];
        if(lobbySmoke is not null)
        {
            using var setup=new ShogiLocalMatchSetupGame(new(),Path.Combine(lobbySmoke,"rules.local.json"),lobbySmoke,lobbyEngines);setup.Run();return 0;
        }
    }
    if(args is ["--local-ui-smoke",var screenshots])
    {
        using var setup=new ShogiLocalMatchSetupGame(new(),Path.Combine(screenshots,"rules.local.json"),screenshots);setup.Run();return 0;
    }
    if (args.Length > 0 && args[0] == "--local-match")
    {
        var options=args.Skip(1).ToList();var headless=options.Remove("--headless");
        string? config=null;
        if(options.Count==2 && options[0]=="--config")config=options[1];
        else if(options.Count!=0)throw new FormatException("Expected --local-match [--config <JSON>] [--headless].");
        var settings=config is null?new OasisShogi.LocalMatch.LocalMatchSettings():OasisShogi.LocalMatch.LocalMatchSettings.Load(config);
        ReportLocalFolders(localRecordReport, settings);
        if(headless)
        {
            using var stop=new CancellationTokenSource();
            ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;stop.Cancel();};Console.CancelKeyPress+=cancel;
            try {return LocalUsiMatch.Run(settings,cancellation:stop.Token).GetAwaiter().GetResult().Result?.Code=="error"?1:0;}
            finally{Console.CancelKeyPress-=cancel;}
        }
        while(true)
        {
            using(var setup=new ShogiLocalMatchSetupGame(settings,registeredEngines:lobbyEngines)){setup.Run();if(setup.Accepted is null)break;settings=setup.Accepted;}
            using var stop=new CancellationTokenSource();
            var humanMoves=settings.Black.IsHuman||settings.White.IsHuman?new OasisShogi.LocalMatch.HumanMoveSession():null;
            using var match=new ShogiBoardGame(BoardRecord.Create(null,[]) with{BlackPlayer=new(settings.BlackDisplayName),WhitePlayer=new(settings.WhiteDisplayName)},humanMoves:humanMoves);
            var matchSettings = settings;
            if (lobbyEngines is not null)
            {
                const string roomId = "local-app:io.github.muzudho.oasisshogi.local-match";
                var storage = GameRecordStorage.Read(roomId, "Shogi");
                if (storage.TryUsePrimary(out var primary)) matchSettings = settings with { RecordDirectory = primary };
                GameRecordStorage.ReportUsedDirectory(roomId, LocalUsiMatch.RecordRoot(matchSettings));
            }
            var task=Task.Run(()=>LocalUsiMatch.Run(matchSettings,match.ShowRecord,stop.Token,humanMove:humanMoves is null?null:humanMoves.ReadAsync));
            try{match.Run();}finally{stop.Cancel();task.GetAwaiter().GetResult();}
        }
        return 0;
    }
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
