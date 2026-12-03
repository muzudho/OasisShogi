namespace OasisShogi.Connectors.Csa.Application;

using GameOasis.Shared.EngineSelector;
using GameOasis.Shared.UniversalForms;

/// <summary>Projects CSA entries into the common selector without activating an engine.</summary>
public sealed class CsaEngineSelector
{
    private readonly CsaConnectionSession connection;
    private readonly Dictionary<string, string> entryIds = new(StringComparer.Ordinal);
    public EngineSelectorSession Session { get; } = new()
    {
        Title = "CSA SELECT ENGINE", CanManage = false, InspectUnavailable = true,
        EmptyMessage = "エントリー登録でエンジンを割り当ててください。"
    };
    private static readonly FormDefinition Properties = EngineSelectorForms.Properties([
        new FormField("Entry", "ENTRY", "string", ReadOnly: true),
        new FormField("Source", "SOURCE", "string", ReadOnly: true)]);

    public CsaEngineSelector(CsaConnectionSession connection)
    {
        this.connection = connection;
        var choices = new List<EngineSelectorEntry>();
        foreach (var entry in connection.Entries)
        {
            var engine = connection.RegisteredEngines.First(item => item.Id == entry.EngineProfileId);
            Add("entry/" + entry.Id, entry.Id, engine.DisplayName, entry.DisplayName,
                engine.ExecutablePath, engine.WorkingDirectoryStr, engine.Arguments, "登録済みエントリー");
        }
        if (connection.Selected?.ImportedEngine is { } imported)
            Add("imported/" + connection.Selected.Id, "", "取り込んだ設定のエンジン", "取り込んだ設定", imported,
                connection.Selected.ImportedEngineWorkingDirectory, connection.Selected.ImportedEngineArguments, "接続先から取り込み");
        var selected = choices.FindIndex(item => entryIds[item.Id] == connection.SelectedEntryId);
        Session.Synchronize(choices, selected, Math.Max(0, selected) / EngineSelectorSession.PageSize);
        Session.InUseIndex = selected;

        void Add(string id, string entryId, string name, string entryName, string path, string? directory, string arguments, string source)
        {
            entryIds.Add(id, entryId);
            var exists = path == "random" || File.Exists(path);
            choices.Add(new(id, name + " / " + entryName, exists ? "USI は対局開始時に確認" : "実行ファイルが見つかりません", exists,
                Properties, new Dictionary<string, string>
                {
                    ["DisplayName"] = name, ["ExecutablePath"] = path, ["WorkingDirectory"] = directory ?? "",
                    ["Arguments"] = arguments, ["Entry"] = entryName, ["Source"] = source
                }));
        }
    }

    public bool Accept(string id) => Session.Entries.Any(item => item.Id == id && item.CanSelect) &&
        entryIds.TryGetValue(id, out var entryId) && connection.SelectEntry(entryId);
}
