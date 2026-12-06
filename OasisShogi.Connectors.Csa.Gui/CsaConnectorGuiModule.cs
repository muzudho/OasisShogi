namespace OasisShogi.Connectors.Csa.Gui;
using GameOasis.Shared.Gui.Connectors;
using GameOasis.Shared.Connectors;
using GameOasis.Shared.Gui.EngineSelector;
using GameOasis.Shared.EngineSelector;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using OasisShogi.Connectors.Csa.Application;
using KifuwarabeGo2026.GameOasis.Application.Profiles;
using StationeryUI.MonoGame.Controls;
using System.Text.Json;

/// <summary>External GUI entry point; the platform supplies only neutral services.</summary>
public sealed partial class CsaConnectorGuiModule : IConnectorGuiModule
{
    private ConnectorGuiContext _host = null!;
    private const string Csa = "csa";
    public string Id => "io.github.muzudho.oasisshogi.connectors.csa";
    public string Title => "CSA コネクター";
    public string Caption => "将棋エンジンをCSAサーバーへ接続";
    public bool IsOpen => _isCsaConnectorOpen;
    public bool IsRunning => _csaConnectorProcess.IsRunning;
    public string ScreenPath => _csaWatching ? "Connectors/CSA/Watch" : _csaEngineSelection is not null ? "Connectors/CSA/SelectEngine" : _csaUi?.IsEditing == true ? "Connectors/CSA/EditDestination" : "Connectors/CSA/Connection";
    public string Breadcrumb => "LOBBY > CSA > " + (_csaWatching ? "WATCH" : _csaEngineSelection is not null ? "SELECT ENGINE" : "CONNECT");
    public IReadOnlyList<ConnectorProfileFile> ProfileFiles => [new(CsaConnectionCatalog.DefaultPath, "CsaConnector/connections.local.json")];
    public void Initialize(ConnectorGuiContext context)
    {
        _host=context;
        context.RegisterConnection(Csa,CsaActivity,async()=>{_csaConnectorProcess.Stop();while(_csaConnectorProcess.IsRunning)await Task.Delay(40).ConfigureAwait(false);},()=>{_csaProtocolCheck?.Cancellation.Cancel();_csaConnectorProcess.Dispose();CleanupCsaRunConfiguration();});
    }
    public void Open()=>OpenCsaConnector();
    public void Hide(){_csaProtocolCheck?.Cancellation.Cancel();EndCsaField();CloseCsaEngineSelector();_csaWatching=false;_isCsaConnectorOpen=false;}
    public bool OpenConnection(string id,bool watch)
    {
        if(id!=Csa)return false;
        OpenCsaConnector(false);_csaUi?.EnterConnection();_csaWatching=watch;return true;
    }
    public void Click(Point point)=>HandleCsaConnectorClick(point);
    public void Draw(Point mouse)=>DrawCsaConnector(mouse);
    public void UpdateKeyboard(KeyboardState keyboard,GameTime time,bool acceptsInput)=>UpdateCsaConnectorKeyboard(keyboard,time,acceptsInput);
    public bool TryInputCharacter(char value)=>TryInputCsaCharacter(value);
    private static bool IsShiftDown(KeyboardState keyboard)=>keyboard.IsKeyDown(Keys.LeftShift)||keyboard.IsKeyDown(Keys.RightShift);
    private void OpenCsaGameServerSelector()
    {
        _csaUi??=new CsaConnectionSession();var state=_csaUi;if(state.IsEditing)state.Back();var selectedId=state.Selected?.Id;
        var catalog=new OasisShogi.Connectors.Csa.Application.GameServerSelector.CsaGameServerCatalog(state.Catalog);
        _host.OpenServerSelector(catalog,selectedId,()=>_csaConnectorProcess.IsRunning,entry=>
        {
            if(_csaConnectorProcess.IsRunning && entry.Id!=selectedId)throw new InvalidOperationException("接続中は現在の接続先を選択してください。");
            state.Select(state.Catalog.Profiles.ToList().FindIndex(p=>p.Id==entry.Id));RefreshCsaRegistrations();state.EnterConnection();_isCsaConnectorOpen=true;_csaWatching=false;
        });
    }
    private readonly CsaConnectorProcess _csaConnectorProcess = new();
    private bool _isCsaConnectorOpen;
    private bool _csaWatching;
    private CsaEngineSelector? _csaEngineSelection;
    private EngineSelectorController? _csaEngineController;
    private CsaConnectionSession? _csaUi;
    private readonly TextBoxController _csaText = new(4096);
    private KeyboardState _previousCsaKeyboard;
    private bool _csaDeletePending;
    private string? _csaRunConfiguration;
    private static string CsaSessionDirectory => Path.Combine(Path.GetDirectoryName(CsaConnectionCatalog.DefaultPath)!, "Sessions", KifuwarabeGo2026.GameOasis.Application.Runtime.LobbyDataDirectory.InstanceId);

