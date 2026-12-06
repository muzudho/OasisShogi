namespace KifuwarabeGo2026.Tests.GameOasis.Gui.Portability;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using KifuwarabeGo2026.GameOasis.Application.Profiles;
using OasisShogi.Connectors.Csa.Application;
using OasisGo.Connectors.Cgos.Gui;
using OasisShogi.Connectors.Csa.Gui;

internal static class ConnectorModuleChecks
{
    public static void Run()
    {
        foreach (var module in new[] { typeof(ICgosGuiPresentation).Assembly, typeof(CsaConnectorScreens).Assembly, typeof(CsaConnectionCatalog).Assembly })
            Check(!module.GetReferencedAssemblies().Any(reference => reference.Name == "KifuwarabeGo2026.GameOasis.Gui"), "Connector modules must not depend on the host GUI");
        Check(typeof(OasisGo.Connectors.Cgos.Application.CgosConnectionProfile).Assembly.GetName().Name == "OasisGo.Connectors.Cgos.Application", "CGOS profile ownership");
        var directory = Path.Combine(Path.GetTempPath(), "Oasis-connector-modules-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "connections.local.json");
            var session = new CsaConnectionSession(path);
            Check(session.Catalog.Profiles.Count == 1 && session.Selected!.DisplayName == "Floodgate" &&
                session.Selected.Host == "wdoor.c.u-tokyo.ac.jp" && session.Selected.Port == 4081 && session.Selected.Username == "KifuwarabeMaple", "First use registers Floodgate");
            Check(!session.Selected!.ToString().Contains(session.Selected.Password, StringComparison.Ordinal), "Profile diagnostics redact credentials");
            session.Delete();
            Check(new CsaConnectionSession(path).Catalog.Profiles.Count == 0, "Removed Floodgate must not return on restart");
            for (var i = 0; i < 20; i++)
            {
                session.BeginEdit(true); session.Draft[0] = "Mock CSA"; session.Draft[1] = "127.0.0.1"; session.Draft[2] = "4081";
                session.Draft[3] = "fixture"; session.Draft[4] = "fixture-only"; session.SaveEdit();
                var id = session.Selected!.Id; session.BeginEdit(false); session.Draft[5] = "updated"; session.SaveEdit();
                Check(session.Selected!.Id == id && session.Selected.Note == "updated", "Editing preserves destination identity");
                session.BeginEdit(false, true); session.SaveEdit(); Check(session.Catalog.Profiles.Count == 2 && session.Selected!.Id != id, "Duplicate has independent identity");
                session.Delete(); session.Delete();
            }
            session.BeginEdit(true); session.SaveEdit();
            var before = File.ReadAllText(path); session.BeginEdit(false); session.Draft[2] = "70000";
            Expect<InvalidDataException>(() => session.SaveEdit()); Check(File.ReadAllText(path) == before, "Invalid edits do not corrupt the stored catalog"); session.Back();

            var importedPath = Path.Combine(directory, "old.local.json");
            File.WriteAllText(importedPath, JsonSerializer.Serialize(new { host = "127.0.0.1", port = 4081, username = "fixture", password = "fixture-only",
                engine = "random", connectTimeoutSeconds = 8, responseTimeoutSeconds = 12 }));
            session.Import(importedPath); Check(session.Selected!.ImportedEngine == "random" && session.Selected.ConnectTimeoutSeconds == 8, "Legacy JSON import");
            session.BeginEdit(false, true); session.SaveEdit(); Check(session.Selected!.ImportedEngine == "random", "Duplicating an imported destination retains its engine fallback");
            var destinationId = session.Selected!.Id;
            var engine = new EngineRegistration { Id = "maple", DisplayName = "Maple", ExecutablePath = Environment.ProcessPath!, WorkingDirectoryStr = directory, Arguments = "--engine-test" };
            var entry = new EntryProfile { Id = "maple-entry", DisplayName = "Maple entry", Kind = EntryProfileKind.Computer, EngineProfileId = engine.Id,
                EngineOptionOverrides = new() { ["Threads"] = "3" }, ClientIdentityProfileIds = ["csa-identity", "other-identity"] };
            var identities = new[] {
                new ClientIdentityProfile { Id = "csa-identity", DisplayName = "CSA identity", ConnectionProfileId = destinationId, LoginName = "entry_fixture", LoginPass = "entry-only" },
                new ClientIdentityProfile { Id = "other-identity", ConnectionProfileId = "another-server", LoginName = "wrong", LoginPass = "wrong-only" } };
            session.SetRegistrations([entry], [engine], identities); session.EnterConnection();
            Check(session.Identities.Count == 1, "Credentials are scoped to the selected destination"); session.CycleIdentity();
            var play = session.CreateRunConfiguration(true);
            Check(play.Engine == engine.ExecutablePath && play.EngineArguments == "--engine-test" && play.EngineWorkingDirectory == directory && play.EngineOptions["Threads"] == "3" &&
                play.Username == "entry_fixture" && play.Password == "entry-only", "Registered entry launch information and scoped identity reach the CSA configuration");
            Check(play.RequiresLaunchSettings && !play.ToString().Contains("entry-only", StringComparison.Ordinal), "Capabilities and safe diagnostics");
            var generated = play.SaveTemporary(directory);
            using (var document = JsonDocument.Parse(File.ReadAllText(generated)))
                Check(document.RootElement.GetProperty("engineArguments").GetString() == "--engine-test", "Generated runtime JSON preserves launch arguments");
            var probe = session.CreateRunConfiguration(false);
            Check(probe.Engine == "random" && probe.EngineArguments.Length == 0 && probe.EngineOptions.Count == 0, "Connection check does not launch the selected engine");
            var selection = new CsaEngineSelector(session);
            Check(selection.Session.Entries.Count == 2 && !selection.Session.CanManage && selection.Session.CanUse, "CSA uses common engine selector with entry and imported choices");
            var originalEntry = session.SelectedEntryId;
            var originalIdentity = session.SelectedIdentityId;
            var importedId = "imported/" + session.Selected!.Id;
            var importedIndex = selection.Session.Entries.ToList().FindIndex(item => item.Id == importedId);
            selection.Session.Inspect(importedIndex);
            Check(session.SelectedEntryId == originalEntry && session.SelectedIdentityId == originalIdentity, "Inspecting CSA choices does not commit or change identity");
            Check(selection.Accept(importedId) && session.Entry is null && session.SelectedIdentityId.Length == 0 && session.CreateRunConfiguration(true).Engine == "random", "USE selects the imported engine explicitly");
            Check(selection.Accept("entry/" + entry.Id) && session.Entry?.Id == entry.Id && session.CreateRunConfiguration(true).EngineOptions["Threads"] == "3", "USE preserves entry option association");
            var missing = new EngineRegistration { Id = "missing", DisplayName = "Missing", ExecutablePath = Path.Combine(directory, "missing.exe") };
            var unavailable = new EntryProfile { Id = "missing-entry", Kind = EntryProfileKind.Computer, EngineProfileId = missing.Id };
            session.SetRegistrations([entry, unavailable], [engine, missing], identities);
            selection = new CsaEngineSelector(session);
            Check(!selection.Accept("entry/missing-entry") && session.SelectedEntryId == entry.Id, "Missing CSA executable cannot be accepted");
            Check(selection.Session.Entries.All(item => !item.Values.Values.Contains("entry-only")), "Engine selector properties exclude login secrets");
            Check(global::OasisShogi.Connectors.Csa.Gui.CsaConnectorScreens.Hit(new Microsoft.Xna.Framework.Point(1400, 440), session, false, false) == global::OasisShogi.Connectors.Csa.Gui.CsaCommand.SelectEngine &&
                global::OasisShogi.Connectors.Csa.Gui.CsaConnectorScreens.Hit(new Microsoft.Xna.Framework.Point(1400, 440), session, true, false) == global::OasisShogi.Connectors.Csa.Gui.CsaCommand.None, "CSA selector button is unavailable while connected");
            session.SetRegistrations([], [], identities);
            selection = new CsaEngineSelector(session);
            Check(selection.Session.Entries.Count == 1 && selection.Accept(importedId), "Imported-only CSA configuration remains selectable");
            session.SetRegistrations([entry], [engine], identities);
            session.SelectEntry(entry.Id);
            session.CycleEntry(1); session.SetRegistrations([entry], [engine], identities);
            Check(session.Entry is null && session.CreateRunConfiguration(true).Engine == "random", "Explicit imported-engine choice survives refresh");
            session.Back(); session.SetRegistrations([entry], [engine], identities);
            Check(session.Catalog.Profiles.All(profile => profile.Password != "entry-only"), "Runtime identity does not overwrite destination credentials");
            Console.WriteLine("PASS: connector module boundaries, Floodgate defaults, destination CRUD/import, entry/identity selection, private runtime settings");
        }
        finally
        {
            // This test owns the unique temporary directory and every file directly inside it.
            foreach (var file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Expect<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }
}
