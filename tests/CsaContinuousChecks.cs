using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using OasisShogi.Rules;

internal static class CsaContinuousChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var parsed = UsiAnalysis.Parse("info depth 8 seldepth 12 time 100 nodes 2000 nps 20000 multipv 2 score cp -35 lowerbound pv 7g7f 3c3d")!;
        check(parsed.ScoreCp == -35 && parsed.ScoreBound == "lower" && parsed.MultiPv == 2 && parsed.Pv!.Length == 2, "USI analysis keeps score perspective, bounds, MultiPV and PV");
        check(UsiAnalysis.Parse("info string private local path") is null && UsiAnalysis.Parse("info score mate +")!.ScoreMate == "+", "USI ignores free text and preserves mate with unknown distance");
        var root = Path.Combine(Path.GetTempPath(), "oasis-continuous-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var config = Path.Combine(root, "fixture.local.json"); var records = Path.Combine(root, "Records");
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new
        {
            host = "127.0.0.1", port = ((IPEndPoint)listener.LocalEndpoint).Port, username = "KifuwarabeMaple", password = "fixture-continuous-only",
            engine = Assembly.GetExecutingAssembly().Location, engineArguments = "--analysis-usi", engineOptions = new { Threads = "2", EvalDir = "C:/private/secret-evaluation" },
            logDirectory = Path.Combine(root, "Logs"), recordDirectory = records, connectTimeoutSeconds = 5, responseTimeoutSeconds = 5,
        }));
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location); start.ArgumentList.Add("--connector-host"); start.ArgumentList.Add("--stdio");
        using var process = Process.Start(start)!;
        var diagnostics = process.StandardError.ReadToEndAsync(); var captured = new List<string>();
        var saved = new List<string>(); var initialStates = new HashSet<int>();
        async Task<JsonElement> Read()
        {
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new Exception("Continuous connector exited early");
            captured.Add(line); using var doc = JsonDocument.Parse(line); var item = doc.RootElement.Clone();
            if (item.GetProperty("kind").GetString() == "recordSaved") saved.Add(item.GetProperty("data").GetProperty("path").GetString()!);
            if (item.GetProperty("kind").GetString() == "state" && item.GetProperty("data").GetProperty("moveNumber").GetInt32() == 0)
                initialStates.Add(item.GetProperty("data").GetProperty("gameNumber").GetInt32());
            return item;
        }
        async Task Send(string method, string id) { await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { version = 1, requestId = id, method, mode = "play-continuous", configPath = config })); await process.StandardInput.FlushAsync(); }
        async Task<JsonElement> Until(string kind) { while (true) { var item = await Read(); if (item.GetProperty("kind").GetString() == kind) return item; } }
        try
        {
            await Until("ready");
            var games = Task.Run(async () =>
            {
                for (var number = 1; number <= 2; number++)
                {
                    using var socket = await listener.AcceptTcpClientAsync(timeout.Token); using var stream = socket.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII); using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
                    check(await reader.ReadLineAsync(timeout.Token) == "LOGIN KifuwarabeMaple fixture-continuous-only", "continuous game logs in with configured identity");
                    await writer.WriteLineAsync("LOGIN:KifuwarabeMaple OK");
                    string[] lines = ["BEGIN Game_Summary", "Protocol_Version:1.2", "Format:Shogi 1.0", "Game_ID:continuous-" + number,
                        "Name+:FixtureBlack", "Name-:FixtureWhite", "Your_Turn:" + (number == 1 ? "+" : "-"), "To_Move:+", "Max_Moves:512",
                        "BEGIN Time", "Time_Unit:1sec", "Total_Time:300", "Increment:10", "END Time", "BEGIN Position", ..CsaChecks.StartRows, "END Position", "END Game_Summary"];
                    foreach (var line in lines) await writer.WriteLineAsync(line);
                    check(await reader.ReadLineAsync(timeout.Token) == "AGREE", "continuous game agrees to new pairing");
                    await writer.WriteLineAsync("START:continuous-" + number);
                    if (number == 2) await writer.WriteLineAsync("+7776FU,T1");
                    var move = await reader.ReadLineAsync(timeout.Token) ?? throw new Exception("Missing engine move");
                    check(move[0] == (number == 1 ? '+' : '-'), "continuous game resets position and our color");
                    await writer.WriteLineAsync(move + ",T2"); await writer.WriteLineAsync("#RESIGN"); await writer.WriteLineAsync("#WIN");
                    check(await reader.ReadLineAsync(timeout.Token) == "LOGOUT", "continuous game logs out before next session");
                    await writer.WriteLineAsync("LOGOUT:completed");
                }
            });
            await Send("start", "continuous");
            JsonElement waiting; do { waiting = await Until("waiting"); } while (waiting.GetProperty("data").GetProperty("completedGames").GetInt32() < 2);
            await games;
            check(initialStates.Contains(1) && initialStates.Contains(2), "GUI receives fresh initial snapshots for both games");
            check(saved.Count == 2 && saved.Distinct().Count() == 2 && saved.All(File.Exists), "each completed game has a separate saved record before next-game wait");
            foreach (var path in saved)
            {
                var text = await File.ReadAllTextAsync(path); using var doc = JsonDocument.Parse(text); var record = doc.RootElement;
                var moves = record.GetProperty("moves").EnumerateArray().Select(item => item.GetString()!).ToArray();
                var replay = BoardRecord.Create(record.GetProperty("initialSfen").GetString(), moves);
                check(replay.Frames.Count == moves.Length + 1 && record.GetProperty("moveDetails").GetArrayLength() == moves.Length, "saved initial SFEN and USI moves reconstruct the complete game");
                var decision = record.GetProperty("decisions")[0];
                check(decision.GetProperty("analysis")[0].GetProperty("scoreCp").GetInt32() == -25 && decision.GetProperty("scorePerspective").GetString() == "engine", "article record preserves engine evaluation and its perspective");
                check(record.GetProperty("timeControl").GetProperty("black").GetProperty("increment").GetInt32() == 10 && record.GetProperty("moveDetails").EnumerateArray().Last().GetProperty("timeUsedSeconds").GetInt32() == 2, "article record has clock rules and per-move usage");
                check(!text.Contains("fixture-continuous-only") && !text.Contains("secret-evaluation") && !text.Contains(root) && !text.Contains(Assembly.GetExecutingAssembly().Location), "article record excludes credentials and private launch paths");
            }
            await Send("stop", "stop-between-games"); var ended = await Until("completed");
            check(ended.GetProperty("data").GetProperty("result").GetString() == "interrupted" && !listener.Pending(), "stop cancels next-game delay without starting another game");
            // A failed login is terminal, not an endless reconnect loop.
            var failed = Task.Run(async () =>
            {
                using var socket = await listener.AcceptTcpClientAsync(timeout.Token); using var stream = socket.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII); using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true };
                await reader.ReadLineAsync(timeout.Token); await writer.WriteLineAsync("LOGIN:incorrect");
            });
            await Send("start", "login-error"); var error = await Until("completed"); await failed;
            check(error.GetProperty("data").GetProperty("result").GetString() == "error" && !listener.Pending(), "login error stops continuous operation");
            await Send("goodbye", "goodbye"); await process.WaitForExitAsync(timeout.Token);
            check(process.ExitCode == 0 && captured.All(line => !line.Contains("fixture-continuous-only")), "continuous host shuts down cleanly without exposing password");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            _ = await diagnostics;
            if (!Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(root).StartsWith("oasis-continuous-")) throw new Exception("Unexpected cleanup path");
            Directory.Delete(root, true);
        }
    }
}
