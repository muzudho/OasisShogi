namespace KifuwarabeGo2026.Tests.GameOasis.Gui.Portability;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using global::GameOasis.Shared.GameServerSelector;
using global::GameOasis.Shared.Gui.GameServerSelector;
using global::GameOasis.Shared.UniversalForms;
using KifuwarabeGo2026.GameOasis.Storage.GameServerSelector;
using Microsoft.Xna.Framework;

internal static class GameServerSelectorChecks
{
    public static void Run()
    {
        var root=Path.Combine(Path.GetTempPath(),"oasis-server-selector-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            // A new game supplies JSON only. No connector GUI or game-specific controller is used.
            var form=FormDefinition.Parse("""
            {"schemaVersion":1,"id":"new-game-server","fields":[
              {"id":"DisplayName","label":"Name","type":"string","defaultValue":"New server","required":true},
              {"id":"Host","label":"Host","type":"string","defaultValue":"example.test","required":true},
              {"id":"Port","label":"Port","type":"integer","defaultValue":"1234","minimum":1,"maximum":65535,"required":true},
              {"id":"Password","label":"Password","type":"string","secret":true},
              {"id":"CustomField","label":"Game-defined field","type":"string","defaultValue":"custom-default"}]}
            """);
            var definition=new GameServerCatalogDefinition("New game",form);
            definition=GameServerCatalogDefinition.Parse(definition.ToJson());Require(definition.Properties.Fields.Count==5,"JSON selector descriptor roundtrip");
            var path=Path.Combine(root,"servers.local.json");var catalog=new JsonGameServerCatalog(definition,path);
            var state=new GameServerSelectorSession(catalog);var controller=new GameServerSelectorController(state);
            Require(state.Entries.Count==0 && !GameServerSelectorScreen.Visible(state).Contains(GameServerSelectorCommand.Accept),"empty catalog has no select action");
            for(var i=0;i<7;i++)
            {
                controller.Execute(GameServerSelectorCommand.Add);state.Draft!.Values[0]="Server "+i;state.Draft.Values[3]="fixture-secret";
                controller.Execute(GameServerSelectorCommand.Save);
            }
            Require(state.Entries.Count==7 && state.PageCount==2 && state.Page==1,"common add, save and pagination");
            Require(GameServerSelectorScreen.ListBounds==new Rectangle(270,242,650,560) && GameServerSelectorScreen.PropertiesBounds==new Rectangle(950,270,700,532),"preserve original CGOS list and property pane layout");
            Require(GameServerSelectorScreen.CommandBounds(state,GameServerSelectorCommand.Accept)==new Rectangle(1518,156,132,48),"preserve original CGOS SELECT position");
            var orderBefore=File.ReadAllText(path);var orderedId=state.Selected!.Id;state.BeginOrder();state.Move(-1);Require(File.ReadAllText(path)==orderBefore,"order edits are not saved immediately");state.CancelOrder();Require(state.Selected!.Id==orderedId && state.SelectedIndex==6,"discard ordering restores selection and order");
            var original=state.Selected!.Id;
            controller.Execute(GameServerSelectorCommand.Edit);state.Draft!.Values[2]="70000";var before=File.ReadAllText(path);
            Reject(()=>controller.Execute(GameServerSelectorCommand.Save));Require(before==File.ReadAllText(path) && state.IsEditing,"failed validation preserves file and draft");
            state.Draft.Values[2]="4081";controller.Execute(GameServerSelectorCommand.Save);Require(state.Selected!.Id==original,"edit preserves stable identity");
            controller.Execute(GameServerSelectorCommand.Duplicate);controller.Execute(GameServerSelectorCommand.Save);
            Require(state.Entries.Count==8 && state.Selected!.Id!=original && state.Selected.Values["CustomField"]=="custom-default","duplicate preserves game-defined properties with new ID");
            var copyId=state.Selected.Id;controller.Execute(GameServerSelectorCommand.Up);Require(state.Selected!.Id==copyId && state.SelectedIndex==6,"common ordering preserves selected ID");
            controller.Execute(GameServerSelectorCommand.Delete);Require(state.Entries.Count==8 && state.PendingDeleteId==copyId,"delete requires confirmation");
            controller.Execute(GameServerSelectorCommand.CancelDelete);Require(state.Entries.Count==8,"cancel deletion");
            controller.Execute(GameServerSelectorCommand.Delete);controller.Execute(GameServerSelectorCommand.ConfirmDelete);Require(state.Entries.Count==7,"confirm deletes selected destination");
            var accepted=0;controller.Accepted+=entry=>{Require(entry.Id==state.Selected!.Id,"accept returns selected server");accepted++;};
            controller.Execute(GameServerSelectorCommand.Accept);Require(accepted==1,"selection emits once and does not launch a connector");
            state.IsReadOnly=true;Require(!GameServerSelectorScreen.Visible(state).Contains(GameServerSelectorCommand.Edit),"connected state hides editing");
            Reject(()=>state.BeginEdit(add:true));Reject(()=>state.Move(-1));Require(state.Entries.Count==7,"connected state blocks mutations");
            state.IsReadOnly=false;
            var reopen=new GameServerSelectorSession(new JsonGameServerCatalog(definition,path),original);Require(reopen.Selected!.Id==original && reopen.Entries.Count==7,"JSON-only catalog reloads selected ID");
            var changed=new JsonGameServerCatalog(definition,path);_=changed.Load();reopen.BeginEdit();reopen.Draft!.Values[0]="external";reopen.SaveEdit();
            Reject(()=>changed.Save(state.Entries));Require(new JsonGameServerCatalog(definition,path).Load().Any(e=>e.Values["DisplayName"]=="external"),"stale writes cannot overwrite another lobby");
            var csaPath=Path.Combine(root,"csa-legacy.local.json");var legacyCsa=new OasisShogi.Connectors.Csa.Application.CsaConnectionCatalog(csaPath);
            var legacyProfile=legacyCsa.Profiles[0] with{ImportedEngine="Maple.exe",ImportedEngineArguments="--fixture",ImportedEngineWorkingDirectory="working"};legacyCsa.Save([legacyProfile]);
            var csaSession=new GameServerSelectorSession(new OasisShogi.Connectors.Csa.Application.GameServerSelector.CsaGameServerCatalog(legacyCsa));
            csaSession.BeginEdit(duplicate:true);csaSession.SaveEdit();
            Require(legacyCsa.Profiles.Count==2 && legacyCsa.Profiles[1].Id!=legacyProfile.Id && legacyCsa.Profiles[1].ImportedEngineArguments=="--fixture" && legacyCsa.Profiles[1].ImportedEngineWorkingDirectory=="working","CSA compatibility adapter preserves hidden launch settings when duplicated");
            using(var legacyDocument=JsonDocument.Parse(File.ReadAllText(csaPath)))Require(legacyDocument.RootElement.ValueKind==JsonValueKind.Array,"CSA legacy file format is preserved");
            System.Collections.Generic.IReadOnlyList<OasisGo.Connectors.Cgos.Application.CgosConnectionProfile> legacyGo=[OasisGo.Connectors.Cgos.Application.CgosConnectionProfilePolicy.Normalize(new("Legacy","example.test",6809,"Round 1","note"){Id="stable-go",ExpectedWifiSsid="fixture-wifi",Event="fixture-event"})];
            var goSource=new OasisGo.Connectors.Cgos.Application.GameServerSelector.CgosGameServerCatalog(()=>legacyGo,profiles=>legacyGo=profiles,"fixture");
            var goSession=new GameServerSelectorSession(goSource);goSession.RequestDelete();Require(goSession.PendingDeleteId is null,"CGOS retains its minimum-one destination policy");
            goSession.BeginEdit();goSession.Draft!.Values[0]="Renamed";goSession.SaveEdit();Require(legacyGo[0].Id=="stable-go" && legacyGo[0].ExpectedWifiSsid=="fixture-wifi" && legacyGo[0].Event=="fixture-event","CGOS adapter preserves stable identity and protocol metadata");
            goSession.BeginEdit();goSession.Draft!.Values[6]=new string('x',33);Reject(goSession.SaveEdit);Require(legacyGo[0].ExpectedWifiSsid=="fixture-wifi","protocol-specific validation stays in the data adapter");
            foreach(var shared in new[]{OasisGo.Connectors.Cgos.Application.UniversalForms.CgosDestinationForm.Definition,OasisShogi.Connectors.Csa.Application.UniversalForms.CsaDestinationForm.Definition})
            {
                var memory=new MemoryCatalog(shared);var session=new GameServerSelectorSession(memory);
                Require(ReferenceEquals(session.Catalog.Definition.Properties,shared),"both current connectors use the same selector session");
            }
            var actionForm=form with{Fields=form.Fields.Append(new FormField("Probe","Probe","action")).ToArray()};
            var actionState=new GameServerSelectorSession(new MemoryCatalog(actionForm));actionState.BeginEdit(add:true);
            var actionController=new GameServerSelectorController(actionState);var invoked=0;
            actionController.ActionRequested+=message=>{Require(message.Kind=="invoke" && message.ActionId=="Probe" && !message.Values.ContainsKey("Password"),"schema-defined action uses immediate safe message");invoked++;};
            actionController.InvokeProperty(5);Require(invoked==1,"one property button press emits one message");
            var many=form with{Fields=form.Fields.Concat(Enumerable.Range(0,6).Select(i=>new FormField("Extra"+i,"Extra "+i,"string"))).ToArray()};
            var paged=new GameServerSelectorSession(new MemoryCatalog(many));paged.BeginEdit(add:true);paged.ChangeFieldPage(1);
            Require(GameServerSelectorScreen.VisibleProperties(paged).Fields.Count==3 && GameServerSelectorScreen.FieldHit(paged,GameServerSelectorScreen.Field(0).Value.Center)==8,"property pagination uses schema and matching input positions");
            Require(!typeof(GameServerSelectorController).Assembly.GetReferencedAssemblies().Any(a=>a.Name!.Contains("Cgos") || a.Name.Contains("Csa") || a.Name.Contains("GameOasis.Gui")),"shared screen has no game/host GUI dependency");
            Console.WriteLine("PASS: one game-server selector, JSON-only new-game setup, CRUD/order/pages, selection, validation, read-only mode and save conflicts");
        }
        finally
        {if(!Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(root).StartsWith("oasis-server-selector-"))throw new Exception("Unexpected cleanup path");Directory.Delete(root,true);}
    }
    private sealed class MemoryCatalog(FormDefinition form):IGameServerCatalog
    {
        public GameServerCatalogDefinition Definition=>new("fixture",form);
        public string StoragePath=>"fixture";
        public IReadOnlyList<GameServerEntry> Load()=>[];
        public GameServerEntry Create()=>new(Guid.NewGuid().ToString("N"),form.Fields.ToDictionary(f=>f.Id,f=>f.DefaultValue));
        public void Save(IReadOnlyList<GameServerEntry> entries){}
    }
    private static void Require(bool value,string name){if(!value)throw new Exception("FAIL: "+name);}
    private static void Reject(Action action){try{action();}catch(Exception e)when(e is FormatException or IOException or InvalidDataException or InvalidOperationException){return;}throw new Exception("Expected rejection");}
}
