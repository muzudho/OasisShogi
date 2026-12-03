using GameOasis.Shared.Gui.Connectors;
using GameOasis.Shared.GameServerSelector;
using KifuwarabeGo2026.GameOasis.Application.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StationeryUI.Platform;

internal static class ConnectorGuiPluginChecks
{
    public static void Run(string packageDirectory)
    {
        var manifest=Path.Combine(Path.GetFullPath(packageDirectory),"connector.json");
        var module=ConnectorGuiModuleLoader.Load(manifest)??throw new Exception("GUI module not packaged");
        if(module.Id!="io.github.muzudho.oasisshogi.connectors.csa")throw new Exception("GUI identity");
        if(module.GetType().Assembly.GetReferencedAssemblies().Any(a=>a.Name=="KifuwarabeGo2026.GameOasis.Gui"))throw new Exception("GUI references host implementation");
        var root=Path.Combine(Path.GetTempPath(),"oasis-external-gui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var original=Environment.GetEnvironmentVariable(LobbyDataDirectory.EnvironmentVariable);
        Action? dispose=null;Func<ConnectorActivity>? activity=null;var starts=0;
        try
        {
            LobbyDataDirectory.Configure(["--data-directory",root]);
            module.Initialize(new ConnectorGuiContext
            {
                Drawing=()=>throw new Exception("Unexpected GPU use"),DrawBackground=()=>throw new Exception("Unexpected GPU use"),Clipboard=new Clipboard(),
                OpenFile=(_,_)=>null,
                Engines=()=>[new("fixture","Fixture engine",Environment.ProcessPath!,root,"")],
                Entries=()=>[new("fixture-entry","Fixture entry",true,"fixture",new Dictionary<string,string>{{"Threads","2"}},[])],
                Identities=()=>[],FindConnector=_=>null,
                OpenServerSelector=(catalog,id,readOnly,accept)=>
                {
                    var selector=new GameServerSelectorSession(catalog,id);
                    if(selector.Entries.Count!=1 || readOnly())throw new Exception("Server selector adapter");
                    accept(selector.Entries[0]);
                },
                ReturnToLobby=()=>module.Hide(),ShowMessage=(text,_)=>throw new Exception(text),Log=(_,_)=>{},
                RegisterConnection=(_,read,_,close)=>{activity=read;dispose=close;},CanStart=_=>true,Started=(_,_)=>starts++
            });
            if(activity is null || activity().IsRunning)throw new Exception("External connection registration");
            module.Open();if(!module.IsOpen)throw new Exception("External view not opened");
            module.Click(new Point(1400,440));
            if(!module.ScreenPath.EndsWith("SelectEngine",StringComparison.Ordinal))throw new Exception("Shared engine selector not opened");
            module.Click(new Point(1580,180));
            if(module.ScreenPath.EndsWith("SelectEngine",StringComparison.Ordinal))throw new Exception("Shared engine USE did not return");
            module.Click(new Point(1400,440));module.UpdateKeyboard(new KeyboardState(Keys.Escape),new GameTime(),true);
            if(module.ScreenPath.EndsWith("SelectEngine",StringComparison.Ordinal) || !module.IsOpen)throw new Exception("Escape must return to connector");
            if(starts!=0 || activity().IsRunning)throw new Exception("Selecting an engine started a connection");
            if(module.ProfileFiles.Count!=1 || !module.ProfileFiles[0].SourcePath.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new Exception("Module profile isolation");
            if(module.OpenConnection("unrelated",false))throw new Exception("Module claimed another connection");
            module.Hide();if(module.IsOpen)throw new Exception("External view did not close");
            var invalid=Path.Combine(root,"invalid.json");
            File.WriteAllText(invalid,"{\"guiModule\":{\"apiVersion\":999}}");Reject(()=>ConnectorGuiModuleLoader.Load(invalid));
            File.WriteAllText(invalid,"{\"guiModule\":{\"apiVersion\":1,\"assembly\":\"../outside.dll\",\"type\":\"Unknown\"}}");Reject(()=>ConnectorGuiModuleLoader.Load(invalid));
            if(new ConnectorIdentity("fixture","fixture",null,"login","secret-value").ToString().Contains("secret-value",StringComparison.Ordinal))throw new Exception("Identity diagnostics expose secrets");
            Console.WriteLine("PASS: actual external GUI package loading, neutral host contract, shared selectors, cancellation, no connection launch, profile isolation and manifest validation");
        }
        finally
        {
            dispose?.Invoke();Environment.SetEnvironmentVariable(LobbyDataDirectory.EnvironmentVariable,original);
            if(!Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(root).StartsWith("oasis-external-gui-",StringComparison.Ordinal))throw new Exception("Unexpected test directory");
            Directory.Delete(root,true);
        }
    }
    private static void Reject(Action action){try{action();}catch(InvalidDataException){return;}throw new Exception("Invalid GUI manifest accepted");}
    private sealed class Clipboard:IClipboardService{public bool TrySetText(string text)=>false;public bool TryGetText(out string text){text="";return false;}}
}
