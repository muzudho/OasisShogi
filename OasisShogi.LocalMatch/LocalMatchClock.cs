namespace OasisShogi.LocalMatch;
using OasisShogi.LocalMatch.TournamentRules;

public sealed class LocalMatchClock
{
    private readonly ShogiTournamentRule rule;
    private readonly long[] remaining;
    public LocalMatchClock(ShogiTournamentRule rule){rule.Validate();this.rule=rule;remaining=[rule.MainTimeSeconds*1000L,rule.MainTimeSeconds*1000L];}
    public long Remaining(bool black)=>remaining[black?0:1];
    public long Budget(bool black)=>Remaining(black)+rule.ByoyomiSeconds*1000L;
    public string GoCommand=>rule.IncrementSeconds>0
        ?$"btime {remaining[0]} wtime {remaining[1]} binc {rule.IncrementSeconds*1000L} winc {rule.IncrementSeconds*1000L}"
        :$"btime {remaining[0]} wtime {remaining[1]} byoyomi {rule.ByoyomiSeconds*1000L}";
    public bool CompleteMove(bool black,long elapsedMilliseconds,bool addIncrement=true)
    {
        if(elapsedMilliseconds<0)throw new ArgumentOutOfRangeException(nameof(elapsedMilliseconds));
        if(elapsedMilliseconds>Budget(black)){remaining[black?0:1]=0;return false;}
        var side=black?0:1;remaining[side]=Math.Max(0,remaining[side]-elapsedMilliseconds)+(addIncrement?rule.IncrementSeconds*1000L:0);return true;
    }
}
