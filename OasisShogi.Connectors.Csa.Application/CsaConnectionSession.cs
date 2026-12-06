namespace OasisShogi.Connectors.Csa.Application;

using System.Text.Json;
using GameOasis.Shared.EngineSelector;
using KifuwarabeGo2026.GameOasis.Application.Profiles;

public sealed class CsaConnectionSession
{
    public CsaConnectionCatalog Catalog { get; }
    public bool IsConnection { get; private set; }
    public bool IsEditing { get; private set; }
    public int SelectedIndex { get; private set; }
    public int Page => SelectedIndex / 5;
    public global::GameOasis.Shared.UniversalForms.FormDraft? EditingForm { get; private set; }
    public string[] Draft => EditingForm?.Values ?? [];
    public int? ActiveField { get; set; }
    public string Message { get; set; } = "";
    public CsaConnectionProfile? Selected => Catalog.Profiles.ElementAtOrDefault(SelectedIndex);
    private string? _editId;
    private CsaConnectionProfile? _editTemplate;
    private bool _entrySelectionInitialized;
    public IReadOnlyList<EntryProfile> Entries { get; private set; } = [];
    private IReadOnlyList<EngineRegistration> _engines = [];
    public IReadOnlyList<EngineRegistration> RegisteredEngines => _engines;
    private IReadOnlyList<ClientIdentityProfile> _identities = [];
    public string SelectedEntryId { get; private set; } = "";
    public string SelectedIdentityId { get; private set; } = "";
    public EntryProfile? Entry => Entries.FirstOrDefault(entry => entry.Id == SelectedEntryId);
    public EngineRegistration? Engine => _engines.FirstOrDefault(engine => engine.Id == Entry?.EngineProfileId);
    public IReadOnlyList<ClientIdentityProfile> Identities => Entry is null ? [] : _identities.Where(identity => Entry.ClientIdentityProfileIds.Contains(identity.Id) &&
        (string.IsNullOrEmpty(identity.ConnectionProfileId) || identity.ConnectionProfileId == Selected?.Id)).ToArray();
    public ClientIdentityProfile? Identity => Identities.FirstOrDefault(identity => identity.Id == SelectedIdentityId);
    public string EntryLabel => Entry?.DisplayName ?? (Selected?.ImportedEngine is not null ? "取り込んだ設定のエンジン" : "エントリーを選択してください");
    public string EngineLabel => Engine?.DisplayName ?? Selected?.ImportedEngine ?? "未選択";
    public string LoginLabel => Identity?.LoginName ?? Selected?.Username ?? "";
    public string IdentityLabel => Identity?.DisplayName ?? "接続先に保存したログイン情報";
    public CsaConnectionSession(string? catalogPath = null) => Catalog = new(catalogPath);

