using System.Reflection;
using System.Text.Json;

internal static class UsiLaunchChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Oasis engine working " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var capture = Path.Combine(directory, "launch capture.jsonl");
        var config = Path.Combine(directory, "launch.local.json");
        try
        {
            File.WriteAllText(config, JsonSerializer.Serialize(new CsaSettings
            {
                Password = "fixture-only", Engine = Assembly.GetExecutingAssembly().Location,
                EngineArguments = "--launch-fixture \"" + capture + "\"", EngineWorkingDirectory = ".",
                EngineOptions = new() { ["Threads"] = "3" },
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            var loaded = ConnectorHost.LoadSettings(config);
            await using (var engine = new UsiEngine(loaded.Engine, _ => { }, loaded.EngineArguments,
                loaded.EngineWorkingDirectory, loaded.EngineOptions))
            { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)); await engine.Initialize(timeout.Token); }
            var lines = File.ReadAllLines(capture);
            using var launch = JsonDocument.Parse(lines[0]);
            check(launch.RootElement.GetProperty("directory").GetString() == directory, "USI uses the registered working directory");
            check(launch.RootElement.GetProperty("arguments")[1].GetString() == capture, "USI preserves quoted launch arguments with spaces");
            check(lines.Contains("setoption name Threads value 3"), "USI applies entry option overrides before readiness");
            var settings = new CsaSettings { Password = "fixture-only", EngineOptions = new() { ["Threads"] = "3\nquit" } };
            var rejected = false;
            try { settings.Validate(); } catch (FormatException) { rejected = true; }
            check(rejected, "CSA rejects USI option command injection");
        }
        finally
        {
            if (File.Exists(capture)) File.Delete(capture);
            if (File.Exists(config)) File.Delete(config);
            Directory.Delete(directory);
        }
    }
}
