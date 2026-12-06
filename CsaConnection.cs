using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal sealed class CsaTransportException(string message, Exception? inner = null) : IOException(message, inner);

internal sealed class CsaSettings
{
    public string Host { get; init; } = "wdoor.c.u-tokyo.ac.jp";
    public int Port { get; init; } = 4081;
    public string Username { get; init; } = "KifuwarabeMaple";
    public string Password { get; init; } = "";
    public string Engine { get; init; } = "random";
    public string EngineArguments { get; init; } = "";
    public string? EngineWorkingDirectory { get; init; }
    public Dictionary<string, string> EngineOptions { get; init; } = new();
    public string? LogDirectory { get; init; }
    public string? RecordDirectory { get; init; }
    public int ConnectTimeoutSeconds { get; init; } = 30;
    public int ResponseTimeoutSeconds { get; init; } = 120;

    public static CsaSettings Load(string path)
    {
        RequireLocalPath(path);
        var settings = JsonSerializer.Deserialize<CsaSettings>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new FormatException("Empty CSA settings.");
        settings.Validate();
        return settings;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host) || Host.Any(char.IsControl) || Port is < 1 or > 65535 ||
            Username is null || !Regex.IsMatch(Username, "\\A[A-Za-z0-9_-]{1,32}\\z") || Password is null || Password.Length is < 1 or > 32 ||
            Password.Any(c => c < '!' || c > '~') || string.IsNullOrWhiteSpace(Engine) ||
            ConnectTimeoutSeconds is < 1 or > 300 || ResponseTimeoutSeconds is < 1 or > 600)
            throw new FormatException("Invalid CSA settings (host, port, username, password, engine, or timeout). Password values are not logged.");
        if (EngineArguments is null || EngineArguments.Any(c => c is '\r' or '\n' or '\0') || EngineOptions is null ||
            EngineOptions.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Any(char.IsControl) || pair.Value is null || pair.Value.Any(char.IsControl)))
            throw new FormatException("Invalid USI launch settings or options.");
    }

    private static void RequireLocalPath(string path)
    {
        if (!path.EndsWith(".local.json", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Credentials must be stored in a Git-ignored *.local.json file.");
    }

    public static void CreateLocal(string path, Action<string>? report = null)
    {
        RequireLocalPath(path);
        var settings = new CsaSettings { Password = "floodgate-300-10F," + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant() };
        settings.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, settings, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        (report ?? Console.WriteLine)($"Created local CSA settings: {Path.GetFullPath(path)} (password hidden)");
    }

    public string Redact(string text)
    {
        if (Password.Length != 0) text = text.Replace(Password, "[redacted]", StringComparison.Ordinal);
        var comma = Password.IndexOf(',');
        if (comma >= 0 && comma + 1 < Password.Length)
            text = text.Replace(Password[(comma + 1)..], "[redacted]", StringComparison.Ordinal);
        return text.StartsWith("LOGIN ", StringComparison.Ordinal) ? $"LOGIN {Username} [redacted]" : text;
    }
}

internal sealed class CsaConnection : IAsyncDisposable
{
    private readonly TcpClient client = new();
    private readonly CsaSettings settings;
    private readonly Action<string> log;
    private StreamReader reader = null!;
    private StreamWriter writer = null!;
    private long lastSent;
    private readonly SemaphoreSlim writing = new(1);

    public CsaConnection(CsaSettings settings, Action<string> log)
    {
        settings.Validate();
        this.settings = settings;
        this.log = line => log(settings.Redact(line));
    }

    public async Task Login(CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(settings.ConnectTimeoutSeconds));
        try { await client.ConnectAsync(settings.Host, settings.Port, deadline.Token); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new CsaTransportException("CSA server connection timed out."); }
        catch (SocketException error)
        { throw new CsaTransportException("Could not connect to the CSA server: " + error.Message, error); }
        var stream = client.GetStream();
        reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
        writer = new StreamWriter(stream, Encoding.ASCII, 4096, leaveOpen: true) { NewLine = "\n", AutoFlush = true };
        log($"Connected {settings.Host}:{settings.Port}");
        await Send($"LOGIN {settings.Username} {settings.Password}", cancellation);
        while (true)
        {
            var line = await Read(cancellation);
            if (line == $"LOGIN:{settings.Username} OK") return;
            if (line.StartsWith("LOGIN:", StringComparison.Ordinal)) throw new IOException("CSA login was rejected.");
        }
    }

    public async Task Send(string line, CancellationToken cancellation)
    {
        if (line.Any(c => c is '\r' or '\n' || c > 127)) throw new FormatException("CSA requires a single ASCII command.");
        await writing.WaitAsync(cancellation);
        try
        {
            log("> " + settings.Redact(line));
            await writer.WriteLineAsync(line.AsMemory(), cancellation);
            await writer.FlushAsync(cancellation);
            Interlocked.Exchange(ref lastSent, Environment.TickCount64);
        }
        catch (IOException error)
        { throw new CsaTransportException("Could not send to the CSA server: " + error.Message, error); }
        finally { writing.Release(); }
    }

    public async Task<string> Read(CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(settings.ResponseTimeoutSeconds));
        try
        {
            var line = await reader.ReadLineAsync(deadline.Token) ?? throw new CsaTransportException("CSA server closed the connection.");
            log("< " + line);
            return line;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { throw new CsaTransportException("CSA server response timed out."); }
        catch (IOException error) when (error is not CsaTransportException)
        { throw new CsaTransportException("Could not read from the CSA server: " + error.Message, error); }
    }

    public async Task KeepAlive(CancellationToken cancellation)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(35));
        while (await timer.WaitForNextTickAsync(cancellation))
        {
            await writing.WaitAsync(cancellation);
            try
            {
                if (Environment.TickCount64 - Interlocked.Read(ref lastSent) < 35000) continue;
                await writer.WriteLineAsync(ReadOnlyMemory<char>.Empty, cancellation);
                await writer.FlushAsync(cancellation);
                Interlocked.Exchange(ref lastSent, Environment.TickCount64);
                log("> [keepalive]");
            }
            finally { writing.Release(); }
        }
    }

    public async Task Logout(CancellationToken cancellation)
    {
        await Send("LOGOUT", cancellation);
        while (await Read(cancellation) is { } line)
        {
            if (line == "LOGOUT:completed") return;
            if (line == "BEGIN Game_Summary")
            {
                // A scheduled pairing can race with a connection-only check.
                while (await Read(cancellation) != "END Game_Summary") { }
                await Send("REJECT", cancellation);
                await Send("LOGOUT", cancellation);
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        reader?.Dispose();
        writer?.Dispose();
        client.Dispose();
        writing.Dispose();
        return ValueTask.CompletedTask;
    }

    public static async Task Probe(CsaSettings settings, CancellationToken cancellation = default, Action<string>? report = null)
    {
        var folder = Path.Combine(settings.LogDirectory ?? Path.Combine("artifacts", "csa"), DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-check");
        Directory.CreateDirectory(folder);
        using var log = new StreamWriter(Path.Combine(folder, "connection.log")) { AutoFlush = true };
        void Report(string line) { var clean = settings.Redact(line); log.WriteLine(clean); (report ?? Console.WriteLine)(clean); }
        await using var connection = new CsaConnection(settings, Report);
        await connection.Login(cancellation);
        await connection.Logout(cancellation);
        Report("CSA login/logout succeeded.");
    }
}
