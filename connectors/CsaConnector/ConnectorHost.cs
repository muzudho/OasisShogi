using System.Diagnostics;
using System.Text.Json;

internal static class ConnectorHost
{
    public const string Id = "io.github.muzudho.oasisshogi.connectors.csa";
    public const string Transport = "game-oasis.csa-stdio.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static readonly TimeSpan DefaultSessionDelay = TimeSpan.FromSeconds(30);

    public static async Task<int> Run(string[] arguments, TimeSpan? sessionDelay = null)
    {
        if (arguments is ["--random-usi"]) { UsiMatch.RandomEngine(); return 0; }
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, input) => { input.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        Task? parent = null;
        try
        {
            var args = arguments.ToList();
            string? Option(string name)
            {
                var index = args.IndexOf(name);
                if (index < 0) return null;
                if (index + 1 >= args.Count) throw new FormatException("Missing option value: " + name);
                var value = args[index + 1];
                args.RemoveRange(index, 2);
                return value;
            }
            var parentId = Option("--parent-process-id");
            var parentTime = Option("--parent-process-start-time");
            if (parentId is not null || parentTime is not null)
            {
                if (!int.TryParse(parentId, out var pid) || pid < 1 || !long.TryParse(parentTime, out var ticks) || ticks < 1)
                    throw new FormatException("Parent process ID and UTC start-time ticks are both required.");
                parent = WatchParent(pid, ticks, stop);
            }
            if (args is ["--connector-info"])
            {
                using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "connector.json")));
                Console.WriteLine(JsonSerializer.Serialize(manifest.RootElement));
                return 0;
            }
            if (args is ["--help"] or [])
            {
                Console.WriteLine($"CSA Connector {PackageVersion()}\n--connector-info\n--init-config <file.local.json>\n--check --config <file.local.json>\n--play --config <file.local.json>\n--play-continuous --config <file.local.json>\n--stdio\nOptional: --parent-process-id <pid> --parent-process-start-time <UTC ticks>");
                return 0;
            }
            if (args is ["--init-config", var created]) { CsaSettings.CreateLocal(created); return 0; }
            if (args is ["--stdio"]) return await Serve(Console.In, Console.Out, stop.Token, sessionDelay);
            var config = Option("--config");
            if (config is null || args.Count != 1 || args[0] is not ("--check" or "--play" or "--play-continuous"))
                throw new FormatException("Use --help for CSA Connector commands.");
            var settings = LoadSettings(config);
            if (args[0] == "--check") { await CsaConnection.Probe(settings, stop.Token); return 0; }
            if (args[0] == "--play-continuous")
            {
                var outcome = await PlayContinuous(settings, (_, _) => { }, (_, _, _) => { },
                    count => Console.WriteLine($"{count} game(s) finished; waiting for next game"), stop.Token, status: value => Console.WriteLine(JsonSerializer.Serialize(new { status = value })), sessionDelay: sessionDelay);
                return outcome == "interrupted" ? 130 : 1;
            }
            var record = await CsaRemoteMatch.Run(settings, cancellation: stop.Token);
            return record.Result?.Code == "error" ? 1 : record.Result?.Code == "interrupted" ? 130 : 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 130; }
        catch (Exception error) when (Expected(error)) { Console.Error.WriteLine(error.Message); return 1; }
        finally
        {
            stop.Cancel();
            if (parent is not null) try { await parent; } catch (OperationCanceledException) { }
            Console.CancelKeyPress -= cancel;
        }
    }

    internal static CsaSettings LoadSettings(string path)
    {
        var settings = CsaSettings.Load(path);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return new CsaSettings
        {
            Host = settings.Host, Port = settings.Port, Username = settings.Username, Password = settings.Password,
            Engine = settings.Engine == "random" ? "random" : Path.GetFullPath(settings.Engine, directory),
            EngineArguments = settings.EngineArguments, EngineOptions = new(settings.EngineOptions),
            EngineWorkingDirectory = string.IsNullOrWhiteSpace(settings.EngineWorkingDirectory) ? null : Path.GetFullPath(settings.EngineWorkingDirectory, directory),
            ConnectTimeoutSeconds = settings.ConnectTimeoutSeconds, ResponseTimeoutSeconds = settings.ResponseTimeoutSeconds,
            LogDirectory = settings.LogDirectory is null
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OasisShogi", "CsaConnector", "Logs")
                : Path.GetFullPath(settings.LogDirectory, directory),
            RecordDirectory = settings.RecordDirectory is null
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OasisShogi", "CsaConnector", "Records")
                : Path.GetFullPath(settings.RecordDirectory, directory),
        };
    }

    internal static async Task<int> Serve(TextReader input, TextWriter output, CancellationToken cancellation, TimeSpan? sessionDelay = null)
    {
        var outputLock = new object();
        void Emit(string kind, string? requestId, object? data = null)
        {
            lock (outputLock)
            {
                output.WriteLine(JsonSerializer.Serialize(new { version = 1, connectorId = Id, kind, requestId, data }, Json));
                output.Flush();
            }
        }
        Emit("ready", null, new { transport = Transport, version = PackageVersion() });
        Task? operation = null;
        CancellationTokenSource? operationStop = null;
        try
        {
            // Console.In can perform a blocking read; cancellation must still release the host.
            while (await Task.Run(input.ReadLine, CancellationToken.None).WaitAsync(cancellation) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Request? request;
                try
                {
                    if (line.Length > 65536) throw new JsonException();
                    request = JsonSerializer.Deserialize<Request>(line, Json);
                }
                catch (JsonException) { Emit("error", null, new { code = "invalid-json" }); continue; }
                if (request is not { Version: 1 } || string.IsNullOrWhiteSpace(request.RequestId) || request.RequestId.Length > 128)
                { Emit("error", request?.RequestId, new { code = "invalid-request" }); continue; }
                if (request.Method is "stop" or "goodbye")
                {
                    operationStop?.Cancel();
                    Emit("response", request.RequestId, new { ok = true, method = request.Method });
                    if (operation is not null) await operation;
                    if (request.Method == "goodbye") break;
                    continue;
                }
                if (operation is { IsCompleted: false })
                { Emit("error", request.RequestId, new { code = "busy" }); continue; }
                try
                {
                    if (request.Method == "initConfig" && request.ConfigPath is not null)
                    {
                        CsaSettings.CreateLocal(request.ConfigPath, _ => { });
                        Emit("response", request.RequestId, new { ok = true });
                        continue;
                    }
                    if (request.Method != "start" || request.Mode is not ("check" or "play" or "play-continuous") || request.ConfigPath is null)
                    { Emit("error", request.RequestId, new { code = "unsupported-method-or-mode" }); continue; }
                    var settings = LoadSettings(request.ConfigPath);
                    operationStop?.Dispose();
                    operationStop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    var token = operationStop.Token;
                    Emit("response", request.RequestId, new { ok = true, mode = request.Mode });
                    operation = Task.Run(async () =>
                    {
                        try
                        {
                            void Status(string value) => Emit("status", request.RequestId, new { message = settings.Redact(value) });
                            if (request.Mode == "check")
                            {
                                await CsaConnection.Probe(settings, token, Status);
                                Emit("completed", request.RequestId, new { ok = true, result = "connected" });
                            }
                            else if (request.Mode == "play-continuous")
                            {
                                var result = await PlayContinuous(settings,
                                    (record, number) => Emit("state", request.RequestId, Snapshot(record, number)),
                                    (record, number, code) => Emit("gameCompleted", request.RequestId, new { gameNumber = number, result = code, caption = record.Result?.Caption }),
                                    count => Emit("waiting", request.RequestId, new { completedGames = count, message = "waiting for next game" }), token, Status,
                                    path => Emit("recordSaved", request.RequestId, new { path }), sessionDelay);
                                Emit("completed", request.RequestId, new { ok = false, result });
                            }
                            else
                            {
                                var result = await CsaRemoteMatch.Run(settings, record => Emit("state", request.RequestId, Snapshot(record)), token, Status,
                                    path => Emit("recordSaved", request.RequestId, new { path }));
                                Emit("completed", request.RequestId, new { ok = result.Result?.Code is not ("error" or "interrupted"), result = result.Result?.Code });
                            }
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        { Emit("completed", request.RequestId, new { ok = false, result = "interrupted" }); }
                        catch (Exception error) when (Expected(error))
                        { Emit("completed", request.RequestId, new { ok = false, result = "error", message = settings.Redact(error.Message) }); }
                    }, CancellationToken.None);
                }
                catch (Exception error) when (Expected(error))
                { Emit("error", request.RequestId, new { code = "configuration-error", message = error.Message }); }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            operationStop?.Cancel();
            if (operation is not null) await operation;
            operationStop?.Dispose();
            Emit("closed", null);
        }
        return 0;
    }

    internal static async Task<string> PlayContinuous(CsaSettings settings, Action<BoardRecord, int> progress,
        Action<BoardRecord, int, string> finished, Action<int> waiting, CancellationToken cancellation, Action<string>? status = null, Action<string>? recordSaved = null, TimeSpan? sessionDelay = null)
    {
        var count = 0;
        FibonacciReconnect? reconnect = null;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var number = count + 1;
            string? transportFailure = null;
            var record = await CsaRemoteMatch.Run(settings, snapshot => progress(snapshot, number), cancellation, status, recordSaved,
                failure => transportFailure = failure);
            var code = record.Result?.Code ?? "error";
            if (code == "error" && transportFailure is not null)
            {
                cancellation.ThrowIfCancellationRequested();
                reconnect ??= new FibonacciReconnect();
                if (reconnect.LastAttemptWasFinal) return "reconnect-exhausted";

                var delay = reconnect.NextDelay(Random.Shared.NextDouble());
                waiting(count);
                status?.Invoke($"CSA reconnect #{reconnect.Attempts} in {Math.Ceiling(delay.TotalSeconds)} seconds: {transportFailure}");
                await Task.Delay(delay, cancellation);
                reconnect.MarkAttempt();
                continue;
            }

            if (code is "error" or "interrupted") return code;
            reconnect = null;
            if (code != "pairing-rejected")
            {
                count++;
                finished(record, count, code);
            }
            waiting(count);
            // Each Floodgate game owns a separate login/session. Do not hammer the server between rounds.
            await Task.Delay(sessionDelay ?? DefaultSessionDelay, cancellation);
        }
    }

    private static string PackageVersion()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "connector.json")));
        return manifest.RootElement.GetProperty("version").GetString() ?? "unknown";
    }

    private static object Snapshot(BoardRecord record, int gameNumber = 1)
    {
        var frame = record.Frames[^1];
        return new
        {
            gameNumber,
            moveNumber = record.Frames.Count - 1, frame.BlackToPlay, frame.LastMove,
            pieces = frame.Pieces.Select(piece => piece.Symbol == '\0' ? "" : (piece.Promoted ? "+" : "") + piece.Symbol).ToArray(),
            frame.Hands, record.BlackPlayer, record.WhitePlayer,
            result = record.Result is null ? null : new { record.Result.Code, record.Result.Caption },
        };
    }

    private static bool Expected(Exception error) => error is IOException or UnauthorizedAccessException or FormatException or
        JsonException or System.Net.Sockets.SocketException or TimeoutException or InvalidOperationException or
        System.ComponentModel.Win32Exception or ArgumentException or OperationCanceledException;

    private static async Task WatchParent(int id, long ticks, CancellationTokenSource stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var parent = Process.GetProcessById(id);
                if (parent.HasExited || parent.StartTime.ToUniversalTime().Ticks != ticks) { stop.Cancel(); return; }
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            { stop.Cancel(); return; }
            if (!await timer.WaitForNextTickAsync(stop.Token)) return;
        }
    }

    private sealed record Request(int Version, string RequestId, string Method, string? ConfigPath, string? Mode);
}

/// <summary>Kifuwarabe Fibonacci Jitter Reconnect. The first retry after day 30 is the last.</summary>
internal sealed class FibonacciReconnect
{
    private static readonly TimeSpan FinalAttemptThreshold = TimeSpan.FromDays(30);
    private readonly System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
    private int minutes = 1;
    private int followingMinutes = 1;
    public int Attempts { get; private set; }
    public bool LastAttemptWasFinal { get; private set; }

    public TimeSpan NextDelay(double randomFraction)
    {
        var delay = TimeSpan.FromMinutes(minutes * (1 + 0.10 * randomFraction));
        (minutes, followingMinutes) = (followingMinutes, minutes + followingMinutes);
        Attempts++;
        return delay;
    }

    public void MarkAttempt() => LastAttemptWasFinal = IsFinalAttempt(elapsed.Elapsed);

    internal static bool IsFinalAttempt(TimeSpan elapsed) => elapsed > FinalAttemptThreshold;
}
