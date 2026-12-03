namespace OasisShogi.Connectors.Csa.Application;

using System.Diagnostics;
using System.Text.Json;
using KifuwarabeGo2026.GameOasis.Application.Catalogs;

/// <summary>Launch/control bridge only. All CSA and USI implementation belongs to the external connector.</summary>
public sealed class CsaConnectorProcess : IDisposable
{
    private Task? _worker;
    private CancellationTokenSource? _stop;
    private readonly object _sync = new();
    private string _status = "READY";
    private JsonElement? _state;
    private bool _waitingForNext;
    private int _completedGames;
    private string? _lastRecordPath;
    public bool WaitingForNext { get { lock (_sync) return _waitingForNext; } }
    public int CompletedGames { get { lock (_sync) return _completedGames; } }
    public string? LastRecordPath { get { lock (_sync) return _lastRecordPath; } }
    public bool IsRunning => _worker is { IsCompleted: false };
    public string Status { get { lock (_sync) return _status; } }
    public JsonElement? State { get { lock (_sync) return _state; } }
    private void SetStatus(string value) { lock (_sync) _status = value; }

    public void Start(ConnectorRegistration registration, string configPath, string mode)
    {
        if (IsRunning) throw new InvalidOperationException("CSA connector is already running.");
        if (registration.Protocol != "CSA" || registration.Transport != "game-oasis.csa-stdio.v1" ||
            string.IsNullOrWhiteSpace(registration.ExecutablePath)) throw new InvalidDataException("Unsupported CSA connector.");
        if (mode is not ("check" or "play" or "play-continuous")) throw new ArgumentException("Unknown connector mode.");
        configPath = Path.GetFullPath(configPath);
        if (!File.Exists(configPath) || !configPath.EndsWith(".local.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select an existing *.local.json configuration.");
        _stop?.Dispose(); _stop = new CancellationTokenSource();
        lock (_sync) { _state = null; _status = "STARTING"; _waitingForNext = false; _completedGames = 0; _lastRecordPath = null; }
        var token = _stop.Token;
        _worker = Task.Run(() => Run(registration, configPath, mode, token));
    }

    private async Task Run(ConnectorRegistration registration, string config, string mode, CancellationToken cancellation)
    {
        using var owner = Process.GetCurrentProcess();
        var start = new ProcessStartInfo(registration.ExecutablePath)
        {
            WorkingDirectory = Path.GetDirectoryName(registration.ExecutablePath)!,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var value in new[] { "--stdio", "--parent-process-id", owner.Id.ToString(),
            "--parent-process-start-time", owner.StartTime.ToUniversalTime().Ticks.ToString() }) start.ArgumentList.Add(value);
        using var process = new Process { StartInfo = start };
        var started = false; var completed = false;
        Task? errors = null;
        async Task Send(string method, string requestId) => await process.StandardInput.WriteLineAsync(
            JsonSerializer.Serialize(new { version = 1, requestId, method, configPath = config, mode }));
        try
        {
            process.Start(); started = true; process.StandardInput.AutoFlush = true;
            // Diagnostics never contain configuration values; the connector owns credential redaction.
            errors = Task.Run(async () => { while (await process.StandardError.ReadLineAsync() is not null) { } });
            using var ready = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            ready.CancelAfter(TimeSpan.FromSeconds(120));
            var first = await process.StandardOutput.ReadLineAsync(ready.Token) ?? throw new IOException("Connector exited before ready.");
            using (var doc = JsonDocument.Parse(first))
            {
                var root = doc.RootElement;
                if (root.GetProperty("version").GetInt32() != 1 || root.GetProperty("connectorId").GetString() != registration.Id ||
                    root.GetProperty("kind").GetString() != "ready" || root.GetProperty("data").GetProperty("transport").GetString() != registration.Transport)
                    throw new InvalidDataException("Connector returned an incompatible ready message.");
            }
            await Send("start", "start");
            while (await process.StandardOutput.ReadLineAsync(cancellation) is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.GetProperty("version").GetInt32() != 1 || root.GetProperty("connectorId").GetString() != registration.Id)
                    throw new InvalidDataException("Connector identity or protocol version changed.");
                var kind = root.GetProperty("kind").GetString();
                var data = root.GetProperty("data");
                if (kind == "status")
                {
                    var message = data.GetProperty("message").GetString() ?? "";
                    SetStatus(WaitingForNext ? $"{CompletedGames} 局終了・次局待ち: " + message : message);
                }
                else if (kind == "state")
                {
                    lock (_sync) { _waitingForNext = false; _state = data.Clone(); _status = "PLAYING: " + data.GetProperty("moveNumber").GetInt32() + " moves"; }
                }
                else if (kind == "waiting")
                {
                    lock (_sync) { _waitingForNext = true; _completedGames = data.GetProperty("completedGames").GetInt32(); _status = $"{_completedGames} 局終了・次局待ち"; }
                }
                else if (kind == "gameCompleted")
                { lock (_sync) { _completedGames = data.GetProperty("gameNumber").GetInt32(); } }
                else if (kind == "recordSaved")
                { lock (_sync) { _lastRecordPath = data.GetProperty("path").GetString(); } }
                else if (kind == "error") throw new InvalidDataException("Connector rejected request: " + data.GetProperty("code").GetString());
                else if (kind == "completed")
                {
                    completed = true;
                    SetStatus((data.GetProperty("ok").GetBoolean() ? "COMPLETED: " : "ENDED: ") + data.GetProperty("result").GetString());
                    await Send("goodbye", "goodbye");
                }
                else if (kind == "closed") break;
            }
            if (!completed) throw new IOException("Connector closed before completing the operation.");
        }
        catch (OperationCanceledException) { SetStatus(cancellation.IsCancellationRequested ? "STOPPED" : "ERROR: connector ready timeout"); }
        catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException or JsonException or KeyNotFoundException or
            System.ComponentModel.Win32Exception or ArgumentException)
        { SetStatus("ERROR: " + error.Message); }
        finally
        {
            lock (_sync) _waitingForNext = false;
            if (started)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        await Send("stop", "stop"); await Send("goodbye", "goodbye-stop");
                        using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        try { await process.WaitForExitAsync(grace.Token); }
                        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
                    }
                }
                catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
                { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
                if (errors is not null) try { await errors.WaitAsync(TimeSpan.FromSeconds(2)); } catch (Exception error) when (error is IOException or TimeoutException) { }
            }
        }
    }

    public void Stop() => _stop?.Cancel();
    public void Dispose() { Stop(); _worker?.GetAwaiter().GetResult(); _stop?.Dispose(); }
}