    private void OpenCsaConnector(bool selectServer=true)
    {
        try
        {
            CloseCsaEngineSelector();
            _csaUi ??= new CsaConnectionSession(); RefreshCsaRegistrations();
            if(selectServer)OpenCsaGameServerSelector();else _isCsaConnectorOpen = true;
            _host.Log("Opened CSA connector", _csaUi.IsConnection ? "connection" : "destinations");
        }
        catch (Exception error) when (CsaUiError(error)) { _host.ShowMessage(error.Message, "CSA 接続先"); }
    }

    private void RefreshCsaRegistrations()
    {
        if (_csaConnectorProcess.IsRunning) return;
        _csaUi?.SetRegistrations(
            _host.Entries().Select(e => new EntryProfile { Id=e.Id, DisplayName=e.Name, Kind=e.IsComputer ? EntryProfileKind.Computer : EntryProfileKind.Human,
                EngineProfileId=e.EngineId, EngineOptionOverrides=new(e.Options), ClientIdentityProfileIds=e.IdentityIds.ToList() }),
            _host.Engines().Select(ToRegistration),
            _host.Identities().Select(e => new ClientIdentityProfile { Id=e.Id, DisplayName=e.Name, ConnectionProfileId=e.DestinationId ?? "", LoginName=e.Login, LoginPass=e.Password }));
    }

    private void HandleCsaConnectorClick(Point point)
    {
        if (_csaUi is not { } state) return;
        if (_csaEngineController is { } selector) { if (!_csaConnectorProcess.IsRunning) selector.Click(point); return; }
        if (_csaWatching)
        {
            if (CsaLiveBoardScreen.Lobby.IsHit(point)) _host.ReturnToLobby();
            else if (CsaLiveBoardScreen.Back.IsHit(point)) _csaWatching = false;
            return;
        }
        RefreshCsaRegistrations();
        if (state.IsEditing)
        {
            var field = global::GameOasis.Shared.Gui.UniversalForms.UniversalFormEditor.Hit(
                OasisShogi.Connectors.Csa.Application.UniversalForms.CsaDestinationForm.Definition,
                i=>new(default,CsaConnectorScreens.Field(i)),point);
            if (field is { } selected) { BeginCsaField(selected); return; }
        }
        EndCsaField();
        try
        {
            if (!state.IsConnection && !state.IsEditing && !_csaConnectorProcess.IsRunning && !_csaDeletePending)
                for (var row = 0; row < 5; row++) if (CsaConnectorScreens.Row(row).Contains(point)) { state.Select(state.Page * 5 + row); return; }
            var command = CsaConnectorScreens.Hit(point, state, _csaConnectorProcess.IsRunning, _csaDeletePending);
            switch (command)
            {
                case CsaCommand.Lobby: _host.ReturnToLobby(); break;
                case CsaCommand.Watch:
                    if (_csaConnectorProcess.State is not null) _csaWatching = true;
                    else state.Message = "対局データを待っています。接続・対局の開始後に表示できます。";
                    break;
                case CsaCommand.Back:
                    if (state.IsConnection) {state.Back();OpenCsaGameServerSelector();} else if(state.IsEditing)state.Back();else _isCsaConnectorOpen = false;
                    break;
                case CsaCommand.Add: state.BeginEdit(true); break;
                case CsaCommand.Edit: state.BeginEdit(false); break;
                case CsaCommand.Duplicate: state.BeginEdit(false, true); break;
                case CsaCommand.Delete: _csaDeletePending = state.Selected is not null; break;
                case CsaCommand.ConfirmDelete: state.Delete(); _csaDeletePending = false; break;
                case CsaCommand.CancelDelete: _csaDeletePending = false; break;
                case CsaCommand.Save: state.SaveEdit(); break;
                case CsaCommand.Discard: state.Back(); break;
                case CsaCommand.Previous: state.ChangePage(-1); break;
                case CsaCommand.Next: state.ChangePage(1); break;
                case CsaCommand.Connect: state.EnterConnection(); break;
                case CsaCommand.SelectEngine: OpenCsaEngineSelector(); break;
                case CsaCommand.Identity: state.CycleIdentity(); break;
                case CsaCommand.Stop: _csaConnectorProcess.Stop(); break;
                case CsaCommand.Check: StartCsaOperation(false); break;
                case CsaCommand.Play: StartCsaOperation(true); break;
                case CsaCommand.Import:
                    var path = _host.OpenFile("Import CSA configuration", ["*.local.json"]);
                    if (path is not null) state.Import(path);
                    break;
            }
            if (command != CsaCommand.None) _host.Log("CSA connector action", command.ToString());
        }
        catch (Exception error) when (CsaUiError(error)) { state.Message = error.Message; _host.Log("CSA connector action failed", error.GetType().Name); }
    }

