namespace OasisShogi.Connectors.Csa.Gui;

using System.Diagnostics;
using GameOasis.Shared.EngineSelector;
using Microsoft.Xna.Framework;
using OasisShogi.Connectors.Csa.Application;

public sealed partial class CsaConnectorGuiModule
{
    private readonly EngineProtocolHistory _csaEngineProtocols = new("USI");
    private sealed record CsaProtocolCheck(CsaEngineCandidate Candidate, string Fingerprint, string? InspectId,
        long StartedAt, CancellationTokenSource Cancellation, Task<EngineProtocolCheckResult> Task);
    private CsaProtocolCheck? _csaProtocolCheck;
    private static Rectangle ProtocolCheckCancelBounds => new(839, 577, 242, 58);

    private void DrawCsaEngineProtocolDialog(Point mouse)
    {
        if (_csaProtocolCheck is not { } check) return;
        var elapsed = Stopwatch.GetElapsedTime(check.StartedAt);
        var elapsedText = $"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        var cancelling = check.Cancellation.IsCancellationRequested;
        var draw = _host.Drawing();
        draw.Begin();
        draw.FillRectangle(new(0, 0, 1920, 1080), new Color(0, 0, 0, 170));
        var bounds = new Rectangle(674, 352, 572, 316);
        draw.FillRectangle(bounds, new Color(19, 24, 31));
        draw.DrawRectangle(bounds, 2, new Color(116, 145, 146));
        draw.DrawFittedText(cancelling ? "中止中…" : "USI の応答を待っています", new(714, 388, 492, 42), Color.White, .48f);
        draw.DrawFittedText(elapsedText, new(839, 460, 242, 62), new Color(147, 244, 200), .65f);
        draw.DrawButton(ProtocolCheckCancelBounds, "中止", false, draw.ToVirtualPoint(mouse), !cancelling, .46f);
        draw.End();
    }

    private void BeginCsaEngineProtocolCheck(CsaEngineCandidate candidate)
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
        _csaProtocolCheck = new(candidate, fingerprint, inspectId, Stopwatch.GetTimestamp(),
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
            state.Message = "USI の確認を中止しました。";
            if (_csaEngineSelection is { } current) current.Session.StatusMessage = state.Message;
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

    }
}
