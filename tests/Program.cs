using System.Reflection;
using OasisShogi.Rules;

if(args is ["--human-checks"]){await HumanMatchChecks.Run((ok,label)=>{if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);});return;}

if(args is ["--setup-checks"]){void SetupCheck(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}LocalMatchSetupChecks.Run(SetupCheck);await LocalMatchSetupChecks.Record(SetupCheck);return;}

if(args is ["--local-checks"]){await LocalMatchChecks.Run((ok,label)=>{if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);});return;}
if(args is ["--local-fixture",var log,var fixtureMode])
{
    var localPosition=Position.Start();var count=0;
    while(Console.ReadLine() is {} command)
    {
        File.AppendAllText(log,command+"\n");
        if(command=="usi")Console.WriteLine("id name Local fixture\nusiok");
        if(command=="isready")Console.WriteLine("readyok");
        if(command.StartsWith("position ")){localPosition=Position.FromCommand(command.Split(' ')[1..]);count=command.Split(' ').Length-3;}
        if(command.StartsWith("go "))
        {
            if(fixtureMode=="slow")await Task.Delay(2000);
            var move=fixtureMode switch{"resign"=>"resign","illegal"=>"7g7e","loop"=>new[]{"5i6h","5a6b","6h5i","6b5a"}[Math.Max(0,count)%4],_=>localPosition.LegalMoves().First().ToUsi()};
            Console.WriteLine("bestmove "+move);
        }
        if(command=="quit")return;
        Console.Out.Flush();
    }
    return;
}

if (args is ["--analysis-usi"])
{
    var position = Position.Start();
    while (Console.ReadLine() is { } command)
    {
        if (command == "usi") Console.WriteLine("id name Fixture engine v1.2\nid author Fixture author\nusiok");
        if (command == "isready") Console.WriteLine("readyok");
        if (command.StartsWith("position ")) position = Position.FromCommand(command.Split(' ')[1..]);
        if (command.StartsWith("go "))
        {
            var move = position.LegalMoves().First().ToUsi();
            Console.WriteLine("info depth 3 seldepth 5 time 10 nodes 100 nps 10000 score cp -25 pv " + move);
            Console.WriteLine("info string private diagnostic path C:/private/secret-evaluation");
            Console.WriteLine("bestmove " + move);
        }
        if (command == "quit") return;
        Console.Out.Flush();
    }
    return;
}
if (args is ["--continuous-check"]) { await CsaContinuousChecks.Run((condition, label) => { if (!condition) throw new Exception(label); Console.WriteLine("PASS: " + label); }); return; }
if (args is ["--random-usi"]) { UsiMatch.RandomEngine(); return; }
if (args is ["--connector-host", .. var connectorArgs]) { Environment.ExitCode = await ConnectorHost.Run(connectorArgs, TimeSpan.FromSeconds(1)); return; }
if (args is ["--launch-fixture", var capturedLaunch])
{
    File.WriteAllText(capturedLaunch, System.Text.Json.JsonSerializer.Serialize(new { directory = Environment.CurrentDirectory, arguments = args } ) + "\n");
    while (Console.ReadLine() is { } command)
    {
        if (command == "usi") Console.WriteLine("id name Launch fixture\nusiok");
        if (command.StartsWith("setoption ")) File.AppendAllText(capturedLaunch, command + "\n");
        if (command == "isready") Console.WriteLine("readyok");
        if (command == "quit") return;
        Console.Out.Flush();
    }
    return;
}
if (args.Length == 0)
{
    var count = 0;
    var mode = Environment.GetEnvironmentVariable("OASIS_TEST_ENGINE_MODE");
    while (Console.ReadLine() is { } command)
    {
        if (mode == "exit") return;
        if (mode == "hang") { await Task.Delay(Timeout.Infinite); return; }
        if (command == "usi") Console.WriteLine("id name Test Engine\nusiok");
        if (command == "isready") Console.WriteLine("readyok");
        if (command.StartsWith("position ")) count = command.Split(' ').Length - 3;
        if (command.StartsWith("go "))
        {
            var move = mode switch
            {
                "illegal" => "7g7e",
                "resign" => "resign",
                _ => new[] { "5i6h", "5a6b", "6h5i", "6b5a" }[Math.Max(0, count) % 4],
            };
            Console.WriteLine("bestmove " + move);
        }
        if (command == "quit") return;
        Console.Out.Flush();
    }
    return;
}

void Check(bool condition, string label)
{
    if (!condition) throw new Exception("FAIL: " + label);
    Console.WriteLine("PASS: " + label);
}

Check(Position.Start().LegalMoves().Count() == 30, "30 legal opening moves");
Check(!Position.Start().LegalMoves().Any(m => m.ToUsi() == "7g7e"), "reject pawn jumping");
var pinned = Position.FromCommand(["sfen", "k3r4/9/9/9/9/9/9/4G4/4K4", "b", "-", "1"]);
Check(!pinned.LegalMoves().Any(m => m.ToUsi() == "5h4h"), "reject exposing own king");
var pawnDrop = Position.FromCommand(["sfen", "4k4/9/9/9/9/9/4P4/9/4K4", "b", "P", "1"]);
Check(!pawnDrop.LegalMoves().Any(m => m.ToUsi().StartsWith("P*5")), "reject two pawns in file");
var promotion = Position.FromCommand(["sfen", "k8/4P4/9/9/9/9/9/9/4K4", "b", "-", "1"]);
Check(promotion.LegalMoves().Any(m => m.ToUsi() == "5b5a+") &&
    !promotion.LegalMoves().Any(m => m.ToUsi() == "5b5a"), "mandatory promotion");

var engine = Assembly.GetExecutingAssembly().Location;
Environment.SetEnvironmentVariable("OASIS_TEST_ENGINE_MODE", "cycle");
var draw = await UsiMatch.Run(engine, engine);
Check(draw.Frames.Count == 513 && draw.Result?.Code == "move-limit", "exactly 512 plies then draw");
Environment.SetEnvironmentVariable("OASIS_TEST_ENGINE_MODE", "illegal");
Check((await UsiMatch.Run(engine, "random")).Result?.Code == "black-illegal-loss", "black illegal move loses");
Check((await UsiMatch.Run("random", engine)).Result?.Code == "white-illegal-loss", "white illegal move loses");
Environment.SetEnvironmentVariable("OASIS_TEST_ENGINE_MODE", "resign");
Check((await UsiMatch.Run(engine, "random")).Result?.Code == "white-win", "black resignation");
Check((await UsiMatch.Run("random", engine)).Result?.Code == "black-win", "white resignation");
Environment.SetEnvironmentVariable("OASIS_TEST_ENGINE_MODE", "exit");
Check((await UsiMatch.Run(engine, "random")).Result?.Code == "error", "engine crash becomes error");
Environment.SetEnvironmentVariable("OASIS_TEST_ENGINE_MODE", "hang");
using (var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
{
    var cancelled = false;
    try { await UsiMatch.Run(engine, "random", cancellation: cancellation.Token); }
    catch (OperationCanceledException) { cancelled = true; }
    Check(cancelled, "cancel an unresponsive engine and clean up processes");
}
Environment.SetEnvironmentVariable("OASIS_TEST_ENGINE_MODE", null);
await CsaChecks.Run(Check);
await ConnectorHostChecks.Run(Check);
await UsiLaunchChecks.Run(Check);

await CsaContinuousChecks.Run(Check);
await LocalMatchChecks.Run(Check);
