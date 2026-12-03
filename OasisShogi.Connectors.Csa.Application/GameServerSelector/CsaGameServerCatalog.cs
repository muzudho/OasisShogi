namespace OasisShogi.Connectors.Csa.Application.GameServerSelector;
using GameOasis.Shared.GameServerSelector;

/// <summary>Keeps imported engine launch settings while the platform edits server properties.</summary>
public sealed class CsaGameServerCatalog(CsaConnectionCatalog catalog):IGameServerCatalog
{
    public GameServerCatalogDefinition Definition { get; }=new("CSA",UniversalForms.CsaDestinationForm.Definition);
    public string StoragePath=>catalog.FilePath;
    public bool CanImport=>true;
    public void Import(string path)=>catalog.Import(path);
    public IReadOnlyList<GameServerEntry> Load()=>catalog.Profiles.Select(ToEntry).ToArray();
    public GameServerEntry Create()=>ToEntry(new CsaConnectionProfile());
    public static GameServerEntry ToEntry(CsaConnectionProfile profile)=>new(profile.Id,new Dictionary<string,string>
    {
        ["DisplayName"]=profile.DisplayName,["Host"]=profile.Host,["Port"]=profile.Port.ToString(),["Username"]=profile.Username,
        ["Password"]=profile.Password,["Note"]=profile.Note,["ConnectTimeoutSeconds"]=profile.ConnectTimeoutSeconds.ToString(),["ResponseTimeoutSeconds"]=profile.ResponseTimeoutSeconds.ToString()
    });
    public void Save(IReadOnlyList<GameServerEntry> entries)
    {
        var profiles=catalog.Profiles;
        catalog.Save(entries.Select(entry=>
        {
            if(Definition.Properties.ValidateDraft(entry.Values) is { } error)throw new InvalidDataException(error);
            var original=profiles.FirstOrDefault(p=>p.Id==entry.Id || p.Id==entry.TemplateId) ?? new CsaConnectionProfile();
            string Value(string id)=>entry.Values.GetValueOrDefault(id,"");
            return original with{Id=entry.Id,DisplayName=Value("DisplayName").Trim(),Host=Value("Host").Trim(),Port=int.Parse(Value("Port")),Username=Value("Username").Trim(),
                Password=Value("Password"),Note=Value("Note"),ConnectTimeoutSeconds=int.Parse(Value("ConnectTimeoutSeconds")),ResponseTimeoutSeconds=int.Parse(Value("ResponseTimeoutSeconds"))};
        }));
    }
}
