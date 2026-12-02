using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using OasisShogi.Rules;

internal static class CsaRemoteMatch
{
    public static async Task<BoardRecord> Run(CsaSettings settings, Action<BoardRecord>? progress = null,
        CancellationToken cancellation = default, Action<string>? status = null)
    {
        var folder = Path.Combine(settings.LogDirectory ?? Path.Combine("artifacts", "csa"), DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        using var transcript = new StreamWriter(Path.Combine(folder, "connection.log")) { AutoFlush = true };
        void Log(string message) { lock (transcript) transcript.WriteLine(settings.Redact(message)); }
        void Status(string value)
        {
            if (status is not null) status(value);
            else Console.WriteLine(JsonSerializer.Serialize(new { status = value }));
        }
        var record = BoardRecord.Create(null, []);
        var moves = new List<string>();
        string? sfen = null;
        var gameId = "";
        string? failure = null;
        await using var connection = new CsaConnection(settings, line => Log("CSA " + line));
        using var keepAliveCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task? keepAlive = null;
        try
        {
            await using var engine = new UsiEngine(settings.Engine, line => Log("USI " + line),
                settings.EngineArguments, settings.EngineWorkingDirectory, settings.EngineOptions);
            // Start and warm the engine before entering the matchmaking queue.
            await engine.Initialize(cancellation);
            await connection.Login(cancellation);
            Status("logged-in; waiting for Game_Summary");
            keepAlive = connection.KeepAlive(keepAliveCancellation.Token);
            string line;
            do { line = await connection.Read(cancellation); } while (line != "BEGIN Game_Summary");
            var summary = await CsaSummary.Read(connection, cancellation);
            var ourBlack = summary.OurBlack;
            gameId = summary.Fields.GetValueOrDefault("Game_ID", "");
            sfen = summary.Sfen;
            var position = Position.FromCommand(("sfen " + sfen).Split(' '));
            var unit = new[] { summary.UnitSeconds(true), summary.UnitSeconds(false) };
            var total = new[] { summary.TimeValue(true, "Total_Time") * unit[0], summary.TimeValue(false, "Total_Time") * unit[1] };
            var remaining = (double[])total.Clone();
            var increment = new[] { summary.TimeValue(true, "Increment") * unit[0], summary.TimeValue(false, "Increment") * unit[1] };
            var byoyomi = new[] { summary.TimeValue(true, "Byoyomi") * unit[0], summary.TimeValue(false, "Byoyomi") * unit[1] };
            BoardRecord Snapshot() => BoardRecord.Create(sfen, moves) with
            {
                BlackPlayer = new(summary.Fields.GetValueOrDefault("Name+", "先手"), total[0], remaining[0]),
                WhitePlayer = new(summary.Fields.GetValueOrDefault("Name-", "後手"), total[1], remaining[1]),
            };
            record = Snapshot();
            void ConfirmMove(string received)
            {
                var frame = record.Frames[^1];
                var move = CsaPosition.ReadMove(received, position, frame);
                var side = frame.BlackToPlay ? 0 : 1;
                remaining[side] = Math.Max(0, remaining[side] + increment[side] - CsaPosition.UsedTime(received) * unit[side]);
                position = position.Apply(move);
                moves.Add(move.ToUsi());
                record = Snapshot();
                progress?.Invoke(record);
            }
            foreach (var replay in summary.PositionLines.Where(item => item.Length >= 7 && item[0] is '+' or '-'))
                ConfirmMove(replay);
            if (summary.Fields.GetValueOrDefault("To_Move") is not ("+" or "-") ||
                (summary.Fields["To_Move"] == "+") != record.Frames[^1].BlackToPlay)
                throw new FormatException("CSA starting side does not match the confirmed position.");
            progress?.Invoke(record);
            await connection.Send("AGREE", cancellation);
            var started = false;
            var awaitingEcho = false;
            var ending = false;
            var reason = "";
            Status("agreed; waiting for START");
            while (record.Result is null)
            {
                line = await connection.Read(cancellation);
                if (line.StartsWith("START:", StringComparison.Ordinal)) { started = true; Status("playing"); }
                else if (line.StartsWith("REJECT:", StringComparison.Ordinal)) throw new IOException("CSA pairing was rejected.");
                else if (line.Length >= 7 && line[0] is '+' or '-')
                {
                    try { ConfirmMove(line); awaitingEcho = false; }
                    catch (FormatException)
                    {
                        // CSA may echo an illegal move immediately before #ILLEGAL_MOVE/#WIN.
                        ending = true;
                        Log("Waiting for server adjudication after an invalid move echo.");
                    }
                }
                else if (line.StartsWith('%')) ending = true;
                else if (line.StartsWith('#'))
                {
                    ending = true;
                    GameResult? result = null;
                    if (line is "#WIN" or "#LOSE")
                    {
                        var blackWon = (line == "#WIN") == ourBlack;
                        result = reason is "#ILLEGAL_MOVE" or "#ILLEGAL_ACTION" or "#OUTE_SENNICHITE"
                            ? new(blackWon ? "white-illegal-loss" : "black-illegal-loss")
                            : new(blackWon ? "black-win" : "white-win");
                    }
                    else if (line is "#DRAW" or "#CENSORED")
                        result = new(reason == "#SENNICHITE" ? "repetition" : reason == "#MAX_MOVES" && moves.Count == 512 ? "move-limit" : "draw");
                    else if (line == "#CHUDAN") result = new("interrupted");
                    else reason = line;
                    if (result is not null) record = record with { Result = result };
                }
                if (!started || ending || awaitingEcho || record.Result is not null || record.Frames[^1].BlackToPlay != ourBlack) continue;

                static long Ms(double seconds) => Math.Clamp((long)Math.Floor(seconds * 1000), 0, int.MaxValue);
                var time = $"btime {Ms(remaining[0])} wtime {Ms(remaining[1])}";
                time += increment[0] > 0 || increment[1] > 0
                    ? $" binc {Ms(increment[0])} winc {Ms(increment[1])}"
                    : $" byoyomi {Ms(byoyomi[ourBlack ? 0 : 1])}";
                var enginePosition = "sfen " + sfen + (moves.Count == 0 ? "" : " moves " + string.Join(' ', moves));
                var choice = await engine.ThinkPosition(enginePosition, time, cancellation);
                var selected = position.LegalMoves().Where(m => m.ToUsi() == choice).ToArray();
                var command = choice switch
                {
                    "resign" => "%TORYO", "win" => "%KACHI",
                    _ => selected.Length == 1 ? CsaPosition.ToCsa(record.Frames[^1], selected[0])
                        : throw new FormatException("Engine returned an illegal move for the remote position."),
                };
                await connection.Send(command, cancellation);
                awaitingEcho = true;
            }
            var outcome = record.Result.Code switch
            {
                "black-win" or "white-illegal-loss" => ourBlack ? "win" : "lose",
                "white-win" or "black-illegal-loss" => ourBlack ? "lose" : "win", _ => "draw",
            };
            await engine.Send("gameover " + outcome);
            Status("finished: " + record.Result.Caption);
            // Floodgate may close the session itself after a game.
            try { await connection.Logout(cancellation); }
            catch (IOException) { Log("Server closed the connection after game end."); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            failure = "Cancelled by user; connection closed.";
            record = record with { Result = new("interrupted") };
        }
        catch (Exception error) when (error is IOException or SocketException or TimeoutException or FormatException or
            InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            failure = settings.Redact(error.Message);
            record = record with { Result = new("error") };
            Status("error: " + failure);
            Log("ERROR " + failure);
        }
        finally
        {
            keepAliveCancellation.Cancel();
            if (keepAlive is not null)
                try { await keepAlive; }
                catch (Exception error) when (error is OperationCanceledException or IOException or ObjectDisposedException) { }
        }
        progress?.Invoke(record);
        var configuration = JsonSerializer.Serialize(new
        {
            version = 1, sfen, moves, blackPlayer = record.BlackPlayer, whitePlayer = record.WhitePlayer, result = record.Result?.Code,
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        const string game = "io.github.muzudho.kifuwarabego2026.games.shogi";
        await File.WriteAllTextAsync(Path.Combine(folder, "review.json"), JsonSerializer.Serialize(new
        {
            version = 1, requestId = "csa-match", gameId = game, roomTypeId = "review", playSpaceTypeId = new { value = game },
            configuration = new { mediaType = "application/json", schemaId = game + ".review-configuration.v1", content = configuration },
            initialPosition = (object?)null,
        }, new JsonSerializerOptions { WriteIndented = true }));
        await File.WriteAllTextAsync(Path.Combine(folder, "summary.json"), JsonSerializer.Serialize(new
        {
            gameId, moves = moves.Count, result = record.Result?.Code, error = failure,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Status($"Remote record saved: {Path.GetFullPath(folder)}");
        return record;
    }
}
