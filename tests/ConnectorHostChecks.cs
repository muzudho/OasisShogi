using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;

internal static class ConnectorHostChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "OasisCsaHost-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var config = Path.Combine(directory, "fixture.local.json");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new
        {
            host = "127.0.0.1", port = ((IPEndPoint)listener.LocalEndpoint).Port,
            username = "KifuwarabeMaple", password = "fixture-only-password", engine = "random", logDirectory = directory,
            connectTimeoutSeconds = 5, responseTimeoutSeconds = 5,
        }));
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--connector-host");
        start.ArgumentList.Add("--stdio");
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var captured = new List<string>();
        async Task<JsonElement> Read()
        {
            var text = await process.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new Exception("Connector exited early");
            captured.Add(text);
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        async Task Send(object value)
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(value));
            await process.StandardInput.FlushAsync();
        }
        try
        {
            var ready = await Read();
            check(ready.GetProperty("kind").GetString() == "ready" && ready.GetProperty("connectorId").GetString() == ConnectorHost.Id,
                "CSA connector ready identity");
            await process.StandardInput.WriteLineAsync("{broken");
            check((await Read()).GetProperty("kind").GetString() == "error", "CSA connector rejects malformed JSON and stays alive");
            var server = Task.Run(async () =>
            {
                using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
                using var stream = socket.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
                check(await reader.ReadLineAsync(timeout.Token) == "LOGIN KifuwarabeMaple fixture-only-password", "CSA connector uses configured account");
                await writer.WriteLineAsync("LOGIN:KifuwarabeMaple OK");
                check(await reader.ReadLineAsync(timeout.Token) == "LOGOUT", "CSA connector check does not join matchmaking");
                await writer.WriteLineAsync("LOGOUT:completed");
            });
            await Send(new { version = 1, requestId = "probe", method = "start", mode = "check", configPath = config });
            var accepted = await Read();
            check(accepted.GetProperty("kind").GetString() == "response" && accepted.GetProperty("requestId").GetString() == "probe",
                "CSA connector start acknowledgement");
            JsonElement completed;
            do { completed = await Read(); } while (completed.GetProperty("kind").GetString() != "completed");
            check(completed.GetProperty("data").GetProperty("result").GetString() == "connected", "CSA connector reports successful check");
            await server;

            // An idle check socket never answers LOGIN; stopping must cancel it without waiting for a response timeout.
            var blockedServer = Task.Run(async () =>
            {
                using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
                using var reader = new StreamReader(socket.GetStream(), Encoding.ASCII);
                await reader.ReadLineAsync(timeout.Token);
                await reader.ReadToEndAsync(timeout.Token);
            });
            await Send(new { version = 1, requestId = "blocked", method = "start", mode = "check", configPath = config });
            check((await Read()).GetProperty("kind").GetString() == "response", "CSA connector can start again after completion");
            // Wait until it has actually connected before issuing stop.
            JsonElement status;
            do { status = await Read(); } while (status.GetProperty("kind").GetString() != "status");
            await Send(new { version = 1, requestId = "duplicate", method = "start", mode = "check", configPath = config });
            JsonElement busy;
            do { busy = await Read(); } while (busy.GetProperty("requestId").GetString() != "duplicate");
            check(busy.GetProperty("kind").GetString() == "error" && busy.GetProperty("data").GetProperty("code").GetString() == "busy",
                "CSA connector prevents concurrent starts");
            await Send(new { version = 1, requestId = "stop", method = "stop" });
            var sawStop = false; var sawCancelled = false;
            while (!sawStop || !sawCancelled)
            {
                var item = await Read();
                sawStop |= item.GetProperty("kind").GetString() == "response" && item.GetProperty("requestId").GetString() == "stop";
                sawCancelled |= item.GetProperty("kind").GetString() == "completed" && item.GetProperty("data").GetProperty("result").GetString() == "interrupted";
            }
            await blockedServer;
            check(sawStop && sawCancelled, "CSA connector stop cancels an unresponsive server");
            await Send(new { version = 1, requestId = "bye", method = "goodbye" });
            JsonElement closed;
            do { closed = await Read(); } while (closed.GetProperty("kind").GetString() != "closed");
            await process.WaitForExitAsync(timeout.Token);
            check(process.ExitCode == 0, "CSA connector exits cleanly after goodbye");
            check(captured.All(line => !line.Contains("fixture-only-password")), "CSA connector JSON Lines never exposes the test password");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            // Keep logs in the test-only directory for diagnosis; no user configuration is modified.
        }
    }
}
