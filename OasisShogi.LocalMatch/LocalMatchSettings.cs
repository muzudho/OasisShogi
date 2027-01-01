namespace OasisShogi.LocalMatch;
using System.Text.Json;
using OasisShogi.LocalMatch.TournamentRules;
using GameOasis.Shared.LocalApplications;

public sealed record LocalEngine(string Name="Oasis Random",string Executable="random",string Arguments="",string? WorkingDirectory=null,IReadOnlyDictionary<string,string>? Options=null,IReadOnlyList<string>? ConfirmedProtocols=null)
{
    public bool IsHuman {get;init;}
    public static LocalEngine Human(string name="人間",string id="local-human")=>new(name,""){IsHuman=true,EntryId=id,EntryName=name,EngineName="人間"};
    public string? EntryId {get;init;}
    public string? EntryName {get;init;}
    public string? EngineName {get;init;}
    public string? EngineId {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool CanUseUsi=>!IsHuman && (ConfirmedProtocols is not {Count:>0} || ConfirmedProtocols.Contains("USI",StringComparer.OrdinalIgnoreCase));
    [System.Text.Json.Serialization.JsonIgnore] public bool CanSelect=>IsHuman||CanUseUsi;
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Name))throw new FormatException("対局者の名前が必要です。");
        if(IsHuman)return;
        if(string.IsNullOrWhiteSpace(Executable))throw new FormatException("エンジンの実行ファイルが必要です。");
        if(!CanUseUsi)throw new FormatException("このエンジンは USI に対応することが確認されていません。");
        foreach(var pair in Options ?? new Dictionary<string,string>())if(string.IsNullOrWhiteSpace(pair.Key)||pair.Key.Any(char.IsControl)||pair.Value is null||pair.Value.Any(char.IsControl))throw new FormatException("Invalid USI option.");
    }
}

public static class LocalApplicationPlayers
{
    public static IReadOnlyList<LocalEngine> FromRequest(LocalApplicationRequest request)
    {
        var engines=request.Engines.ToDictionary(e=>e.Id,StringComparer.Ordinal);var result=new List<LocalEngine>();
        foreach(var entry in request.Entries)
            if(engines.TryGetValue(entry.EngineId,out var engine))result.Add(new(entry.Name+" / "+engine.Name,engine.Executable,engine.Arguments,engine.WorkingDirectory,entry.Options,engine.ConfirmedProtocols){EntryId=entry.Id,EntryName=entry.Name,EngineName=engine.Name,EngineId=engine.Id});
        result.AddRange(request.Engines.Select(engine=>new LocalEngine(engine.Name,engine.Executable,engine.Arguments,engine.WorkingDirectory,null,engine.ConfirmedProtocols){EngineName=engine.Name,EngineId=engine.Id}));
        result.AddRange(request.HumanEntries.Select(entry=>LocalEngine.Human(entry.Name,entry.Id)));
        return result;
    }
}
public sealed record LocalMatchSettings
{
    public int SchemaVersion {get;init;}=1;
    public ShogiTournamentRule Rule {get;init;}=new();
    public LocalEngine Black {get;init;}=new();
    public LocalEngine White {get;init;}=new();
    public string? BlackHandle {get;init;}
    public string? WhiteHandle {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public string BlackDisplayName=>BlackHandle??Black.EntryName??Black.Name;
    [System.Text.Json.Serialization.JsonIgnore] public string WhiteDisplayName=>WhiteHandle??White.EntryName??White.Name;
    public string? RecordDirectory {get;init;}
    public void Validate(){if(SchemaVersion!=1 || Rule is null || Black is null || White is null)throw new FormatException("Invalid local match configuration.");Rule.Validate();Black.Validate();White.Validate();if(string.IsNullOrWhiteSpace(BlackDisplayName)||string.IsNullOrWhiteSpace(WhiteDisplayName))throw new FormatException("先手・後手のハンドルを入力してください。");}
    public static LocalMatchSettings Load(string path)
    {
        var settings=JsonSerializer.Deserialize<LocalMatchSettings>(File.ReadAllText(path),new JsonSerializerOptions(JsonSerializerDefaults.Web))??throw new FormatException("Empty local match configuration.");settings.Validate();
        var folder=Path.GetDirectoryName(Path.GetFullPath(path))!;
        LocalEngine Resolve(LocalEngine engine)=>engine.IsHuman?engine:engine with{Executable=engine.Executable=="random"?"random":Path.GetFullPath(engine.Executable,folder),WorkingDirectory=engine.WorkingDirectory is null?null:Path.GetFullPath(engine.WorkingDirectory,folder)};
        return settings with{Black=Resolve(settings.Black),White=Resolve(settings.White),RecordDirectory=settings.RecordDirectory is null?null:Path.GetFullPath(settings.RecordDirectory,folder)};
    }
}
