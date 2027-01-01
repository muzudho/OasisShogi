using OasisShogi.LocalMatch;
using System.Text.Json;

internal static class LocalMatchSetupChecks
{
    public static async Task Record(Action<bool,string> check)
    {
        var root=Path.Combine(Path.GetTempPath(),"Oasis handle record "+Guid.NewGuid().ToString("N"));
        try
        {
            string? saved=null;
            var settings=new LocalMatchSettings{BlackHandle="こんこんきつね",WhiteHandle="たんたんたぬき",Rule=new(MainTimeSeconds:30,ByoyomiSeconds:1,MoveLimit:2),RecordDirectory=root};
            var record=await LocalUsiMatch.Run(settings,saved:path=>saved=path);
            check(record.BlackPlayer.Name==settings.BlackHandle && record.WhitePlayer.Name==settings.WhiteHandle,"match display uses the entered handles");
            using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(saved!,"record.json")));
            check(json.RootElement.GetProperty("black").GetString()==settings.BlackHandle && json.RootElement.GetProperty("white").GetString()==settings.WhiteHandle,"analysis record keeps player handles separate from engine metadata");
            using var review=JsonDocument.Parse(File.ReadAllText(Path.Combine(saved!,"review.json")));
            using var config=JsonDocument.Parse(review.RootElement.GetProperty("configuration").GetProperty("content").GetString()!);
            check(config.RootElement.GetProperty("blackPlayer").GetProperty("name").GetString()==settings.BlackHandle,"review record retains the entered handle");
            var csaPath=Path.Combine(saved!,"game.csa");
            if(File.Exists(csaPath))
            {
                var csa=File.ReadAllText(csaPath);
                check(csa.Contains("N+こんこんきつね") && csa.Contains("N-たんたんたぬき"),"CSA record uses the entered handles");
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    public static void Run(Action<bool,string> check)
    {
        var options=new Dictionary<string,string>{{"Threads","3"},{"Hash","64"}};
        var entry=new LocalEngine("Entry / Maple","random",Options:options){EntryId="maple-entry",EntryName="メープル本番",EngineName="Maple",EngineId="maple"};
        var raw=new LocalEngine("Maple direct","random"){EngineName="Maple",EngineId="maple"};
        var bad=new LocalEngine("Go","go.exe",ConfirmedProtocols:["GTP"]);
        var state=new LocalMatchSetupState(new(),[entry,raw,bad]);
        state.SetHandle(true,state.Handle(true));
        state.Select(true,0);
        check(state.Settings.Black.EntryId=="maple-entry" && state.Handle(true)=="メープル本番","selecting an entry supplies its default handle");
        check(state.Settings.Black.Options!["Threads"]=="3" && state.Settings.Black.EngineName=="Maple","entry selection keeps its engine and option overrides");
        state.SetHandle(true,"こんこんきつね 🦊");state.Select(true,1);
        check(state.Handle(true)=="こんこんきつね 🦊" && state.Settings.Black.EntryId is null && state.Settings.Black.Options is null,"changing engine preserves a custom handle without leaking the previous entry options");
        state.SetHandle(false,"たんたんたぬき");state.Select(false,0);
        check(state.Handle(false)=="たんたんたぬき" && state.Handle(true)=="こんこんきつね 🦊","each side keeps an independent handle");
        var before=state.Settings;var rejected=false;try{state.Select(true,2);}catch(FormatException){rejected=true;}
        check(rejected && state.Settings==before,"unavailable engine cannot replace the selected player");
        state.SetHandle(true,"");rejected=false;try{state.Accept();}catch(FormatException){rejected=true;}
        check(rejected,"empty edited handle prevents starting a match");
        state.SetHandle(true,new string('あ',300)+"🦊");var settings=state.Accept();
        var restored=JsonSerializer.Deserialize<LocalMatchSettings>(JsonSerializer.Serialize(settings))!;
        check(restored.BlackDisplayName==settings.BlackDisplayName && restored.WhiteDisplayName=="たんたんたぬき","long Unicode handles survive JSON round-trip");
        state.SetHandle(true,null);check(state.Handle(true)=="Maple direct","clearing override restores the engine default name");
        Console.WriteLine("PASS: independent handles, entry/engine selection, option preservation and match-start validation");
    }
}
