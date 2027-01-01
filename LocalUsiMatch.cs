using System.Diagnostics;
using System.Text.Json;
using OasisShogi.LocalMatch;
using OasisShogi.Rules;

internal static class LocalUsiMatch
{
    internal static string RecordRoot(LocalMatchSettings settings) => settings.RecordDirectory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OasisShogi", "LocalMatch", "Records");

    public static async Task<BoardRecord> Run(LocalMatchSettings settings,Action<BoardRecord>? progress=null,CancellationToken cancellation=default,Action<string>? saved=null,string? leagueRecordDirectory=null,Func<HumanMoveRequest,CancellationToken,Task<string>>? humanMove=null)
    {
        settings.Validate();
        if((settings.Black.IsHuman||settings.White.IsHuman)&&humanMove is null)throw new FormatException("人間の対局には盤の入力画面が必要です。--headless はエンジン同士の対局で使用してください。");
        var started=DateTimeOffset.Now;
        var root = RecordRoot(settings);
        var folder = leagueRecordDirectory ?? Path.Combine(root, started.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        using var transcript = OpenTranscript(folder);
        void Log(string side,string line){lock(transcript)transcript.WriteLine($"{DateTimeOffset.Now:O} {side} {line}");}
        var clock=new LocalMatchClock(settings.Rule);var moves=new List<string>();var decisions=new List<object>();
        var record=BoardRecord.Create(null,[]) with{BlackPlayer=new(settings.BlackDisplayName,settings.Rule.MainTimeSeconds,settings.Rule.MainTimeSeconds),WhitePlayer=new(settings.WhiteDisplayName,settings.Rule.MainTimeSeconds,settings.Rule.MainTimeSeconds)};
        object? engineMetadata=null;string? errorMessage=null;
        void Publish(bool? thinking=null,long elapsed=0)
        {
            double Remaining(bool black)=>Math.Max(0,clock.Remaining(black)-(thinking==black?elapsed:0))/1000d;
            record=record with{BlackPlayer=record.BlackPlayer with{RemainingSeconds=Remaining(true)},WhitePlayer=record.WhitePlayer with{RemainingSeconds=Remaining(false)}};
            progress?.Invoke(record);
        }
        try
        {
            LocalEngine B=settings.Black,W=settings.White;
            await using var black=B.IsHuman?null:new UsiEngine(B.Executable,line=>Log("black",line),B.Arguments,B.WorkingDirectory,B.Options);
            await using var white=W.IsHuman?null:new UsiEngine(W.Executable,line=>Log("white",line),W.Arguments,W.WorkingDirectory,W.Options);
            if(black is not null)await black.Initialize(cancellation);
            if(white is not null)await white.Initialize(cancellation);
            engineMetadata=new{black=new{name=black?.Name??settings.BlackDisplayName,author=black?.Author??"",isHuman=B.IsHuman,options=B.Options},white=new{name=white?.Name??settings.WhiteDisplayName,author=white?.Author??"",isHuman=W.IsHuman,options=W.Options}};
            var position=Position.Start();var keys=new List<string>{Key(record.Frames[^1])};var checks=new List<bool>();Publish();
            while(record.Result is null)
            {
                cancellation.ThrowIfCancellationRequested();var blackTurn=moves.Count%2==0;
                var legal=position.LegalMoves().ToArray();
                if(legal.Length==0){record=record with{Result=new(blackTurn?"white-win":"black-win")};break;}
                if(moves.Count>=settings.Rule.MoveLimit){record=record with{Result=new("move-limit")};break;}
                var engine=blackTurn?black:white;var budget=clock.Budget(blackTurn);var go=clock.GoCommand;
                using var turn=CancellationTokenSource.CreateLinkedTokenSource(cancellation);turn.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1,budget)));
                var watch=Stopwatch.StartNew();string move;
                try
                {
                    var task=engine is null?humanMove!(new HumanMoveRequest(blackTurn,moves.Count,legal.Select(m=>m.ToUsi()).ToArray()),turn.Token)
                        :engine.ThinkPosition("startpos"+(moves.Count==0?"":" moves "+string.Join(' ',moves)),go,turn.Token,TimeSpan.FromMilliseconds(Math.Max(120000,budget+1000)));
                    task=task.WaitAsync(turn.Token);
                    while(!task.IsCompleted)
                    {
                        await Task.WhenAny(task,Task.Delay(100,CancellationToken.None));
                        if(!task.IsCompleted)Publish(blackTurn,watch.ElapsedMilliseconds);
                    }
                    move=await task;
                }
                catch(OperationCanceledException) when(!cancellation.IsCancellationRequested)
                {clock.CompleteMove(blackTurn,budget+1);record=record with{Result=new(blackTurn?"black-time-loss":"white-time-loss")};if(engine is not null)await engine.Send("stop");break;}
                var elapsed=watch.ElapsedMilliseconds;
                if(elapsed>budget){clock.CompleteMove(blackTurn,elapsed);record=record with{Result=new(blackTurn?"black-time-loss":"white-time-loss")};break;}
                decisions.Add(new{ply=moves.Count+1,side=blackTurn?"black":"white",move,elapsedMilliseconds=elapsed,go=engine is null?null:go,isHuman=engine is null,analysis=engine?.LastAnalysis??Array.Empty<UsiAnalysis>()});
                if(engine is null)Log(blackTurn?"black":"white","human "+move);
                if(move=="resign"){clock.CompleteMove(blackTurn,elapsed,false);record=record with{Result=new(blackTurn?"white-win":"black-win")};break;}
                var candidates=legal.Where(m=>m.ToUsi()==move).ToArray();
                if(candidates.Length!=1){clock.CompleteMove(blackTurn,elapsed,false);record=record with{Result=new(blackTurn?"black-illegal-loss":"white-illegal-loss")};break;}
                clock.CompleteMove(blackTurn,elapsed);
                position=position.Apply(candidates[0]);moves.Add(move);checks.Add(position.InCheck(!blackTurn));
                var next=BoardRecord.Create(null,moves);record=next with{BlackPlayer=record.BlackPlayer,WhitePlayer=record.WhitePlayer};
                keys.Add(Key(next.Frames[^1]));
                var repeats=keys.Select((key,index)=>(key,index)).Where(x=>x.key==keys[^1]).Select(x=>x.index).ToArray();
                if(repeats.Length>=4)
                {
                    var from=repeats[^4];var to=moves.Count;
                    bool Perpetual(bool side)=>Enumerable.Range(from,to-from).Where(i=>(i%2==0)==side).All(i=>checks[i]);
                    record=record with{Result=new(Perpetual(true)?"black-illegal-loss":Perpetual(false)?"white-illegal-loss":"repetition")};
                }
                Publish();
            }
            var outcome=record.Result!.Code switch{"black-win" or "white-illegal-loss" or "white-time-loss"=>"win","white-win" or "black-illegal-loss" or "black-time-loss"=>"lose",_=>"draw"};
            if(black is not null)await black.Send("gameover "+outcome);
            if(white is not null)await white.Send("gameover "+(outcome=="win"?"lose":outcome=="lose"?"win":"draw"));
        }
        catch(OperationCanceledException) when(cancellation.IsCancellationRequested){record=record with{Result=new("interrupted")};}
        catch(Exception error) when(error is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {errorMessage=error.Message;Log("match","error: "+errorMessage);record=record with{Result=record.Result??new("error")};}
        Publish();
        var json=new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true};
        var configuration=JsonSerializer.Serialize(new{version=1,moves,blackPlayer=record.BlackPlayer,whitePlayer=record.WhitePlayer,result=record.Result?.Code},json);
        const string game="io.github.muzudho.kifuwarabego2026.games.shogi";
        await WriteRecordFileAsync(Path.Combine(folder,"review.json"),JsonSerializer.Serialize(new{version=1,requestId="local-match",gameId=game,roomTypeId="review",playSpaceTypeId=new{value=game},configuration=new{mediaType="application/json",schemaId=game+".review-configuration.v1",content=configuration},initialPosition=(object?)null},json));
        await WriteRecordFileAsync(Path.Combine(folder,"record.json"),JsonSerializer.Serialize(new{schemaVersion=1,kind="shogi-local-match",startedAt=started,endedAt=DateTimeOffset.Now,tournamentRule=settings.Rule,black=settings.BlackDisplayName,white=settings.WhiteDisplayName,engines=engineMetadata,moves,decisions,result=record.Result?.Code,error=errorMessage},json));
        saved?.Invoke(folder);Console.WriteLine($"{moves.Count} moves: {record.Result?.Caption}; saved: {folder}");return record;
    }
    private static StreamWriter OpenTranscript(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            return new StreamWriter(Path.Combine(folder, "usi.log")) { AutoFlush = true };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new RecordStorageException(error);
        }
    }

    private static async Task WriteRecordFileAsync(string path, string text)
    {
        try { await File.WriteAllTextAsync(path, text); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new RecordStorageException(error);
        }
    }

    internal sealed class RecordStorageException(Exception cause) : IOException(cause.Message, cause);

    private static string Key(BoardFrame frame)=>string.Concat(frame.Pieces.Select(p=>$"{(int)p.Symbol}:{p.Promoted};"))+"/"+frame.BlackToPlay+"/"+string.Join(';',frame.Hands.Where(p=>p.Value>0).OrderBy(p=>p.Key).Select(p=>$"{p.Key}:{p.Value}"));
}
