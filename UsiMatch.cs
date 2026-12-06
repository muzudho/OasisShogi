using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using OasisShogi.Rules;

internal sealed record UsiAnalysis(int MultiPv = 1, int? Depth = null, int? SelectiveDepth = null,
    long? TimeMilliseconds = null, long? Nodes = null, long? NodesPerSecond = null, int? HashPermill = null,
    int? ScoreCp = null, string? ScoreMate = null, string ScoreBound = "exact", string[]? Pv = null)
{
    public static UsiAnalysis? Parse(string line, UsiAnalysis? previous = null)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words[0] != "info" || words[1] == "string") return null;
        var freeText = Array.IndexOf(words, "string");
        if (freeText >= 0) words = words[..freeText];
        string? Value(string key) { var index = Array.IndexOf(words, key); return index >= 0 && index + 1 < words.Length ? words[index + 1] : null; }
        long? Number(string key) => long.TryParse(Value(key), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : null;
        int? Small(string key) => Number(key) is { } n && n <= int.MaxValue ? (int)n : null;
        var result = previous ?? new UsiAnalysis();
        result = result with { MultiPv = Small("multipv") ?? result.MultiPv, Depth = Small("depth") ?? result.Depth,
            SelectiveDepth = Small("seldepth") ?? result.SelectiveDepth, TimeMilliseconds = Number("time") ?? result.TimeMilliseconds,
            Nodes = Number("nodes") ?? result.Nodes, NodesPerSecond = Number("nps") ?? result.NodesPerSecond, HashPermill = Small("hashfull") ?? result.HashPermill };
        var score = Array.IndexOf(words, "score");
        if (score >= 0 && score + 2 < words.Length)
        {
            var bound = words.Contains("lowerbound") ? "lower" : words.Contains("upperbound") ? "upper" : "exact";
            if (words[score + 1] == "cp" && int.TryParse(words[score + 2], out var cp)) result = result with { ScoreCp = cp, ScoreMate = null, ScoreBound = bound };
            else if (words[score + 1] == "mate" && (words[score + 2] is "+" or "-" || int.TryParse(words[score + 2], out _)))
                result = result with { ScoreCp = null, ScoreMate = words[score + 2], ScoreBound = bound };
        }
        var pv = Array.IndexOf(words, "pv");
        if (pv >= 0) result = result with { Pv = words[(pv + 1)..].Take(512).TakeWhile(move =>
            System.Text.RegularExpressions.Regex.IsMatch(move, @"\A(?:[1-9][a-i][1-9][a-i]\+?|[PLNSGBR]\*[1-9][a-i])\z")).ToArray() };
        return result;
    }
}

internal sealed class UsiEngine : IAsyncDisposable
{
    private readonly Process process;
    private readonly Action<string> log;
    private readonly Task stderr;
    private readonly IReadOnlyDictionary<string, string> options;
    public string Name { get; private set; }
    public string Author { get; private set; } = "";
    private readonly Dictionary<int, UsiAnalysis> analysis = new();
    public IReadOnlyList<UsiAnalysis> LastAnalysis => analysis.Values.OrderBy(item => item.MultiPv).ToArray();

