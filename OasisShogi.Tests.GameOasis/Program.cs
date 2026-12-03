using KifuwarabeGo2026.Tests.GameOasis.Gui.Portability;
if(args is ["--lobby-profile-fixture",var directory]){
 KifuwarabeGo2026.GameOasis.Application.Runtime.LobbyDataDirectory.Configure(["--data-directory",directory]);
 Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {pid=Environment.ProcessId,root=KifuwarabeGo2026.GameOasis.Application.Runtime.LobbyDataDirectory.Root}));Console.Out.Flush();Console.ReadLine();return;
}
if(args is ["--gui-module",var package]){ConnectorGuiPluginChecks.Run(package);return;}
ConnectorModuleChecks.Run();CommonFormsChecks.Run();GameServerSelectorChecks.Run();await RemoteSessionChecks.Run();
