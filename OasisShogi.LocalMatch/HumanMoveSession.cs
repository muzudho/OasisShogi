namespace OasisShogi.LocalMatch;

public sealed record HumanMoveRequest(bool Sente,int Ply,IReadOnlyList<string> LegalMoves)
{
    public Guid Id {get;}=Guid.NewGuid();
}

/// <summary>One pending human turn. A request ID prevents clicks from a previous turn being reused.</summary>
public sealed class HumanMoveSession
{
    private readonly object gate=new();
    private HumanMoveRequest? pending;
    private TaskCompletionSource<string>? completion;
    public HumanMoveRequest? Pending {get{lock(gate)return pending;}}
    public async Task<string> ReadAsync(HumanMoveRequest request,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var result=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(gate)
        {
            if(pending is not null)throw new InvalidOperationException("A human turn is already pending.");
            pending=request;completion=result;
        }
        using var stop=cancellation.Register(()=>
        {
            lock(gate)
            {if(pending?.Id==request.Id){pending=null;completion=null;result.TrySetCanceled(cancellation);}}
        });
        try{return await result.Task.ConfigureAwait(false);}
        finally{lock(gate){if(pending?.Id==request.Id){pending=null;completion=null;}}}
    }
    public bool TrySubmit(Guid requestId,string move)
    {
        lock(gate)
        {
            if(pending?.Id!=requestId || (move!="resign" && !pending.LegalMoves.Contains(move,StringComparer.Ordinal)))return false;
            var result=completion!;pending=null;completion=null;return result.TrySetResult(move);
        }
    }
}
