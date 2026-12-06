namespace OasisShogi.LocalMatch.TournamentRules;
using System.Text.Json;
using GameOasis.Shared.TournamentRules;

public sealed class ShogiTournamentRuleCatalog(string path):ITournamentRuleCatalog
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){WriteIndented=true};
    private string? snapshot;
    public string StoragePath {get;}=Path.GetFullPath(path);
    public int MinimumCount=>1;
    public TournamentRuleDefinition Definition=>ShogiTournamentRule.Definition;
    public static string DefaultPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OasisShogi","LocalMatch","tournament-rules.local.json");
    public static IReadOnlyList<ShogiTournamentRule> Defaults=>[new(),new("shogi-quick","将棋・秒読み1秒",MainTimeSeconds:0,ByoyomiSeconds:1),new("shogi-increment","将棋・5分＋1手2秒加算",MainTimeSeconds:300,ByoyomiSeconds:0,IncrementSeconds:2)];
    private string? Read()=>File.Exists(StoragePath)?File.ReadAllText(StoragePath):null;
    public IReadOnlyList<TournamentRuleEntry> Load()
    {
        var text=Read();var rows=text is null?Defaults:JsonSerializer.Deserialize<ShogiTournamentRule[]>(text,Json) ?? throw new FormatException("Empty tournament rules.");
        var result=rows.Select(r=>r.ToEntry()).ToArray();Check(result);snapshot=text;return result;
    }
    public TournamentRuleEntry Create()=>new ShogiTournamentRule(Guid.NewGuid().ToString("N"),"新しい将棋ルール").ToEntry();
    public string? Validate(TournamentRuleEntry entry)=>ShogiTournamentRule.Validate(entry);
    private void Check(IReadOnlyList<TournamentRuleEntry> rows)
    {
        if(rows.Count<1 || rows.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Count)throw new FormatException("Invalid or duplicate tournament IDs.");
        foreach(var row in rows)if(Validate(row) is {} error)throw new FormatException(error);
    }
    public void Save(IReadOnlyList<TournamentRuleEntry> entries)
    {
        Check(entries);if(Read()!=snapshot)throw new InvalidOperationException("設定が別の操作で更新されました。画面を開き直してください。");
        var text=JsonSerializer.Serialize(entries.Select(ShogiTournamentRule.FromEntry),Json);
        Directory.CreateDirectory(Path.GetDirectoryName(StoragePath)!);var temp=StoragePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,text);File.Move(temp,StoragePath,true);snapshot=text;}finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
