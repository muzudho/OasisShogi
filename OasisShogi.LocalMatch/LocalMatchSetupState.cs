namespace OasisShogi.LocalMatch;

/// <summary>Keeps player handles separate from registered engines and their entry options.</summary>
public sealed class LocalMatchSetupState
{
    public LocalMatchSettings Settings {get;private set;}
    public List<LocalEngine> Candidates {get;}
    public LocalMatchSetupState(LocalMatchSettings settings,IEnumerable<LocalEngine>? candidates=null)
    {
        settings.Validate();Settings=settings;
        Candidates=(candidates??[]).Concat([new LocalEngine(),settings.Black,settings.White,LocalEngine.Human()]).Distinct().ToList();
    }
    public string Handle(bool sente)=>sente?Settings.BlackDisplayName:Settings.WhiteDisplayName;
    public LocalEngine Player(bool sente)=>sente?Settings.Black:Settings.White;
    public void SetHandle(bool sente,string? handle)
    {
        var existing=sente?Settings.BlackHandle:Settings.WhiteHandle;
        if(existing is null && handle==Handle(sente))return;
        Settings=sente?Settings with{BlackHandle=handle}:Settings with{WhiteHandle=handle};
    }
    public void Select(bool sente,int candidate)
    {
        var player=Candidates[candidate];player.Validate();
        Settings=sente?Settings with{Black=player}:Settings with{White=player};
    }
    public void SetRules(TournamentRules.ShogiTournamentRule rules)=>Settings=Settings with{Rule=rules};
    public LocalMatchSettings Accept(){Settings.Validate();return Settings;}
}
