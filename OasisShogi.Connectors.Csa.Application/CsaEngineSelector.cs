namespace OasisShogi.Connectors.Csa.Application;

using GameOasis.Shared.EngineSelector;
using GameOasis.Shared.UniversalForms;

/// <summary>Projects CSA entries into the common selector without activating an engine.</summary>
public sealed class CsaEngineSelector
{
    private readonly CsaConnectionSession connection;
    private readonly Dictionary<string, CsaEngineCandidate> candidates = new(StringComparer.Ordinal);
    public CsaEngineCandidate? SelectedCandidate => Session.Selected is { } entry ? candidates[entry.Id] : null;
    public EngineSelectorSession Session { get; } = new()
    {
        Title = "CSA SELECT ENGINE", CanManage = false, InspectUnavailable = true,
        EmptyMessage = "エントリー登録でエンジンを割り当ててください。"
    };
    private static readonly FormDefinition Properties = EngineSelectorForms.Properties([
        new FormField("Entry", "ENTRY", "string", ReadOnly: true),
        new FormField("Source", "SOURCE", "string", ReadOnly: true)]);

    public CsaEngineSelector(CsaConnectionSession connection, EngineProtocolHistory? history = null, string? inspectId = null)
    {
        this.connection = connection;
        history ??= new("USI");
        var choices = new List<(EngineSelectorEntry Entry, int Priority)>();
        Session.CanCheckProtocol = true;
        foreach (var entry in connection.Entries)
        {
            var engine = connection.RegisteredEngines.First(item => item.Id == entry.EngineProfileId);
            Add("entry/" + entry.Id, entry.Id, engine.DisplayName, entry.DisplayName,
                engine.GetLaunchConfiguration(), "登録済みエントリー", engine.Id, engine.GetConfirmedProtocols().Contains(CsaEngineProtocol.Id));
        }
        if (connection.Selected?.ImportedEngine is { } imported)
            Add("imported/" + connection.Selected.Id, "", "取り込んだ設定のエンジン", "取り込んだ設定",
                new(imported, connection.Selected.ImportedEngineWorkingDirectory, connection.Selected.ImportedEngineArguments), "接続先から取り込み");
        var ordered = choices.OrderBy(item => item.Priority).Select(item => item.Entry).ToList();
        var inUse = ordered.FindIndex(item => candidates[item.Id].EntryId == connection.SelectedEntryId);
        var selected = inspectId is null ? inUse : ordered.FindIndex(item => item.Id == inspectId);
        Session.Synchronize(ordered, selected, inspectId is null ? 0 : Math.Max(0, selected) / EngineSelectorSession.PageSize);
        Session.InUseIndex = inUse;

        void Add(string id, string entryId, string name, string entryName, EngineLaunchConfiguration launch,
            string source, string? engineId = null, bool confirmed = false)
        {
            candidates.Add(id, new(entryId, engineId, launch));
            var fingerprint = launch.GetFingerprint();
            confirmed |= launch.Executable == "random";
            var entry = new EngineSelectorEntry(id, name + " / " + entryName, history.Describe(fingerprint, confirmed), fingerprint is not null,
                Properties, new Dictionary<string, string>
                {
                    ["DisplayName"] = name, ["ExecutablePath"] = launch.Executable, ["WorkingDirectory"] = launch.Directory ?? "",
                    ["Arguments"] = launch.Arguments, ["Entry"] = entryName, ["Source"] = source
                });
            choices.Add((entry, history.Priority(fingerprint, confirmed)));
        }
    }

    public bool Accept(string id) => Session.Entries.Any(item => item.Id == id && item.CanSelect) &&
        candidates.TryGetValue(id, out var candidate) && connection.SelectEntry(candidate.EntryId);
}
