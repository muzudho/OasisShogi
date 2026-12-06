using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using OasisShogi.Rules;

internal static class CsaRemoteMatch
{
    public static async Task<BoardRecord> Run(CsaSettings settings, Action<BoardRecord>? progress = null,
        CancellationToken cancellation = default, Action<string>? status = null, Action<string>? recordSaved = null, Action<string>? transportFailed = null)
    {
        var startedAt = DateTimeOffset.Now;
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
        object? engineMetadata = null;
        object? timeControl = null;
        var serverMetadata = new Dictionary<string, string>();
        var moveDetails = new List<object>();
        var decisions = new List<object>();
        string? ourSide = null;
        string? terminationReason = null, terminationSignal = null;
        DateTimeOffset? gameStartedAt = null;
        string? pendingDecisionId = null, pendingBestMove = null;
        var pendingPly = -1;
        await using var connection = new CsaConnection(settings, line => Log("CSA " + line));
        using var keepAliveCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task? keepAlive = null;
        try
        {
            await using var engine = new UsiEngine(settings.Engine, line => Log("USI " + line),
                settings.EngineArguments, settings.EngineWorkingDirectory, settings.EngineOptions);
            // Start and warm the engine before entering the matchmaking queue.
            await engine.Initialize(cancellation);
            string? fingerprint = null;
            if (settings.Engine != "random" && File.Exists(settings.Engine))
            {
                await using var binary = File.OpenRead(settings.Engine);
                fingerprint = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(binary, cancellation)).ToLowerInvariant();
            }
            string[] publicOptionNames = ["Threads", "USI_Hash", "Hash", "MultiPV", "SkillLevel", "Skill Level", "ResignValue"];
            var publicOptions = settings.EngineOptions.Where(option => publicOptionNames.Contains(option.Key, StringComparer.OrdinalIgnoreCase))
                .Where(option => long.TryParse(option.Value, out _) || bool.TryParse(option.Value, out _)).ToDictionary(option => option.Key, option => option.Value);
            engineMetadata = new { engine.Name, engine.Author, configuredExecutableSha256 = fingerprint,
                publicOptions, omittedOptionCount = settings.EngineOptions.Count - publicOptions.Count };
            await connection.Login(cancellation);
            Status("logged-in; waiting for Game_Summary");
            keepAlive = connection.KeepAlive(keepAliveCancellation.Token);
            string line;
            do { line = await connection.Read(cancellation); } while (line != "BEGIN Game_Summary");
            var summary = await CsaSummary.Read(connection, cancellation);
            var ourBlack = summary.OurBlack;
            ourSide = ourBlack ? "black" : "white";
            string[] publicSummaryKeys = ["Protocol_Version", "Protocol_Mode", "Format", "Game_ID", "Name+", "Name-", "Start_Time", "End_Time", "Event", "Round", "Max_Moves", "Rating+", "Rating-", "Rank+", "Rank-"];
            serverMetadata = summary.Fields.Where(pair => publicSummaryKeys.Contains(pair.Key) || pair.Key.StartsWith("Time/", StringComparison.Ordinal) ||
                pair.Key.StartsWith("Time+/", StringComparison.Ordinal) || pair.Key.StartsWith("Time-/", StringComparison.Ordinal)).ToDictionary(pair => pair.Key, pair => pair.Value);
            gameId = summary.Fields.GetValueOrDefault("Game_ID", "");
            sfen = summary.Sfen;
            var position = Position.FromCommand(("sfen " + sfen).Split(' '));
            var unit = new[] { summary.UnitSeconds(true), summary.UnitSeconds(false) };
            var total = new[] { summary.TimeValue(true, "Total_Time") * unit[0], summary.TimeValue(false, "Total_Time") * unit[1] };
            var remaining = (double[])total.Clone();
            var increment = new[] { summary.TimeValue(true, "Increment") * unit[0], summary.TimeValue(false, "Increment") * unit[1] };
            var byoyomi = new[] { summary.TimeValue(true, "Byoyomi") * unit[0], summary.TimeValue(false, "Byoyomi") * unit[1] };
            timeControl = new { unit = "seconds", black = new { total = total[0], increment = increment[0], byoyomi = byoyomi[0] },
                white = new { total = total[1], increment = increment[1], byoyomi = byoyomi[1] } };
            BoardRecord Snapshot() => BoardRecord.Create(sfen, moves) with
            {
                BlackPlayer = new(summary.Fields.GetValueOrDefault("Name+", "先手"), total[0], remaining[0]),
                WhitePlayer = new(summary.Fields.GetValueOrDefault("Name-", "後手"), total[1], remaining[1]),
            };
            record = Snapshot();
            void ConfirmMove(string received, bool replay = false)
            {
                var frame = record.Frames[^1];
                var move = CsaPosition.ReadMove(received, position, frame);
                var side = frame.BlackToPlay ? 0 : 1;
                remaining[side] = Math.Max(0, remaining[side] + increment[side] - CsaPosition.UsedTime(received) * unit[side]);
                position = position.Apply(move);
                moves.Add(move.ToUsi());
                var decisionId = !replay && moves.Count - 1 == pendingPly && move.ToUsi() == pendingBestMove ? pendingDecisionId : null;
                moveDetails.Add(new { ply = moves.Count, move = move.ToUsi(), side = side == 0 ? "black" : "white",
                    confirmedAt = replay ? (DateTimeOffset?)null : DateTimeOffset.Now, initialReplay = replay,
                    timeUsedSeconds = CsaPosition.UsedTime(received) * unit[side], blackRemainingSeconds = remaining[0], whiteRemainingSeconds = remaining[1], decisionId });
                if (decisionId is not null) { pendingDecisionId = null; pendingBestMove = null; pendingPly = -1; }
                record = Snapshot();
                progress?.Invoke(record);
            }
            foreach (var replay in summary.PositionLines.Where(item => item.Length >= 7 && item[0] is '+' or '-'))
                ConfirmMove(replay, replay: true);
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
                if (line.StartsWith("START:", StringComparison.Ordinal)) { started = true; gameStartedAt = DateTimeOffset.Now; Status("playing"); }
                else if (line.StartsWith("REJECT:", StringComparison.Ordinal))
                {
                    if (started) throw new IOException("CSA pairing was rejected after START.");
                    record = record with { Result = new("pairing-rejected") };
                    terminationReason = "pairing-rejected-before-start";
                    terminationSignal = settings.Redact(line);
                    Status("pairing rejected before START");
                    break;
                }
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
                    if (result is not null) { record = record with { Result = result }; terminationReason = reason; terminationSignal = line; }
                }
                if (!started || ending || awaitingEcho || record.Result is not null || record.Frames[^1].BlackToPlay != ourBlack) continue;