    public UsiEngine(string executable, Action<string> log, string arguments = "", string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? options = null)
    {
        this.log = log;
        this.options = options ?? new Dictionary<string, string>();
        Name = executable == "random" ? "Oasis Random" : Path.GetFileNameWithoutExtension(executable);
        var start = new ProcessStartInfo
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        if (executable == "random")
        {
            var assembly = Assembly.GetExecutingAssembly().Location;
            var host = Environment.ProcessPath;
            if (host is not null && Path.GetFileNameWithoutExtension(host) == Path.GetFileNameWithoutExtension(assembly))
                start.FileName = host;
            else { start.FileName = "dotnet"; start.ArgumentList.Add(assembly); }
            start.ArgumentList.Add("--random-usi");
        }
        else
        {
            var path = Path.GetFullPath(executable);
            start.WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? Path.GetDirectoryName(path)! : Path.GetFullPath(workingDirectory);
            if (Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                start.FileName = "dotnet";
                start.Arguments = "\"" + path + "\" " + arguments;
            }
            else { start.FileName = path; start.Arguments = arguments; }
        }
        process = new Process { StartInfo = start };
        try { process.Start(); }
        catch { process.Dispose(); throw; }
        log($"process started pid={process.Id}");
        stderr = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync() is { } line) log("stderr " + line);
        });
    }

    public async Task Send(string command)
    {
        log("> " + command);
        await process.StandardInput.WriteLineAsync(command);
        await process.StandardInput.FlushAsync();
    }

    private async Task<string> ReadUntil(Func<string, bool> accept, TimeSpan timeout, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                var raw = await process.StandardOutput.ReadLineAsync(deadline.Token)
                    ?? throw new IOException($"{Name}: engine exited before responding.");
                var line = raw.Trim();
                log("< " + line);
                if (line.StartsWith("id name ", StringComparison.Ordinal)) Name = line[8..];
                if (line.StartsWith("id author ", StringComparison.Ordinal)) Author = line[10..];
                if (line.StartsWith("info ", StringComparison.Ordinal) && UsiAnalysis.Parse(line) is { } info && info.MultiPv is > 0 and <= 256)
                    analysis[info.MultiPv] = UsiAnalysis.Parse(line, analysis.GetValueOrDefault(info.MultiPv))!;
                if (accept(line)) return line;
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException($"{Name}: USI response timed out ({timeout.TotalSeconds:0}s).");
        }
    }

    public async Task Initialize(CancellationToken cancellation)
    {
        await Send("usi");
        await ReadUntil(line => line == "usiok", TimeSpan.FromSeconds(120), cancellation);
        foreach (var option in options)
        {
            if (string.IsNullOrWhiteSpace(option.Key) || option.Key.Any(char.IsControl) || option.Value.Any(char.IsControl))
                throw new FormatException("Invalid USI option.");
            await Send("setoption name " + option.Key + " value " + option.Value);
        }
        await Send("isready");
        await ReadUntil(line => line == "readyok", TimeSpan.FromSeconds(120), cancellation);
        await Send("usinewgame");
        await Send("isready");
        await ReadUntil(line => line == "readyok", TimeSpan.FromSeconds(120), cancellation);
    }

    public async Task<string> Think(IReadOnlyList<string> moves, CancellationToken cancellation)
    {
        return await ThinkPosition("startpos" + (moves.Count == 0 ? "" : " moves " + string.Join(' ', moves)),
            "btime 0 wtime 0 byoyomi 100", cancellation);
    }

    public async Task<string> ThinkPosition(string position, string time, CancellationToken cancellation, TimeSpan? responseTimeout = null)
    {
        analysis.Clear();
        await Send("position " + position);
        await Send("go " + time);
        var response = await ReadUntil(line => line.StartsWith("bestmove ", StringComparison.Ordinal),
            responseTimeout ?? TimeSpan.FromSeconds(120), cancellation);
        var words = response.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) throw new IOException($"{Name}: malformed bestmove response.");
        return words[1];
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!process.HasExited)
            {
                await Send("quit");
                using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await process.WaitForExitAsync(grace.Token); }
                catch (OperationCanceledException) { process.Kill(entireProcessTree: true); }
            }
            await stderr.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            log("cleanup: " + error.Message);
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
        finally { process.Dispose(); }
    }
}

internal static class UsiMatch
{
    public const int MoveLimit = 512;

