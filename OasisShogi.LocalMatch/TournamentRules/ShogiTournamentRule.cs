namespace OasisShogi.LocalMatch.TournamentRules;
using System.Globalization;
using GameOasis.Shared.TournamentRules;
using GameOasis.Shared.UniversalForms;

public sealed record ShogiTournamentRule(string Id="shogi-standard",string DisplayName="将棋・10分＋秒読み10秒",
    string InitialPosition="Hirate",int MainTimeSeconds=600,int ByoyomiSeconds=10,int IncrementSeconds=0,int MoveLimit=512)
{
    public static TournamentRuleDefinition Definition {get;}=new("SHOGI TOURNAMENT RULES",FormResources.Load(typeof(ShogiTournamentRule).Assembly,"shogi.form.json"));
    public TournamentRuleEntry ToEntry()=>new(Id,new Dictionary<string,string>{["DisplayName"]=DisplayName,["InitialPosition"]=InitialPosition,
        ["MainTimeSeconds"]=MainTimeSeconds.ToString(CultureInfo.InvariantCulture),["ByoyomiSeconds"]=ByoyomiSeconds.ToString(CultureInfo.InvariantCulture),
        ["IncrementSeconds"]=IncrementSeconds.ToString(CultureInfo.InvariantCulture),["MoveLimit"]=MoveLimit.ToString(CultureInfo.InvariantCulture)});
    public static string? Validate(TournamentRuleEntry entry)
    {
        if(string.IsNullOrWhiteSpace(entry.Id))return "ルールIDがありません。";
        if(Definition.Properties.ValidateDraft(entry.Values) is {} error)return error;
        var rule=FromEntry(entry);
        if(rule.ByoyomiSeconds>0 && rule.IncrementSeconds>0)return "秒読みと加算時間は、どちらか一方を指定してください。";
        if(rule.MainTimeSeconds==0 && rule.ByoyomiSeconds==0)return "基本持ち時間または秒読みを指定してください。";
        return null;
    }
    public void Validate(){if(Validate(ToEntry()) is {} error)throw new FormatException(error);}
    public static ShogiTournamentRule FromEntry(TournamentRuleEntry entry)
    {var v=entry.Values;int N(string id)=>int.Parse(v[id],CultureInfo.InvariantCulture);return new(entry.Id,v["DisplayName"],v["InitialPosition"],N("MainTimeSeconds"),N("ByoyomiSeconds"),N("IncrementSeconds"),N("MoveLimit"));}
}
