namespace KifuwarabeGo2026.Tests.GameOasis.Gui.Portability;

using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KifuwarabeGo2026.GameOasis.Application.Connections;
using KifuwarabeGo2026.GameOasis.Application.Runtime;
using KifuwarabeGo2026.GameOasis.Application.Catalogs;
using KifuwarabeGo2026.GameOasis.Application.Profiles;
using KifuwarabeGo2026.GameOasis.Gui.Application;
using KifuwarabeGo2026.GameOasis.Storage;
using KifuwarabeGo2026.Reference.PlayDomain.Go;
using OasisShogi.Connectors.Csa.Application;
using OasisShogi.Connectors.Csa.Gui;

internal static class RemoteSessionChecks
{
    public static async Task Run()
    {
        var goRunning = false; var shogiRunning = false; var goMoves = 0; var shogiMoves = 0; var stopCount = 0; var disposed = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var registry = new RemoteConnectionRegistry())
        {
            registry.Register("go", () => new(goRunning, goRunning ? RemoteConnectionPhase.Playing : RemoteConnectionPhase.Disconnected, "Go", goMoves, true),
                async () => { stopCount++; await gate.Task; goRunning = false; }, () => { goRunning = false; disposed++; });
            registry.Register("shogi", () => new(shogiRunning, shogiRunning ? RemoteConnectionPhase.Playing : RemoteConnectionPhase.Disconnected, "Shogi", shogiMoves, true),
                () => { shogiRunning = false; return Task.CompletedTask; }, () => { shogiRunning = false; disposed++; });
            Check(registry.Snapshots().Count == 0, "Unused connectors must not appear as active sessions");
            goRunning = shogiRunning = true;
            var oldRun = registry.Started("go", new("CGOS", "囲碁", "Go server", "Go entry")); registry.Started("shogi", new("CSA", "将棋", "Floodgate", "Maple entry"));
            var session = new GoAppSession(); session.SelectUseKind(GoAppUseKind.CgosClient);
            session.SetCgosBlackConnectionProcessStatus("PLAYING", true, "fixture", []);
            session.ReturnToLobbyKeepingConnections();
            Check(session.UseKind is null && session.IsCgosBlackConnectionRunning, "Returning to the lobby must preserve CGOS state");
            goMoves = 2; shogiMoves = 3;
            Check(registry.Snapshots().Count(row => row.Activity.IsRunning) == 2 && registry.Snapshots().Single(row => row.Id == "shogi").Activity.MoveNumber == 3,
                "Both remote sessions must progress while the lobby view is active");
            var stop = registry.StopAsync("go", oldRun); var duplicate = registry.StopAsync("go", oldRun);
            Check(ReferenceEquals(stop, duplicate) && stopCount == 1 && !registry.CanStart("go"), "Stop is idempotent and blocks restart until complete");
            Check(registry.Snapshots().Single(row => row.Id == "go").Activity.Phase == RemoteConnectionPhase.Stopping && shogiRunning, "Stopping Go must leave Shogi running");
            gate.SetResult(); Check(await stop && !goRunning && shogiRunning, "Only the selected session is stopped");
            goRunning = true; var newRun = registry.Started("go", new("CGOS", "囲碁", "New server", "New entry"));
            Check(newRun != oldRun && !await registry.StopAsync("go", oldRun) && goRunning, "An old confirmation must not stop a replacement connection");
        }
        Check(!goRunning && !shogiRunning && disposed == 2, "Closing this lobby disposes its connections exactly once");

