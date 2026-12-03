using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using PhpDevTray.Core;
using PhpDevTray.Infrastructure.Processes;
using PhpDevTray.Infrastructure.Runtimes;

namespace PhpDevTray.Checks;

internal static class LocalhostHttpsChecks
{
    public static async Task RunAsync(string executable)
    {
        var root = Directory.CreateTempSubdirectory("PhpDevTrayLocalhostHttps-").FullName;
        await using var supervisor = new WindowsProcessSupervisor();
        try
        {
            var httpPort = FreePort();
            var httpsPort = FreePort();
            while (httpsPort == httpPort) httpsPort = FreePort();
            var storage = Path.Combine(root, "data", "caddy");
            var rootCertificate = Path.Combine(storage, "pki", "authorities", "local", "root.crt");

            var site = new WebSite("app.localhost", root, "php:8.6") { AdditionalHostnames = ["*.localhost"] };
            await CaddyStack.EnsureSiteFileAsync(root, site, default);
            await File.AppendAllTextAsync(CaddyStack.SiteFile(root, site), "respond \"localhost-route\"\n");
            var explicitSite = site with { Hostname = "explicit.localhost", AdditionalHostnames = [] };
            await CaddyStack.EnsureSiteFileAsync(root, explicitSite, default);
            await File.AppendAllTextAsync(CaddyStack.SiteFile(root, explicitSite), "respond \"localhost-route\"\n");
            var stack = new CaddyStack(Path.GetFullPath(executable), []) { Sites = [site, explicitSite] };
            stack.Validate();
            var prepared = await stack.PrepareAsync(root, supervisor,
                new AppSettings { PhpInstallations = [new() { Id = "php:8.6", Channel = "8.6", Version = "8.6.0", Directory = root, Port = FreePort() }] }, default);
            var generatedPath = prepared.Single().Command.Arguments.Last();
            var generated = await File.ReadAllTextAsync(generatedPath);
            // Use isolated ports and a test-only trust store. Keep all generated
            // routes, TLS policies and redirect logic unchanged.
            generated = generated.Insert(generated.IndexOf('{') + 1,
                $"\n skip_install_trust\n http_port {httpPort}\n https_port {httpsPort}\n");
            await File.WriteAllTextAsync(generatedPath, generated);
            await supervisor.StartAsync(Definition(generatedPath));
            using var ca = X509Certificate2.CreateFromPem(await File.ReadAllTextAsync(rootCertificate));
            using var client = Client(validate: true, ca);
            foreach (var host in new[] { "app.localhost", "first.localhost", "second.localhost", "explicit.localhost" })
            {
                var url = $"https://{host}:{httpsPort}/";
                using var redirect = await client.GetAsync($"http://{host}:{httpPort}/");
                Require(redirect.StatusCode == HttpStatusCode.PermanentRedirect && redirect.Headers.Location?.AbsoluteUri == $"https://{host}/",
                    $"Automatic HTTPS redirect failed for {host}: {redirect.StatusCode}, {redirect.Headers.Location}; expected {url}.");
                Require(await client.GetStringAsync(url) == "localhost-route", $"Incorrect HTTPS route for {host}.");
            }
            // An unconfigured SNI must not inherit the internal on-demand policy.
            foreach (var host in new[] { "unconfigured.invalid", "nested.first.localhost" })
            {
                try
                {
                    using var unknown = Client(validate: false);
                    await unknown.GetAsync($"https://{host}:{httpsPort}/");
                    throw new InvalidOperationException($"An unconfigured domain obtained a TLS certificate: {host}.");
                }
                catch (HttpRequestException) { }
            }
            await supervisor.StopAsync("caddy", TimeSpan.FromSeconds(10));
            await supervisor.StartAsync(Definition(generatedPath));
            using (var afterRestart = Client(validate: true, ca))
                Require(await afterRestart.GetStringAsync($"https://first.localhost:{httpsPort}/") == "localhost-route",
                    "An individual certificate did not survive restart.");
            Console.WriteLine("PASS: real Caddy HTTPS validates exact SANs and the local CA for *.localhost, automatic redirects, cached certificates after restart, and rejection of unknown SNI.");

            ManagedServiceDefinition Definition(string path) => new()
            {
                Id = "caddy", DisplayName = "Localhost HTTPS fixture", Kind = ServiceKind.Caddy,
                Command = new() { ExecutablePath = Path.GetFullPath(executable), Arguments = ["run", "--config", path] },
                HealthEndpoints = [new(HealthCheckKind.Tcp, "127.0.0.1", httpsPort)],
                LogDirectory = Path.Combine(root, "logs")
            };
        }
        catch
        {
            foreach (var log in Directory.Exists(Path.Combine(root, "logs"))
                ? Directory.EnumerateFiles(Path.Combine(root, "logs"), "*", SearchOption.AllDirectories) : [])
                Console.Error.WriteLine(await File.ReadAllTextAsync(log));
            throw;
        }
        finally
        {
            await supervisor.StopAllAsync(TimeSpan.FromSeconds(10));
            Directory.Delete(root, true);
        }
    }

    private static HttpClient Client(bool validate, X509Certificate2? ca = null)
    {
        var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
        handler.ConnectCallback = async (context, token) =>
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try { await socket.ConnectAsync(IPAddress.Loopback, context.DnsEndPoint.Port, token); }
            catch { socket.Dispose(); throw; }
            return new NetworkStream(socket, ownsSocket: true);
        };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, presentedChain, errors) =>
        {
            if (!validate) return true; // Only the negative SNI probe.
            if (certificate is null || errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)) return false;
            using var leaf = new X509Certificate2(certificate);
            // Explicit SAN equality also catches *.localhost even on clients
            // whose built-in wildcard matcher accepts a single-label suffix.
            var names = leaf.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single().EnumerateDnsNames().ToArray();
            if (names.Length != 1 || names[0].Contains('*')) return false;
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(ca!);
            if (presentedChain is not null)
                foreach (var element in presentedChain.ChainElements)
                    chain.ChainPolicy.ExtraStore.Add(element.Certificate);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            if (chain.ChainPolicy.ApplicationPolicy.Count == 0)
                chain.ChainPolicy.ApplicationPolicy.Add(new("1.3.6.1.5.5.7.3.1"));
            return chain.Build(leaf);
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
