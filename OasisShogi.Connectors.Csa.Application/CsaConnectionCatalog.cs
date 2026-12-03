namespace OasisShogi.Connectors.Csa.Application;

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

public sealed record CsaConnectionProfile
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; init; } = "Floodgate";
    public string Host { get; init; } = "wdoor.c.u-tokyo.ac.jp";
    public int Port { get; init; } = 4081;
    public string Username { get; init; } = "KifuwarabeMaple";
    public string Password { get; init; } = "floodgate-300-10F," + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
    public string Note { get; init; } = "";
    public int ConnectTimeoutSeconds { get; init; } = 30;
    public int ResponseTimeoutSeconds { get; init; } = 120;
    public string? ImportedEngine { get; init; }
    public string ImportedEngineArguments { get; init; } = "";
    public string? ImportedEngineWorkingDirectory { get; init; }

    public override string ToString() => $"{DisplayName} ({Host}:{Port})";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(DisplayName) || DisplayName.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(Host) || Host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) || Port is < 1 or > 65535 ||
            ConnectTimeoutSeconds is < 1 or > 300 || ResponseTimeoutSeconds is < 1 or > 600)
            throw new InvalidDataException("接続先の名前・ホスト・ポート・タイムアウトを確認してください。");
        ValidateCredentials(Username, Password);
    }

    public static void ValidateCredentials(string? username, string? password)
    {
        if (username is null || !Regex.IsMatch(username, @"\A[A-Za-z0-9_-]{1,32}\z") || password is null ||
            password.Length is < 1 or > 32 || password.Any(c => c < '!' || c > '~'))
            throw new InvalidDataException("CSA のログイン名は英数字・_・- の32文字以内、パスワードは空白なしの半角記号・英数字1～32文字で入力してください。");
    }
}

public sealed class CsaConnectionCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly KifuwarabeGo2026.GameOasis.Storage.FileCatalogDocumentStore _documents = new();
    public string FilePath { get; }
    public IReadOnlyList<CsaConnectionProfile> Profiles { get; private set; }
    public static string DefaultPath => Path.Combine(KifuwarabeGo2026.GameOasis.Application.Runtime.LobbyDataDirectory.ModuleRoot("OasisShogi", "CsaConnector"), "connections.local.json");

    public CsaConnectionCatalog(string? path = null)
    {
        FilePath = Path.GetFullPath(path ?? DefaultPath);
        RequireLocal(FilePath);
        if (!_documents.Exists(FilePath)) { Profiles = [new()]; Save(Profiles); return; }
        Profiles = JsonSerializer.Deserialize<List<CsaConnectionProfile>>(_documents.ReadAllText(FilePath), Json)
            ?? throw new InvalidDataException("CSA 接続先一覧が空です。");
        Validate(Profiles);
    }

    public void Save(IEnumerable<CsaConnectionProfile> profiles)
    {
        var next = profiles.ToArray(); Validate(next);
        _documents.WriteAllText(FilePath, JsonSerializer.Serialize(next, Json));
        Profiles = next;
    }

    public CsaConnectionProfile Import(string path)
    {
        RequireLocal(path);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var settings = document.RootElement;
        string Text(string key, string fallback = "") => settings.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : fallback;
        int Number(string key, int fallback) => settings.TryGetProperty(key, out var value) && value.TryGetInt32(out var number) ? number : fallback;
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var engine = Text("engine", "random");
        var profile = new CsaConnectionProfile
        {
            DisplayName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path)),
            Host = Text("host", "wdoor.c.u-tokyo.ac.jp"), Port = Number("port", 4081),
            Username = Text("username"), Password = Text("password"),
            ConnectTimeoutSeconds = Number("connectTimeoutSeconds", 30), ResponseTimeoutSeconds = Number("responseTimeoutSeconds", 120),
            ImportedEngine = engine == "random" ? engine : Path.GetFullPath(engine, directory),
            ImportedEngineArguments = Text("engineArguments"),
            ImportedEngineWorkingDirectory = Text("engineWorkingDirectory") is { Length: > 0 } working ? Path.GetFullPath(working, directory) : null,
        };
        profile.Validate(); Save(Profiles.Append(profile)); return profile;
    }

    private static void RequireLocal(string path)
    { if (!path.EndsWith(".local.json", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("認証情報は *.local.json に保存してください。"); }
    private static void Validate(IEnumerable<CsaConnectionProfile> profiles)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in profiles) { profile.Validate(); if (!ids.Add(profile.Id)) throw new InvalidDataException("CSA 接続先の ID が重複しています。"); }
    }
}