    public void SetRegistrations(IEnumerable<EntryProfile> entries, IEnumerable<EngineRegistration> engines, IEnumerable<ClientIdentityProfile> identities)
    {
        _engines = engines.Select(engine => engine.ToRegistration()).ToArray();
        Entries = entries.Where(entry => entry.Kind == EntryProfileKind.Computer && _engines.Any(engine => engine.Id == entry.EngineProfileId)).Select(entry => entry.Clone()).ToArray();
        _identities = identities.Select(identity => identity.Clone()).ToArray();
        if (!_entrySelectionInitialized || (SelectedEntryId.Length > 0 && !Entries.Any(entry => entry.Id == SelectedEntryId))) SelectedEntryId = Entries.FirstOrDefault()?.Id ?? "";
        _entrySelectionInitialized = true;
        if (!Identities.Any(identity => identity.Id == SelectedIdentityId)) SelectedIdentityId = "";
    }
    public void Select(int index) { if (index >= 0 && index < Catalog.Profiles.Count) { SelectedIndex = index; SelectedIdentityId = ""; } }
    public void ChangePage(int delta) => Select(Math.Clamp(Page + delta, 0, Math.Max(0, (Catalog.Profiles.Count - 1) / 5)) * 5);
    public void EnterConnection() { if (Selected is null) return; IsConnection = true; Message = ""; }
    public void Back() { if (IsEditing) { IsEditing = false; ActiveField = null; } else IsConnection = false; }
    public bool SelectEntry(string id)
    {
        if (id.Length == 0 ? Selected?.ImportedEngine is null : !Entries.Any(entry => entry.Id == id)) return false;
        if (SelectedEntryId != id) { SelectedEntryId = id; SelectedIdentityId = ""; }
        return true;
    }
    public void CycleEntry(int delta)
    {
        if (Entries.Count == 0) return;
        var index = Entries.ToList().FindIndex(entry => entry.Id == SelectedEntryId);
        // An imported engine remains an explicit selectable option, never replacing a registered entry silently.
        var count = Entries.Count + (Selected?.ImportedEngine is null ? 0 : 1);
        if (index < 0) index = Entries.Count;
        index = (index + delta + count) % count;
        SelectedEntryId = index == Entries.Count ? "" : Entries[index].Id; SelectedIdentityId = "";
    }
    public void CycleIdentity()
    {
        var choices = Identities; var index = choices.ToList().FindIndex(identity => identity.Id == SelectedIdentityId);
        SelectedIdentityId = index + 1 >= choices.Count ? "" : choices[index + 1].Id;
    }
    public void BeginEdit(bool add, bool duplicate = false)
    {
        var profile = add ? new CsaConnectionProfile() : Selected;
        if (profile is null) return;
        _editId = add || duplicate ? null : profile.Id;
        _editTemplate = profile;
        EditingForm = new(UniversalForms.CsaDestinationForm.Definition, [profile.DisplayName + (duplicate ? " Copy" : ""), profile.Host, profile.Port.ToString(), profile.Username, profile.Password,
            profile.Note, profile.ConnectTimeoutSeconds.ToString(), profile.ResponseTimeoutSeconds.ToString()]);
        IsEditing = true; ActiveField = null; Message = "";
    }
    public void SaveEdit()
    {
        if (!IsEditing || Draft.Length != 8) return;
        if (EditingForm!.Validate() is { } error) throw new InvalidDataException(error);
        if (!int.TryParse(Draft[2], out var port) || !int.TryParse(Draft[6], out var connect) || !int.TryParse(Draft[7], out var response))
            throw new InvalidDataException("ポートとタイムアウトは整数で入力してください。");
        var previous = _editId is null ? null : Catalog.Profiles.FirstOrDefault(profile => profile.Id == _editId);
        var profile = (previous ?? _editTemplate ?? new CsaConnectionProfile()) with
        { Id = previous?.Id ?? Guid.NewGuid().ToString("N"), DisplayName = Draft[0].Trim(), Host = Draft[1].Trim(), Port = port, Username = Draft[3].Trim(), Password = Draft[4], Note = Draft[5],
            ConnectTimeoutSeconds = connect, ResponseTimeoutSeconds = response };
        profile.Validate();
        Catalog.Save(previous is null ? Catalog.Profiles.Append(profile) : Catalog.Profiles.Select(item => item.Id == previous.Id ? profile : item));
        Select(Catalog.Profiles.ToList().FindIndex(item => item.Id == profile.Id)); IsEditing = false; ActiveField = null; Message = "接続先を保存しました。";
    }
    public void Delete()
    {
        if (Selected is not { } selected) return;
        Catalog.Save(Catalog.Profiles.Where(profile => profile.Id != selected.Id)); SelectedIndex = Math.Clamp(SelectedIndex, 0, Math.Max(0, Catalog.Profiles.Count - 1));
        Message = "接続先を削除しました。エントリー登録は残っています。";
    }
    public void Import(string path)
    { var profile = Catalog.Import(path); Select(Catalog.Profiles.ToList().FindIndex(item => item.Id == profile.Id)); Message = "接続先を取り込みました。"; }

    public CsaRunConfiguration CreateRunConfiguration(bool play)
    {
        var selected = Selected ?? throw new InvalidDataException("接続先を選択してください。"); selected.Validate();
        var username = Identity?.LoginName ?? selected.Username; var password = Identity?.LoginPass ?? selected.Password;
        CsaConnectionProfile.ValidateCredentials(username, password);
        var engine = play ? Engine?.ExecutablePath ?? selected.ImportedEngine : "random";
        if (string.IsNullOrWhiteSpace(engine)) throw new InvalidDataException("登録済みエントリーを選択してください。");
        if (engine != "random")
            engine = new EngineLaunchConfiguration(engine, null, "").ResolveExecutable()
                ?? throw new FileNotFoundException("エンジンの実行ファイルが見つかりません。");
        var args = play ? Engine?.Arguments ?? selected.ImportedEngineArguments : "";
        var directory = play ? Engine?.WorkingDirectoryStr ?? selected.ImportedEngineWorkingDirectory : null;
        var options = play && Entry is not null ? new Dictionary<string, string>(Entry.EngineOptionOverrides) : new Dictionary<string, string>();
        foreach (var pair in options) if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Any(char.IsControl) || pair.Value.Any(char.IsControl))
            throw new InvalidDataException("USI オプションに改行や制御文字を含めることはできません。");
        return new(selected.Host, selected.Port, username, password, engine, args, directory, options, selected.ConnectTimeoutSeconds, selected.ResponseTimeoutSeconds);
    }
}

public sealed record CsaRunConfiguration(string Host, int Port, string Username, string Password, string Engine,
    string EngineArguments, string? EngineWorkingDirectory, Dictionary<string, string> EngineOptions, int ConnectTimeoutSeconds, int ResponseTimeoutSeconds)
{
    public string RecordDirectory { get; init; } = Path.Combine(KifuwarabeGo2026.GameOasis.Application.Runtime.LobbyDataDirectory.ModuleRoot("OasisShogi", "CsaConnector"), "Records");
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RequiresLaunchSettings => EngineArguments.Length > 0 || EngineOptions.Count > 0 ||
        (!string.IsNullOrEmpty(EngineWorkingDirectory) && !string.Equals(Path.GetFullPath(EngineWorkingDirectory), Path.GetDirectoryName(Path.GetFullPath(Engine)), StringComparison.OrdinalIgnoreCase));
    public override string ToString() => $"CSA {Host}:{Port} -> {Engine}";
    public string SaveTemporary(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".local.json");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, this, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }); return path;
    }
}
