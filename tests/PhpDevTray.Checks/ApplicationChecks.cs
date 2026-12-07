using PhpDevTray.Core;
using PhpDevTray.Infrastructure;
using PhpDevTray.Infrastructure.Runtimes;

namespace PhpDevTray.Checks;

internal static class ApplicationChecks
{
    public static async Task RunAsync()
    {
        var launcher = @"C:\PHP DevTray\bin";
        const string unrelated = @"%USERPROFILE%\tools;; C:\Other PHP ;";
        Check(RuntimeCatalog.UpdateUserPath(unrelated, launcher, true) == launcher + ";" + unrelated,
            "Enabling PATH must put the stable launcher first and preserve unrelated raw entries, references and empty entries.");
        var duplicates = unrelated + @";""c:\php devtray\bin"";C:\PHP DevTray\bin\";
        Check(RuntimeCatalog.UpdateUserPath(duplicates, launcher, true) == launcher + ";" + unrelated,
            "Enabling PATH must relocate and deduplicate equivalent launcher entries.");
        Check(RuntimeCatalog.UpdateUserPath(launcher + ";" + unrelated, launcher, false) == unrelated,
            "Disabling PATH must remove only the launcher and keep other entries in their original order.");
        Check(RuntimeCatalog.UpdateUserPath("", launcher, true) == launcher && RuntimeCatalog.UpdateUserPath(launcher, launcher, false) == "",
            "An empty PATH must roundtrip without introducing a current-directory entry.");
        Check(RuntimeCatalog.UpdateUserPath(unrelated, launcher, false) == unrelated,
            "Disabling absent integration must leave PATH unchanged.");
        Check(AppDeployment.CliSelectionPath == Path.Combine(AppContext.BaseDirectory, "launcher.json"),
            "The native launcher must use its adjacent selection, including custom profiles.");
        Console.WriteLine("PASS: native launcher PATH precedence, deduplication, removal and raw entry preservation.");
        var root = Path.Combine(Path.GetTempPath(), "PhpDevTrayChecks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await using var supervisor = new RecordingSupervisor();
            var catalog = new RuntimeCatalog(root, supervisor);
            var initial = await catalog.LoadAsync();
            Check(initial.SmtpPort == 39327 && initial.SmtpPort < 49152,
                "Default SMTP must use the uncommon port 39327, outside Windows' default dynamic/reserved range.");
            Check(initial.PhpInstallations.Count == 0, "New data directory must contain no invented runtimes.");
            Check(!initial.PathIntegrationEnabled, "PATH integration must be opt-in.");
            var saved = initial with { LastSection = "Logs" };
            await catalog.SaveAsync(saved);
            var loaded = await catalog.LoadAsync();
            Check(loaded.LastSection == "Logs", "Settings must survive reload.");
            Console.WriteLine("PASS: settings roundtrip preserves navigation without enabling PATH.");

            await using var manager = new EnvironmentManager(root, supervisor, catalog);
            await manager.InitializeAsync();
            Check(manager.Snapshot.Services.All(s => s.Status == ServiceStatus.NotInstalled), "Empty profile must show not installed, not running.");
            Check(supervisor.Started.Count == 0, "Initialization must not start unrequested services.");
            var executable = Path.Combine(root, "frankenphp.exe");
            File.Copy(Environment.ProcessPath!, executable);
            await File.WriteAllTextAsync(Path.Combine(root, "php.ini-development"), "; fixture");
            var stack = new CaddyStack(executable,
                [new("test", executable, 9085, "8.5.13", "1.13.6")]) { Sites = [new WebSite("app.localhost", root, "franken-test") { AdditionalHostnames = ["alias.localhost", "*.example.localhost", "*.localhost"] }] };
            await PhpDevTray.Infrastructure.Storage.AtomicJsonStore.WriteAsync(Path.Combine(root, "settings.json"), (await catalog.LoadAsync()) with { Web = stack.Configuration });
            await manager.RefreshAsync();
            await manager.StartAllAsync();
            Check(supervisor.Started.SequenceEqual(["franken-test", "caddy"]), "Start All must start the backend before Caddy.");
            var configs = Path.Combine(root, "data", "state", "caddy");
            var edge = await File.ReadAllTextAsync(Path.Combine(configs, "caddy", "Caddyfile"));
            var backend = await File.ReadAllTextAsync(Path.Combine(configs, "franken-test", "Caddyfile"));
            Check(edge.Contains("tls internal") && !edge.Contains("skip_install_trust"), "Caddy must use local CA trust installation.");
            Check(edge.Contains("https://alias.localhost") && edge.Contains("https://*.example.localhost") && !edge.Contains("disable_redirects") && !edge.Contains(" redir "), "Caddy must serve all hostnames and generate HTTPS redirects automatically.");
            Check(edge.Contains("on_demand") && edge.Contains("https://*.localhost"), "The localhost wildcard must enable individual on-demand certificates.");
            Check(backend.Contains("http://alias.localhost:9085") && backend.Contains("http://*.example.localhost:9085"), "The backend must route all site domains.");
            Check((await catalog.LoadAsync()).Web.Sites[0].AdditionalHostnames.Length == 3, "Additional hostnames must persist.");
            Check(backend.Contains("auto_https off") && backend.Contains("skip_install_trust"), "Only the HTTP backend must skip trust installation.");
            Console.WriteLine("PASS: Caddy is the default proxy and only FrankenPHP skips trust installation.");
            await manager.SetThemeAsync(ThemePreference.Dark);
            Check(manager.Snapshot.Theme == ThemePreference.Dark && (await catalog.LoadAsync()).Theme == ThemePreference.Dark,
                "Appearance must be applied in snapshots and persist without touching runtime/CLI state.");
            await manager.StopAllAsync();
            Check(supervisor.StopAllCalls == 1, "Stop All must delegate the bounded, dependency-ordered supervisor shutdown.");
            Check(manager.Notifications.History.Count == 0, "Routine initialization, service and appearance changes must not produce success notifications.");
            var failed = false;
            try { await manager.SetDefaultPhpAsync("9.9"); }
            catch (InvalidOperationException) { failed = true; }
            Check(failed && manager.Snapshot.LastError is not null, "Invalid default must fail with actionable state.");
            Check(manager.Notifications.History.Count == 1 && manager.Notifications.History[0].Severity == NotificationSeverity.Error,
                "Routine operations must still notify on failure.");
            Console.WriteLine("PASS: coordinator respects explicit startup, ordered shutdown, and invalid-default errors.");
        }
        finally
        {
            try { Directory.Delete(root, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Unsafe site input was accepted.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class RecordingSupervisor : IProcessSupervisor
    {
        public event EventHandler<ServiceSnapshot>? ServiceChanged { add { } remove { } }
        public IReadOnlyList<ServiceSnapshot> Snapshots => [];
        public List<string> Started { get; } = [];
        public List<string> Stopped { get; } = [];
        public int StopAllCalls { get; private set; }
        public bool IsRunning(string id) => false;
        public Task StartAsync(ManagedServiceDefinition definition, CancellationToken cancellationToken = default) { Started.Add(definition.Id); return Task.CompletedTask; }
        public Task StopAsync(string id, TimeSpan timeout, CancellationToken cancellationToken = default) { Stopped.Add(id); return Task.CompletedTask; }
        public Task StopAllAsync(TimeSpan timeout, CancellationToken cancellationToken = default) { StopAllCalls++; return Task.CompletedTask; }
        public Task<ProcessResult> RunAsync(ProcessCommand command, TimeSpan timeout, CancellationToken cancellationToken = default)
            => command.Arguments.Contains("-m") ? Task.FromResult(new ProcessResult(0, "[PHP Modules]\nCore\n[Zend Modules]\n", ""))
                : command.Arguments.Contains("--ini") || command.Arguments.FirstOrDefault() == "validate" ? Task.FromResult(new ProcessResult(0, "", ""))
                : throw new InvalidOperationException("Unexpected command in the recording supervisor.");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
