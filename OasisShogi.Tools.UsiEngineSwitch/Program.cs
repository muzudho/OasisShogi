using GameOasis.Shared.EngineSwitching;
using System.Text;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);
try { return await new UsiSwitch().Run(); }
catch (Exception error) when (EngineSwitchController.IsControlError(error) || error is TimeoutException)
{ Console.Error.WriteLine("USI engine switch: " + error.Message); return 1; }

internal sealed class UsiSwitch
{
    private readonly EngineSwitchController control = new(AppContext.BaseDirectory, Console.Error.WriteLine);
    private readonly List<string> options = new();
    private EngineLaunch? engine;
    private Task? output;
    private int? fixedSlot;
    private bool active;

    public async Task<int> Run()
    {
        try
        {
            while (await Console.In.ReadLineAsync() is { } line)
            {
                var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0) continue;
                if (line == "quit") break;
                if ((line == "setoption name EngineSlot" || line.StartsWith("setoption name EngineSlot value ", StringComparison.Ordinal)))
                {
                    var value = line["setoption name EngineSlot".Length..].Trim();
                    if (!value.StartsWith("value ", StringComparison.Ordinal)) { Console.WriteLine("info string EngineSwitch invalid EngineSlot"); continue; }
                    value = value[6..].Trim();
                    if (active) { Console.WriteLine("info string EngineSwitch EngineSlot is locked after isready"); continue; }
                    if (value != "auto" && (!int.TryParse(value, out var number) || number is < 1 or > 9))
                    { Console.WriteLine("info string EngineSwitch invalid EngineSlot"); continue; }
                    fixedSlot = value == "auto" ? null : int.Parse(value);
                    options.Clear(); await Stop();
                }
                else if (line == "usi" && !active)
                {
                    engine ??= control.Start(fixedSlot, consumeRequest: false);
                    await Send("usi");
                    foreach (var reply in await Until("usiok"))
                    {
                        if (reply.StartsWith("option name EngineSlot ", StringComparison.Ordinal)) throw new InvalidDataException("Child reserves EngineSlot.");
                        if (reply != "usiok") Console.WriteLine(Identity(reply));
                    }
                    Console.WriteLine("option name EngineSlot type combo default auto var auto var 1 var 2 var 3 var 4 var 5 var 6 var 7 var 8 var 9");
                    Console.WriteLine("usiok");
                }
                else if (line.StartsWith("setoption ", StringComparison.Ordinal) && !active) options.Add(line);
                else if (line == "isready" && !active)
                {
                    await Stop();
                    engine = control.Start(fixedSlot);
                    await Send("usi");
                    var identity = await Until("usiok");
                    // The connector also reads identity while waiting for readyok; record the actual selected build.
                    foreach (var reply in identity.Where(reply => reply.StartsWith("id ", StringComparison.Ordinal))) Console.WriteLine(Identity(reply));
                    foreach (var option in options) await Send(option);
                    active = true;
                    Console.WriteLine("info string EngineSwitch running slot " + engine.Primary);
                    await Send("isready");
                    foreach (var reply in await Until("readyok")) Console.WriteLine(Identity(reply));
                    output = Task.Run(async () =>
                    {
                        while (await engine.Process.StandardOutput.ReadLineAsync() is { } reply)
                        { Console.WriteLine(Identity(reply)); await Console.Out.FlushAsync(); }
                    });
                }
                else if (active) await Send(line);
                else Console.WriteLine("info string EngineSwitch send usi and isready before game commands");
                await Console.Out.FlushAsync();
            }
            return 0;
        }
        finally { await Stop(); }
    }

    private static string Identity(string line) => line.StartsWith("id name ", StringComparison.Ordinal) ? line + " Engine Switching" : line;

    private async Task Send(string line)
    { await engine!.Process.StandardInput.WriteLineAsync(line); await engine.Process.StandardInput.FlushAsync(); }

    private async Task<List<string>> Until(string terminator)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var replies = new List<string>();
        while (true)
        {
            var line = await engine!.Process.StandardOutput.ReadLineAsync(deadline.Token) ?? throw new IOException("Selected engine closed its USI output.");
            replies.Add(line);
            if (line == terminator) return replies;
            if (replies.Count > 4096) throw new InvalidDataException("Too many USI initialization lines.");
        }
    }

    private async Task Stop()
    {
        if (engine is not { } old) return;
        using var process = old.Process;
        try
        {
            if (!process.HasExited)
            {
                try { await process.StandardInput.WriteLineAsync("quit"); await process.StandardInput.FlushAsync(); }
                catch (IOException) { }
                using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await process.WaitForExitAsync(grace.Token); }
                catch (OperationCanceledException) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            }
            if (output is not null) await output;
            old.WriteStatus("stopped", process.ExitCode);
        }
        finally { engine = null; output = null; }
    }
}
