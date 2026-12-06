namespace OasisShogi.Connectors.Csa.Gui;

using GameOasis.Shared.EngineSelector;
using OasisShogi.Connectors.Csa.Application;

public sealed partial class CsaConnectorGuiModule
{
    private readonly EngineProtocolHistory _csaEngineProtocols = new("USI");
    private sealed record CsaProtocolCheck(CsaEngineCandidate Candidate, string Fingerprint, string? DestinationId,
        string? InspectId, bool StartAfter, CancellationTokenSource Cancellation, Task<EngineProtocolCheckResult> Task);
    private CsaProtocolCheck? _csaProtocolCheck;

    private void BeginCsaEngineProtocolCheck(CsaEngineCandidate candidate, bool startAfter = false)
    {
        if (_csaProtocolCheck is not null) return;
        if (candidate.Launch.GetFingerprint() is not { } fingerprint)
        {
            if (_csaUi is { } current) current.Message = "実行ファイルまたは作業フォルダーの設定を確認してください。";
            return;
        }
        var cancellation = new CancellationTokenSource();
        var inspectId = _csaEngineSelection?.Session.Selected?.Id;
        if (_csaEngineSelection is { } selector) selector.Session.IsLoading = true;
        if (_csaUi is { } state) state.Message = "USI を確認中…";
        _csaProtocolCheck = new(candidate, fingerprint, _csaUi?.Selected?.Id, inspectId, startAfter,
            cancellation, Task.Run(() => CsaEngineProtocol.CheckAsync(candidate.Launch, cancellation.Token)));
    }

    private void CompleteCsaEngineProtocolCheck()
    {
        if (_csaProtocolCheck is not { } check || !check.Task.IsCompleted) return;
        _csaProtocolCheck = null;
        var canceled = check.Cancellation.IsCancellationRequested;
        check.Cancellation.Dispose();
        if (_csaEngineSelection is { } selector) selector.Session.IsLoading = false;
        if (check.Task.IsFaulted) _ = check.Task.Exception;
        if (_csaUi is not { } state) return;
        if (canceled)
        {
            if (state.Message == "USI を確認中…") state.Message = "";
            return;
        }

        var result = check.Task.IsCompletedSuccessfully ? check.Task.Result : new(false, "エンジンの確認を完了できませんでした。");
        if (check.Candidate.Launch.GetFingerprint() != check.Fingerprint)
        {
            state.Message = "起動条件が変わりました。もう一度確認してください。";
            if (check.InspectId is { } staleId && _csaEngineSelection is not null)
            {
                OpenCsaEngineSelector(staleId);
                if (_csaEngineSelection is { } refreshed) refreshed.Session.StatusMessage = state.Message;
            }
            return;
        }
        _csaEngineProtocols.Record(check.Fingerprint, result);
        state.Message = result.Confirmed ? "USI の応答を確認しました。" : result.Message;
        if (result.Confirmed && check.Candidate.EngineId is { } engineId && _host.ConfirmEngineProtocol is { } remember)
        {
            try
            {
                if (!remember(engineId, CsaEngineProtocol.Id, check.Fingerprint))
                    state.Message = "起動条件が変わりました。確認結果を登録していません。";
            }
            catch (Exception error) when (CsaUiError(error))
            {
                state.Message = "USI を確認しましたが、結果を保存できませんでした。";
            }
        }

        if (check.InspectId is { } selectedId && _csaEngineSelection is not null)
        {
            OpenCsaEngineSelector(selectedId);
            if (_csaEngineSelection is { } updated) updated.Session.StatusMessage = state.Message;
        }
        if (result.Confirmed && check.StartAfter && _isCsaConnectorOpen && _csaEngineSelection is null &&
            state.Selected?.Id == check.DestinationId && state.SelectedEntryId == check.Candidate.EntryId)
        {
            try
            {
                var settings = state.CreateRunConfiguration(true);
                var launch = new EngineLaunchConfiguration(settings.Engine, settings.EngineWorkingDirectory, settings.EngineArguments);
                if (launch.GetFingerprint() == check.Fingerprint) StartCsaOperation(true, verifiedForStart: true);
            }
            catch (Exception error) when (CsaUiError(error)) { state.Message = error.Message; }
        }
    }
}
