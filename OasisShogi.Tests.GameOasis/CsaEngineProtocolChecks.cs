namespace KifuwarabeGo2026.Tests.GameOasis.Gui.Portability;

using System.Diagnostics;
using global::GameOasis.Shared.EngineSelector;
using KifuwarabeGo2026.GameOasis.Application.Profiles;
using OasisShogi.Connectors.Csa.Application;

internal static class CsaEngineProtocolChecks
{
    public static async Task Run()
    {
        var directory = Path.Combine(Path.GetTempPath(), "oasis-usi-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var marker = Path.Combine(directory, "launches.txt");
        var catalog = Path.Combine(directory, "connections.local.json");
        try
        {
            var usi = MakeEngine("usi", "usi");
            var go = MakeEngine("go", "gtp");
            var unknown = MakeEngine("unknown", "unknown");
            var history = new EngineProtocolHistory("USI");
            var session = new CsaConnectionSession(catalog);
            session.SetRegistrations([Entry(go), Entry(unknown), Entry(usi)], [go, unknown, usi], []);
            var selector = new CsaEngineSelector(session, history);
            Check(selector.Session.Entries.First().Id == "entry/go" && !File.Exists(marker), "Unverified engines use entry order without launches");

            var failed = await CsaEngineProtocol.CheckAsync(go.GetLaunchConfiguration(), CancellationToken.None);
            Check(!failed.Confirmed, "GTP output is not a USI reply");
            history.Record(go.GetLaunchConfiguration().GetFingerprint()!, failed);
            selector = new CsaEngineSelector(session, history);
            Check(selector.Session.Entries.Last().Id == "entry/go" && selector.Accept("entry/go"), "Low-priority engines remain selectable");
            Check(selector.Session.IsEnabled(EngineSelectorCommand.CheckProtocol), "Low-priority engines can be rechecked");

            var passed = await CsaEngineProtocol.CheckAsync(usi.GetLaunchConfiguration(), CancellationToken.None);
            Check(passed.Confirmed && File.ReadAllLines(marker).Length == 2, "Only requested engines are launched; USI handshake succeeds");
            var fingerprint = usi.GetLaunchConfiguration().GetFingerprint()!;
            usi.VerifiedEngineProtocols = new() { [CsaEngineProtocol.Id] = fingerprint };
            session.SetRegistrations([Entry(go), Entry(unknown), Entry(usi)], [go, unknown, usi], []);
            selector = new CsaEngineSelector(session, history);
            Check(selector.Session.Entries.First().Id == "entry/usi" &&
                selector.Session.Entries.First().Status.Contains("確認済み"), "Registered USI confirmation is prioritized without starting the engine again");
            history.Record(go.GetLaunchConfiguration().GetFingerprint()!, passed);
            selector = new CsaEngineSelector(session, history, "entry/go");
            Check(selector.Session.Entries.First().Id == "entry/go" &&
                selector.SelectedCandidate?.EngineId == "go", "Rechecking promotes the selected registration without changing its identity");
            var slow = CsaEngineProtocol.CheckAsync(MakeEngine("slow", "slow").GetLaunchConfiguration(), CancellationToken.None);
            using var cancel = new CancellationTokenSource();
            var cancellationMarker = Path.Combine(directory, "cancellation-pid.txt");
            var waitingEngine = MakeEngine("waiting", "waiting").GetLaunchConfiguration() with
            {
                Arguments = $"--usi-protocol-fixture \"{cancellationMarker}\" waiting"
            };
            var waiting = CsaEngineProtocol.CheckAsync(waitingEngine, cancel.Token);
            var started = Stopwatch.StartNew();
            while (!File.Exists(cancellationMarker) && started.Elapsed < TimeSpan.FromSeconds(5))
                await Task.Delay(40);
            cancel.Cancel();
            try
            {
                await waiting.WaitAsync(TimeSpan.FromSeconds(5));
                throw new InvalidOperationException("Cancel must terminate the USI check");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            Check(File.Exists(cancellationMarker), "Waiting fixture was launched and received the USI command");
            var pid = int.Parse(File.ReadAllText(cancellationMarker));
            Process? canceledEngine = null;
            try { canceledEngine = Process.GetProcessById(pid); }
            catch (ArgumentException) { }
            using (canceledEngine)
                if (canceledEngine is not null) await canceledEngine.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check((await slow).Confirmed, "USI may reply after the default ten-second deadline");
            Console.WriteLine("PASS: CSA USI priority, recheck, delayed response and cancellation of the engine process");
        }
        finally { Directory.Delete(directory, recursive: true); }

        EngineRegistration MakeEngine(string id, string reply) => new()
        {
            Id = id, DisplayName = id, ExecutablePath = typeof(CsaEngineProtocolChecks).Assembly.Location,
            WorkingDirectoryStr = directory, Arguments = $"--usi-protocol-fixture \"{marker}\" {reply}"
        };
    }

    private static EntryProfile Entry(EngineRegistration engine) => new()
    {
        Id = engine.Id, DisplayName = engine.DisplayName, Kind = EntryProfileKind.Computer, EngineProfileId = engine.Id
    };

    public static void Fixture(string marker, string reply)
    {
        if (reply != "waiting") File.AppendAllLines(marker, [Environment.CurrentDirectory]);
        if (Console.ReadLine() == "usi")
        {
            if (reply == "waiting")
            {
                File.WriteAllText(marker, Environment.ProcessId.ToString());
                Thread.Sleep(Timeout.InfiniteTimeSpan);
                return;
            }
            if (reply == "slow") Thread.Sleep(TimeSpan.FromSeconds(11));
            Console.WriteLine(reply is "usi" or "slow" ? "usiok" : "= 2\n");
            Console.Out.Flush();
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