                static long Ms(double seconds) => Math.Clamp((long)Math.Floor(seconds * 1000), 0, int.MaxValue);
                var time = $"btime {Ms(remaining[0])} wtime {Ms(remaining[1])}";
                time += increment[0] > 0 || increment[1] > 0
                    ? $" binc {Ms(increment[0])} winc {Ms(increment[1])}"
                    : $" byoyomi {Ms(byoyomi[ourBlack ? 0 : 1])}";
                var enginePosition = "sfen " + sfen + (moves.Count == 0 ? "" : " moves " + string.Join(' ', moves));
                var thinkingStartedAt = DateTimeOffset.Now;
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                var choice = await engine.ThinkPosition(enginePosition, time, cancellation);
                stopwatch.Stop(); pendingDecisionId = Guid.NewGuid().ToString("N"); pendingPly = moves.Count; pendingBestMove = choice;
                decisions.Add(new { id = pendingDecisionId, positionPly = moves.Count, side = ourSide, thinkingStartedAt,
                    thinkingEndedAt = DateTimeOffset.Now, wallTimeMilliseconds = stopwatch.ElapsedMilliseconds,
                    goParameters = time, bestmove = choice, scorePerspective = "engine", analysis = engine.LastAnalysis });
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
            if (record.Result.Code != "pairing-rejected")
            {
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
            // A rejected pairing never started: no gameover or LOGOUT exchange is needed.
            // Disposal closes this session before the continuous host attempts a fresh login.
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
            if (error is CsaTransportException)
            {
                terminationReason = "transport-disconnected";
                transportFailed?.Invoke(failure);
            }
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
        var recordRoot = Path.GetFullPath(settings.RecordDirectory ?? Path.Combine(settings.LogDirectory ?? Path.Combine("artifacts", "csa"), "Records"));
        Directory.CreateDirectory(recordRoot);
        var recordPath = Path.Combine(recordRoot, startedAt.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".shogi.json");
        var temporary = recordPath + ".tmp";
        var created = false;
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                await JsonSerializer.SerializeAsync(file, new
                {
                    schemaVersion = 1, format = "oasisshogi-record", gameId, startedAt, gameStartedAt, endedAt = DateTimeOffset.Now,
                    server = new { protocol = "CSA", settings.Host, settings.Port }, serverMetadata,
                    ourSide, engine = engineMetadata, timeControl, moveDetails, decisions,
                    termination = new { reason = terminationReason, signal = terminationSignal, source = record.Result?.Code is "error" or "interrupted" ? "connector" : "server" },
                    initialSfen = sfen ?? "lnsgkgsnl/1r5b1/ppppppppp/9/9/9/PPPPPPPPP/1B5R1/LNSGKGSNL b - 1",
                    moves = moves.ToArray(), record.BlackPlayer, record.WhitePlayer,
                    result = record.Result is null ? null : new { record.Result.Code, record.Result.Caption },
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
            }
            File.Move(temporary, recordPath);
        }
        finally { if (created && File.Exists(temporary)) File.Delete(temporary); }
        recordSaved?.Invoke(recordPath);
        Status("Game record saved: " + recordPath);
        Status($"Remote record saved: {Path.GetFullPath(folder)}");
        return record;
    }
}