        var root = Path.Combine(Path.GetTempPath(), "GameOasis-instances-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "shared.json"); var first = new FileCatalogDocumentStore(); var second = new FileCatalogDocumentStore();
            Check(!first.Exists(path) && !second.Exists(path), "Fresh catalog precondition"); first.WriteAllText(path, "one");
            ExpectIOException(() => second.WriteAllText(path, "raced create"));
            _ = first.ReadAllText(path); _ = second.ReadAllText(path); first.WriteAllText(path, "two");
            ExpectIOException(() => second.WriteAllText(path, "stale")); Check(File.ReadAllText(path) == "two", "Stale lobby writes must not overwrite a newer catalog");
            _ = second.ReadAllText(path); second.WriteAllText(path, "three"); Check(File.ReadAllText(path) == "three", "Explicit reload permits saving");

            var source = Path.Combine(root, "source"); Directory.CreateDirectory(Path.Combine(source, "GtpEngines"));
            var engine = new GtpEngineProfile { Id = "maple", DisplayName = "Maple", ExecutablePath = Path.Combine(source, "engines", "Maple.exe"), WorkingDirectoryStr = source, Arguments = "--profile test" };
            var engineFile = Path.Combine(source, "GtpEngines", "gtp-engine-list.json");
            File.WriteAllText(engineFile, GtpEngineCatalogDocumentCodec.Serialize([engine], Path.GetDirectoryName(engineFile)!));
            File.WriteAllText(Path.Combine(source, "application-settings.json"), "{\"LogRootDirectory\":\"original-logs\",\"CgosConnections\":[]}");
            Directory.CreateDirectory(Path.Combine(source, "Sessions")); File.WriteAllText(Path.Combine(source, "Sessions", "active.local.json"), "{}");
            var csa = new CsaConnectionCatalog(Path.Combine(root, "csa.local.json"));
            var copy = LobbyProfileCloner.Create(source, Path.Combine(root, "profiles"), [new global::GameOasis.Shared.Connectors.ConnectorProfileFile(csa.FilePath,"CsaConnector/connections.local.json")]);
            var other = LobbyProfileCloner.Create(source, Path.Combine(root, "profiles"), [new global::GameOasis.Shared.Connectors.ConnectorProfileFile(csa.FilePath,"CsaConnector/connections.local.json")]);
            Check(copy != other && !Directory.Exists(Path.Combine(copy, "Sessions")), "Independent profiles never inherit live session files");
            var copiedEngineFile = Path.Combine(copy, "GtpEngines", "gtp-engine-list.json");
            var copiedEngine = GtpEngineCatalogDocumentCodec.Deserialize(File.ReadAllText(copiedEngineFile), Path.GetDirectoryName(copiedEngineFile)!).Profiles.Single();
            Check(copiedEngine.Id == engine.Id && copiedEngine.ExecutablePath == engine.ExecutablePath && copiedEngine.WorkingDirectoryStr == source && copiedEngine.Arguments == engine.Arguments,
                "Profile copying must preserve registered engine IDs, arguments, and resolved paths");
            using (var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(copy, "application-settings.json")) ))
                Check(settings.RootElement.GetProperty("logRootDirectory").GetString()!.StartsWith(copy, StringComparison.Ordinal), "New lobby logs have an independent destination");
            Check(File.ReadAllText(Path.Combine(source, "application-settings.json")).Contains("original-logs", StringComparison.Ordinal), "The playing lobby's settings remain untouched");
            var info = LobbyProcessLauncher.CreateStartInfo(copy, "dotnet", typeof(RemoteSessionChecks).Assembly.Location);
            Check(info.ArgumentList.Contains("--data-directory") && !info.ArgumentList.Contains("--parent-process-id") && info.Environment[LobbyDataDirectory.EnvironmentVariable] == copy,
                "Another lobby is independent of the original GUI lifetime");
            await VerifyTwoProcesses(copy, other);

            using var hands = JsonDocument.Parse("{\"P\":2,\"p\":3,\"R\":1}");
            Check(CsaLiveBoardScreen.FormatHands(hands.RootElement, true).Contains("歩2", StringComparison.Ordinal) &&
                CsaLiveBoardScreen.FormatHands(hands.RootElement, false) == "歩3", "CSA live view preserves ownership of captured pieces");
            Console.WriteLine("PASS: concurrent remote sessions, independent stop/view lifetime, stale-write protection, isolated lobby profiles, two live processes");
        }
        finally
        {
            // Only this unique, resolved temporary directory is owned by the test.
            if (!Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test directory");
            Directory.Delete(root, recursive: true);
        }
    }
    private static async Task VerifyTwoProcesses(string first, string second)
    {
        Process Start(string path)
        {
            var info = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location); info.ArgumentList.Add("--lobby-profile-fixture"); info.ArgumentList.Add(path);
            return Process.Start(info)!;
        }
        using var a = Start(first); using var b = Start(second);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            using var one = JsonDocument.Parse((await a.StandardOutput.ReadLineAsync(timeout.Token))!);
            using var two = JsonDocument.Parse((await b.StandardOutput.ReadLineAsync(timeout.Token))!);
            Check(one.RootElement.GetProperty("pid").GetInt32() != two.RootElement.GetProperty("pid").GetInt32() &&
                one.RootElement.GetProperty("root").GetString() == first && two.RootElement.GetProperty("root").GetString() == second,
                "Two concurrent lobby processes must resolve separate data directories");
            await a.StandardInput.WriteLineAsync("quit"); await a.StandardInput.FlushAsync(); await a.WaitForExitAsync(timeout.Token);
            Check(a.ExitCode == 0 && !b.HasExited, "Closing one instance must not terminate the other");
            await b.StandardInput.WriteLineAsync("quit"); await b.StandardInput.FlushAsync(); await b.WaitForExitAsync(timeout.Token);
            Check(b.ExitCode == 0, "The remaining instance shuts down independently");
        }
        finally
        {
            if (!a.HasExited) { a.Kill(entireProcessTree: true); await a.WaitForExitAsync(); }
            if (!b.HasExited) { b.Kill(entireProcessTree: true); await b.WaitForExitAsync(); }
        }
    }
    private static void ExpectIOException(Action action) { try { action(); } catch (IOException) { return; } throw new InvalidOperationException("Expected a concurrent-write conflict"); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