    public static async Task<BoardRecord> Run(string blackPath, string whitePath,
        Action<BoardRecord>? progress = null, CancellationToken cancellation = default, int moveDelayMilliseconds = 0)
    {
        var folder = Path.Combine("artifacts", "matches", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        using var transcript = new StreamWriter(Path.Combine(folder, "usi.log")) { AutoFlush = true };
        void Log(string side, string line) { lock (transcript) transcript.WriteLine($"{DateTimeOffset.Now:O} {side} {line}"); }
        var moves = new List<string>();
        var record = BoardRecord.Create(null, []);
        string? errorMessage = null;
        try
        {
            await using var black = new UsiEngine(blackPath, line => Log("black", line));
            await using var white = new UsiEngine(whitePath, line => Log("white", line));
            await black.Initialize(cancellation);
            await white.Initialize(cancellation);
            record = record with { BlackPlayer = new(black.Name), WhitePlayer = new(white.Name) };
            progress?.Invoke(record);
            var position = Position.Start();
            while (record.Result is null)
            {
                cancellation.ThrowIfCancellationRequested();
                var blackTurn = moves.Count % 2 == 0;
                var legal = position.LegalMoves().ToArray();
                if (legal.Length == 0)
                {
                    record = record with { Result = new(blackTurn ? "white-win" : "black-win") };
                    break;
                }
                if (moves.Count >= MoveLimit)
                {
                    record = record with { Result = new("move-limit") };
                    break;
                }
                var moveText = await (blackTurn ? black : white).Think(moves, cancellation);
                if (moveText == "resign")
                {
                    record = record with { Result = new(blackTurn ? "white-win" : "black-win") };
                    break;
                }
                var candidates = legal.Where(move => move.ToUsi() == moveText).ToArray();
                if (candidates.Length != 1)
                {
                    Log("match", $"illegal move: {moveText}");
                    record = record with { Result = new(blackTurn ? "black-illegal-loss" : "white-illegal-loss") };
                    break;
                }
                position = position.Apply(candidates[0]);
                moves.Add(moveText);
                var updated = BoardRecord.Create(null, moves);
                record = updated with { BlackPlayer = record.BlackPlayer, WhitePlayer = record.WhitePlayer };
                progress?.Invoke(record);
                if (moveDelayMilliseconds > 0 && moves.Count < MoveLimit)
                    await Task.Delay(moveDelayMilliseconds, cancellation);
            }
            var blackOutcome = record.Result!.Code switch
            {
                "black-win" or "white-illegal-loss" => "win",
                "white-win" or "black-illegal-loss" => "lose", _ => "draw",
            };
            await black.Send("gameover " + blackOutcome);
            await white.Send("gameover " + (blackOutcome == "win" ? "lose" : blackOutcome == "lose" ? "win" : "draw"));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            errorMessage = error.Message;
            Log("match", "error: " + errorMessage);
            record = record with { Result = new("error") };
        }
        progress?.Invoke(record);
        var configuration = JsonSerializer.Serialize(new
        {
            version = 1, moves, blackPlayer = record.BlackPlayer, whitePlayer = record.WhitePlayer, result = record.Result?.Code,
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        const string game = "io.github.muzudho.kifuwarabego2026.games.shogi";
        await File.WriteAllTextAsync(Path.Combine(folder, "review.json"), JsonSerializer.Serialize(new
        {
            version = 1, requestId = "engine-match", gameId = game, roomTypeId = "review",
            playSpaceTypeId = new { value = game },
            configuration = new { mediaType = "application/json", schemaId = game + ".review-configuration.v1", content = configuration },
            initialPosition = (object?)null,
        }, new JsonSerializerOptions { WriteIndented = true }), cancellation);
        await File.WriteAllTextAsync(Path.Combine(folder, "summary.json"), JsonSerializer.Serialize(new
        {
            moves = moves.Count, result = record.Result?.Code, caption = record.Result?.Caption, error = errorMessage,
            black = record.BlackPlayer.Name, white = record.WhitePlayer.Name,
        }, new JsonSerializerOptions { WriteIndented = true }), cancellation);
        Console.WriteLine($"{moves.Count} moves: {record.Result?.Caption}; saved: {Path.GetFullPath(folder)}");
        return record;
    }

    public static void RandomEngine()
    {
        var position = Position.Start();
        var history = new List<string>();
        var fromStart = true;
        while (Console.ReadLine() is { } line)
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            switch (words[0])
            {
                case "usi": Console.WriteLine("id name Oasis Random\nid author muzudho\nusiok"); break;
                case "isready": Console.WriteLine("readyok"); break;
                case "usinewgame": position = Position.Start(); history.Clear(); fromStart = true; break;
                case "position":
                    if (words is ["position", "startpos", ..])
                    {
                        var received = words.Length > 2 && words[2] == "moves" ? words[3..] : [];
                        if (!fromStart || received.Length < history.Count || !received.Take(history.Count).SequenceEqual(history))
                        { position = Position.Start(); history.Clear(); }
                        fromStart = true;
                        foreach (var text in received.Skip(history.Count))
                        {
                            var move = position.LegalMoves().Single(move => move.ToUsi() == text);
                            position = position.Apply(move);
                            history.Add(text);
                        }
                    }
                    else { position = Position.FromCommand(words[1..]); history.Clear(); fromStart = false; }
                    break;
                case "go":
                    var legal = position.LegalMoves().ToArray();
                    Console.WriteLine("bestmove " + (legal.Length == 0 ? "resign" : legal[Random.Shared.Next(legal.Length)].ToUsi()));
                    break;
                case "quit": return;
            }
            Console.Out.Flush();
        }
    }
}
