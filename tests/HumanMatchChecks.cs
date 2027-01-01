using OasisShogi.LocalMatch;
using GameOasis.Shared.LocalApplications;
using System.Text.Json;
using System.Reflection;

internal static class HumanMatchChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        var registered=LocalApplicationPlayers.FromRequest(new(1,"human-test",[],[]){HumanEntries=[new("person","登録した人間")]});
        check(registered.Count==1 && registered[0].IsHuman && registered[0].EntryId=="person","lobby human entry is selectable without an engine");
        var setup=new LocalMatchSetupState(new());var humanIndex=setup.Candidates.FindIndex(p=>p.IsHuman);
        setup.Select(true,humanIndex);setup.SetHandle(true,"こんこんきつね");
        check(setup.Accept().Black.IsHuman && setup.Settings.BlackDisplayName=="こんこんきつね","standalone setup includes human with an editable handle");
        var picker=new HumanMovePicker(new(true,0,["7g7f","5c5b","5c5b+","P*5e"]));
        check(picker.ClickSquare(HumanMovePicker.Square('7','g')) is null && picker.Targets.Contains(HumanMovePicker.Square('7','f')),"board source exposes legal destinations");
        check(picker.ClickSquare(HumanMovePicker.Square('7','e')) is null && picker.ClickSquare(HumanMovePicker.Square('7','f'))=="7g7f","illegal click is ignored and legal move remains possible");
        picker.Clear();picker.ClickSquare(HumanMovePicker.Square('5','c'));picker.ClickSquare(HumanMovePicker.Square('5','b'));
        check(picker.PromotionChoices.Count==2 && picker.ChoosePromotion(true)=="5c5b+" && picker.ChoosePromotion(false)=="5c5b","optional promotion presents both legal choices");
        picker.Clear();check(!picker.SelectHand('R') && picker.SelectHand('P') && picker.ClickSquare(HumanMovePicker.Square('5','e'))=="P*5e","hand selection accepts legal drops only");
        var forced=new HumanMovePicker(new(true,0,["5b5a+"]));forced.ClickSquare(HumanMovePicker.Square('5','b'));
        check(forced.ClickSquare(HumanMovePicker.Square('5','a'))=="5b5a+" && forced.PromotionChoices.Count==0,"forced promotion submits automatically");
        var session=new HumanMoveSession();var first=new HumanMoveRequest(true,0,["7g7f"]);
        var read=session.ReadAsync(first,CancellationToken.None);
        check(!session.TrySubmit(first.Id,"7g7e") && session.Pending?.Id==first.Id,"invalid submission keeps the human turn open");
        check(session.TrySubmit(first.Id,"7g7f") && await read=="7g7f","valid human submission completes one turn");
        using(var stop=new CancellationTokenSource())
        {
            var next=new HumanMoveRequest(false,1,["3c3d"]);var pending=session.ReadAsync(next,stop.Token);
            check(!session.TrySubmit(first.Id,"7g7f"),"stale turn cannot submit to a new position");
            stop.Cancel();try{await pending;check(false,"cancel pending human turn");}catch(OperationCanceledException){check(session.Pending is null,"cancellation clears pending input");}
        }
        var folder=Path.Combine(Path.GetTempPath(),"Oasis human checks "+Guid.NewGuid().ToString("N"));
        try
        {
            var settings=new LocalMatchSettings{Black=LocalEngine.Human("先手の人間"),White=LocalEngine.Human("後手の人間"),Rule=new(MainTimeSeconds:30,ByoyomiSeconds:1,MoveLimit:4),RecordDirectory=folder};
            var sequence=new[]{"7g7f","3c3d","2g2f","8c8d"};var turns=new List<bool>();
            Task<string> Input(HumanMoveRequest request,CancellationToken token){turns.Add(request.Sente);var move=sequence[request.Ply];check(request.LegalMoves.Contains(move),"human turn offers legal moves from the current position");return Task.FromResult(move);}
            var result=await LocalUsiMatch.Run(settings,humanMove:Input);
            check(result.Frames.Count==5 && result.Result?.Code=="move-limit" && turns.SequenceEqual(new[]{true,false,true,false}),"human versus human alternates without launching engine processes");
            var fixture=new LocalEngine("Computer",Assembly.GetExecutingAssembly().Location,$"--local-fixture \"{Path.Combine(folder,"fixture.log")}\" resign");
            var mixed=await LocalUsiMatch.Run(settings with{White=fixture},humanMove:Input);
            check(mixed.Frames.Count==2 && mixed.Result?.Code=="black-win","human move reaches the USI opponent, which can resign");
            var computerFirst=await LocalUsiMatch.Run(settings with{Black=fixture},humanMove:Input);
            check(computerFirst.Result?.Code=="white-win","a human can play gote against a computer");
            var normalComputer=fixture with{Arguments=$"--local-fixture \"{Path.Combine(folder,"fixture.log")}\" normal"};
            var humanGote=await LocalUsiMatch.Run(settings with{Black=normalComputer,Rule=settings.Rule with{MoveLimit=2}},humanMove:Input);
            check(humanGote.Frames.Count==3 && humanGote.Result?.Code=="move-limit","a human gote move follows the computer sente move");
            var resigned=await LocalUsiMatch.Run(settings,humanMove:(_,_)=>Task.FromResult("resign"));
            check(resigned.Result?.Code=="white-win","human resignation ends and saves the match");
            var waiting=new HumanMoveSession();
            var timeout=await LocalUsiMatch.Run(settings with{Rule=new(MainTimeSeconds:0,ByoyomiSeconds:1)},humanMove:waiting.ReadAsync);
            check(timeout.Result?.Code=="black-time-loss" && waiting.Pending is null,"human input uses the tournament clock and clears on timeout");
            using(var stop=new CancellationTokenSource())
            {
                Task<string> Cancel(HumanMoveRequest request,CancellationToken token){stop.Cancel();return waiting.ReadAsync(request,token);}
                var interrupted=await LocalUsiMatch.Run(settings,cancellation:stop.Token,humanMove:Cancel);
                check(interrupted.Result?.Code=="interrupted" && waiting.Pending is null,"closing a human match cancels pending input and saves interruption");
            }
            var headlessRejected=false;try{await LocalUsiMatch.Run(settings);}catch(FormatException){headlessRejected=true;}
            check(headlessRejected,"headless human match reports missing input instead of launching an engine");
        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
        Console.WriteLine("PASS: human entries, move input, drops/promotion, mixed matches, clocks, resignation and interruption");
    }
}
