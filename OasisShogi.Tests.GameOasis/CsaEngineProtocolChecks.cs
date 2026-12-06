namespace KifuwarabeGo2026.Tests.GameOasis.Gui.Portability;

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
            Console.WriteLine("PASS: CSA USI probe, inactive selector, priority, low-priority selection and recheck");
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
        File.AppendAllLines(marker, [Environment.CurrentDirectory]);
        if (Console.ReadLine() == "usi")
        {
            Console.WriteLine(reply == "usi" ? "usiok" : "= 2\n");
            Console.Out.Flush();
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
