using System.Reflection;
using System.Text.Json;
using OasisShogi.LocalMatch;
using OasisShogi.LocalMatch.TournamentRules;
using GameOasis.Shared.TournamentRules;
using GameOasis.Shared.LocalApplications;

internal static class LocalMatchChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        var dir=Path.Combine(Path.GetTempPath(),"Oasis local checks "+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            var path=Path.Combine(dir,"rules.local.json");var catalog=new ShogiTournamentRuleCatalog(path);var session=new TournamentRuleSession(catalog);
            check(session.Entries.Count==3 && !File.Exists(path),"Shogi defaults load without writing settings");
            check(!catalog.Definition.Properties.Fields.Any(f=>f.Id is "Komi" or "BoardSize" or "Rule"),"Shogi form has no Go fields");
            var request=new LocalApplicationRequest(1,"fixture",[new("usi","Maple","maple.exe","--slot auto",dir,["USI"]),new("go","Go","go.exe","",dir,["GTP"])],[new("entry","Tournament Maple","usi",new Dictionary<string,string>{{"Threads","3"}})]);
            var candidates=LocalApplicationPlayers.FromRequest(request);
            check(candidates.Count==3 && candidates[0].Name=="Tournament Maple / Maple" && candidates[0].Options!["Threads"]=="3" && candidates[0].Arguments=="--slot auto","lobby entries preserve engine arguments and entry options");
            check(candidates[0].CanUseUsi && !candidates[2].CanUseUsi,"Go-only engines are unavailable in Shogi selector");
            var original=session.Selected!.Id;session.BeginEdit();Set(session,"DisplayName","My Shogi");session.SaveEdit();
            check(new ShogiTournamentRuleCatalog(path).Load()[0].Values["DisplayName"]=="My Shogi" && session.Selected?.Id==original,"Shogi shared editor persists stable IDs");
            session.BeginEdit();Set(session,"IncrementSeconds","1");Reject(session.SaveEdit,check,"mutually exclusive byoyomi/increment rejected");session.Discard();
            var stale=new ShogiTournamentRuleCatalog(path);stale.Load();session.BeginEdit();Set(session,"DisplayName","newer");session.SaveEdit();Reject(()=>stale.Save(stale.DefaultRows()),check,"stale Shogi rule catalog cannot overwrite newer settings");
            var clock=new LocalMatchClock(new(MainTimeSeconds:2,ByoyomiSeconds:1));
            check(clock.GoCommand=="btime 2000 wtime 2000 byoyomi 1000" && clock.Budget(true)==3000,"USI byoyomi command and budget");
            check(clock.CompleteMove(true,2500) && clock.Remaining(true)==0 && clock.Budget(true)==1000 && clock.Remaining(false)==2000,"main time depletion preserves per-turn byoyomi and opponent clock");
            check(clock.CompleteMove(true,900) && !clock.CompleteMove(true,1001),"byoyomi resets each turn and flags late moves");
            var increment=new LocalMatchClock(new(MainTimeSeconds:2,ByoyomiSeconds:0,IncrementSeconds:1));
            check(increment.CompleteMove(true,500) && increment.Remaining(true)==2500 && increment.GoCommand.Contains("binc 1000 winc 1000"),"increment applied only after move completes");
            check(increment.CompleteMove(false,500,false) && increment.Remaining(false)==1500,"resignation or illegal move does not receive increment");
            Reject(()=>new ShogiTournamentRule(MainTimeSeconds:0,ByoyomiSeconds:0).Validate(),check,"zero usable time rejected");
            Reject(()=>new ShogiTournamentRule(MoveLimit:513).Validate(),check,"maximum 512 plies enforced");
            var config=Path.Combine(dir,"match.local.json");File.WriteAllText(config,"""{"schemaVersion":1,"black":{"name":"test","executable":"engines/test.dll","workingDirectory":"engines","options":{"Threads":"3"}},"recordDirectory":"records"}""");
            var loaded=LocalMatchSettings.Load(config);check(loaded.Black.Executable==Path.Combine(dir,"engines","test.dll") && loaded.Black.WorkingDirectory==Path.Combine(dir,"engines"),"local launch resolves relative engine paths and options");
            var settings=new LocalMatchSettings{Rule=new(MainTimeSeconds:5,ByoyomiSeconds:1,MoveLimit:2),RecordDirectory=Path.Combine(dir,"records")};
            string? recordFolder=null;var limited=await LocalUsiMatch.Run(settings,saved:p=>recordFolder=p);
            check(limited.Result?.Code=="move-limit" && limited.Frames.Count==3,"two real USI engines obey selected ply limit");
            using(var review=JsonDocument.Parse(File.ReadAllText(Path.Combine(recordFolder!,"review.json")) ))
                check(review.RootElement.GetProperty("configuration").GetProperty("content").GetString()!.Contains("move-limit"),"local review record is saved");
            using(var record=JsonDocument.Parse(File.ReadAllText(Path.Combine(recordFolder!,"record.json")) ))
                check(record.RootElement.GetProperty("decisions").GetArrayLength()==2 && record.RootElement.GetProperty("tournamentRule").GetProperty("moveLimit").GetInt32()==2,"analysis record preserves rule and per-move decisions");
            var capture=Path.Combine(dir,"capture.jsonl");LocalEngine Fixture(string mode)=>new("Fixture",Assembly.GetExecutingAssembly().Location,$"--local-fixture \"{capture}\" {mode}",dir,new Dictionary<string,string>{{"Threads","3"}});
            var resigned=await LocalUsiMatch.Run(settings with{Black=Fixture("resign")});
            check(resigned.Result?.Code=="white-win","local resignation adjudicated");
            var lines=File.ReadAllLines(capture);check(lines.Contains("setoption name Threads value 3") && lines.Any(l=>l=="go btime 5000 wtime 5000 byoyomi 1000"),"local runner forwards options and selected time control");
            var illegal=await LocalUsiMatch.Run(settings with{White=Fixture("illegal")});check(illegal.Result?.Code=="white-illegal-loss","local illegal engine move loses");
            var timeout=await LocalUsiMatch.Run(settings with{Rule=new(MainTimeSeconds:0,ByoyomiSeconds:1),Black=Fixture("slow")});
            check(timeout.Result?.Code=="black-time-loss" && timeout.BlackPlayer.RemainingSeconds==0,"unresponsive local engine loses on tournament clock");
            var repeated=await LocalUsiMatch.Run(settings with{Rule=new(MainTimeSeconds:30,ByoyomiSeconds:1),Black=Fixture("loop"),White=Fixture("loop")});
            check(repeated.Result?.Code=="repetition" && repeated.Frames.Count==13,"fourfold repetition ends local match");
            using var cancellation=new CancellationTokenSource();
            var interrupted=await LocalUsiMatch.Run(settings with{Black=Fixture("slow")},_=>cancellation.Cancel(),cancellation.Token,p=>recordFolder=p);
            check(interrupted.Result?.Code=="interrupted" && File.Exists(Path.Combine(recordFolder!,"record.json")),"cancelled local match still saves its record");
            Console.WriteLine("PASS: Shogi tournament forms/catalog, USI local match clocks/options/results/records");
        }
        finally{Directory.Delete(dir,true);}
    }
    private static void Set(TournamentRuleSession state,string id,string value){var index=state.Draft!.Definition.Fields.ToList().FindIndex(f=>f.Id==id);state.Draft.Values[index]=value;}
    private static void Reject(Action action,Action<bool,string> check,string label){var rejected=false;try{action();}catch(Exception e)when(e is FormatException or InvalidOperationException){rejected=true;}check(rejected,label);}
    private static IReadOnlyList<TournamentRuleEntry> DefaultRows(this ShogiTournamentRuleCatalog _)=>ShogiTournamentRuleCatalog.Defaults.Select(r=>r.ToEntry()).ToArray();
}