    private static EngineRegistration ToRegistration(ConnectorEngine engine)
    {
        return new EngineRegistration
        {
            Id = engine.Id, DisplayName = engine.Name, ExecutablePath = engine.Executable,
            WorkingDirectoryStr = engine.Directory ?? "", Arguments = engine.Arguments,
            VerifiedEngineProtocols = engine.VerifiedEngineProtocols is { } protocols ? new(protocols) : null
        };
    }

    private void OpenCsaEngineSelector(string? inspectId = null)
    {
        if (_csaUi is null || _csaConnectorProcess.IsRunning) return;
        RefreshCsaRegistrations();
        _csaEngineSelection = new CsaEngineSelector(_csaUi, _csaEngineProtocols, inspectId);
        _csaEngineController = new EngineSelectorController(_csaEngineSelection.Session);
        _csaEngineSelection.Session.IsLoading = _csaProtocolCheck is not null;
        _csaEngineController.Closed += CloseCsaEngineSelector;
        _csaEngineController.CommandRequested += command =>
        {
            if (command == EngineSelectorCommand.CheckProtocol && _csaEngineSelection?.SelectedCandidate is { } candidate)
                BeginCsaEngineProtocolCheck(candidate);
        };
        _csaEngineController.Accepted += choice =>
        {
            if (!_csaConnectorProcess.IsRunning && _csaEngineSelection?.Accept(choice.Id) == true) CloseCsaEngineSelector();
        };
    }
    private void CloseCsaEngineSelector()
    {
        if (_csaEngineSelection is not null) _csaProtocolCheck?.Cancellation.Cancel();
        _csaEngineController = null;
        _csaEngineSelection = null;
    }
    private void StartCsaOperation(bool play, bool verifiedForStart = false)
    {
        if (_csaProtocolCheck is not null || _csaUi is not { } state || !_host.CanStart(Csa)) return;
        var registered = _host.FindConnector("CSA") ?? throw new InvalidOperationException("CSA コネクターが登録されていません。");
        var current = KifuwarabeGo2026.GameOasis.Storage.ConnectorManifestFile.LoadForExecutable(registered.Executable);
        if (current.Id != registered.Id || current.Transport != registered.Transport) throw new InvalidDataException("コネクターが変更されています。再登録してください。");
        var settings = state.CreateRunConfiguration(play);
        if (play && !verifiedForStart)
        {

            var launch = new EngineLaunchConfiguration(settings.Engine, settings.EngineWorkingDirectory, settings.EngineArguments);
            if (settings.Engine != "random" && _csaEngineProtocols.Priority(launch.GetFingerprint(),
                state.Engine?.GetConfirmedProtocols().Contains(CsaEngineProtocol.Id) == true) != 0)
            {
                BeginCsaEngineProtocolCheck(new(state.SelectedEntryId, state.Engine?.Id, launch), startAfter: true);
                return;
            }
        }
        if (settings.RequiresLaunchSettings)
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(current.ManifestPath));
            if (!manifest.RootElement.TryGetProperty("capabilities", out var capabilities) ||
                !capabilities.EnumerateArray().Any(value => value.GetString() == "engine-launch-settings"))
                throw new InvalidDataException("引数・独自の作業フォルダー・USI オプションを使うには CSA Connector 1.1.0 以降へ更新してください。");
        }
        using var metadata = JsonDocument.Parse(File.ReadAllText(current.ManifestPath));
        var continuous = play && metadata.RootElement.TryGetProperty("capabilities", out var supported) &&
            supported.EnumerateArray().Any(value => value.GetString() == "continuous-play");
        CleanupCsaRunConfiguration();
        _csaRunConfiguration = settings.SaveTemporary(CsaSessionDirectory);
        try
        {
            state.Message = play && !continuous ? "単発対局：連続対局には対応版のコネクターへ更新してください。" : "";
            _csaConnectorProcess.Start(current, _csaRunConfiguration, continuous ? "play-continuous" : play ? "play" : "check");
            _host.Started(Csa, new("CSA", "将棋", $"{state.Selected!.DisplayName} ({settings.Host}:{settings.Port})", state.EntryLabel));
        }
        catch { CleanupCsaRunConfiguration(); throw; }
    }

    private void CleanupCsaRunConfiguration()
    {
        if (_csaRunConfiguration is not { } path || _csaConnectorProcess.IsRunning) return;
        // Only a file created by this UI session may be removed.
        var root = Path.GetFullPath(CsaSessionDirectory) + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _csaRunConfiguration = null;
    }

    private void BeginCsaField(int field)
    {
        EndCsaField(); if (_csaUi is not { IsEditing: true } state) return;
        state.ActiveField = field; _csaText.Begin(state.Draft[field]);
    }
    private void EndCsaField()
    {
        if (_csaUi?.ActiveField is { } field) { _csaUi.Draft[field] = _csaText.Text; _csaUi.ActiveField = null; }
        _csaText.Clear();
    }
    private void UpdateCsaConnectorKeyboard(KeyboardState keyboard, GameTime time, bool acceptsInput)
    {
        CleanupCsaRunConfiguration();
        CompleteCsaEngineProtocolCheck();
        if (!_isCsaConnectorOpen || _csaUi is not { } state || !acceptsInput) { _previousCsaKeyboard = keyboard; return; }
        if (keyboard.IsKeyDown(Keys.Escape) && _previousCsaKeyboard.IsKeyUp(Keys.Escape))
        {
            if (_csaEngineController is not null) CloseCsaEngineSelector();
            else if (_csaWatching) _csaWatching = false;
            else if (state.ActiveField is not null) EndCsaField();
            else if (_csaDeletePending) _csaDeletePending = false;
            else if(state.IsConnection){state.Back();OpenCsaGameServerSelector();} else if(state.IsEditing)state.Back();else _isCsaConnectorOpen = false;
        }
        else if (state.IsEditing && keyboard.IsKeyDown(Keys.Tab) && _previousCsaKeyboard.IsKeyUp(Keys.Tab))
        { var field = state.ActiveField ?? -1; BeginCsaField((field + (IsShiftDown(keyboard) ? 7 : 1) + 8) % 8); }
        else if (state.ActiveField is { } field)
        {
            var action = _csaText.HandleKeyboard(keyboard, _previousCsaKeyboard, time, _host.Clipboard, allowClipboardExport: field != 4);
            state.Draft[field] = _csaText.Text;
            if (action is TextBoxKeyboardAction.Commit or TextBoxKeyboardAction.Cancel) EndCsaField();
        }
        _previousCsaKeyboard = keyboard;
    }
    private bool TryInputCsaCharacter(char value)
    {
        if (!_isCsaConnectorOpen || _csaUi?.ActiveField is not { } field) return false;
        _csaText.TryInputCharacter(value); _csaUi.Draft[field] = _csaText.Text; return true;
    }
    private void DrawCsaConnector(Point mouse)
    {
        if (_csaEngineSelection is { } selection)
        {
            var draw = _host.Drawing(); draw.Begin(); _host.DrawBackground();
            EngineSelectorScreen.Draw(draw, selection.Session, draw.ToVirtualPoint(mouse)); draw.End(); return;
        }
        if (_csaWatching) { CsaLiveBoardScreen.Draw(_host.Drawing(), mouse, _csaConnectorProcess.State, _csaConnectorProcess.Status, _host.DrawBackground); return; }
        if (_csaUi is { } state) CsaConnectorScreens.Draw(_host.Drawing(), mouse, state,
            _csaConnectorProcess.IsRunning, _csaConnectorProcess.Status, _csaDeletePending, _csaText.CaretIndex, _csaConnectorProcess.LastRecordPath, _host.DrawBackground);
    }
    private static bool CsaUiError(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException or
        InvalidOperationException or ArgumentException or FormatException or JsonException;

    private ConnectorActivity CsaActivity()
    {
        var running = _csaConnectorProcess.IsRunning; var status = _csaConnectorProcess.Status;
        var moves = 0; var finished = false; var error = status.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase);
        var state = _csaConnectorProcess.State;
        if (state is { ValueKind: JsonValueKind.Object } value)
        {
            if (value.TryGetProperty("moveNumber", out var number) && number.ValueKind == JsonValueKind.Number) number.TryGetInt32(out moves);
            if (value.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object)
            { finished = true; error |= result.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String && code.GetString() == "error"; }
        }
        var phase = error ? "Error" : running && _csaConnectorProcess.WaitingForNext ? "Waiting" : finished ? "Finished" :
            running ? state is null ? "Waiting" : "Playing" : "Disconnected";
        return new(running, phase, status, moves, state is not null);
    }
}
