using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SecurityService.Configuration;
using Shouldly;
using Xunit;

namespace SecurityService.UnitTests.Configuration;

public sealed class SecurityServiceHttpsTests
{
    [Fact]
    public async Task Renewed_certificate_is_used_for_new_connections_after_invalid_replacement()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"security-https-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            using X509Certificate2 original = CreateCertificate(DateTimeOffset.UtcNow.AddMinutes(30));
            using X509Certificate2 renewed = CreateCertificate(DateTimeOffset.UtcNow.AddDays(2));
            string path = Path.Combine(directory, "server.pfx");
            const string password = "test-password";
            File.WriteAllBytes(path, original.Export(X509ContentType.Pfx, password));

            var builder = WebApplication.CreateBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceOptions:KestrelOptions:Path"] = path,
                ["ServiceOptions:KestrelOptions:Password"] = password
            });
            SecurityServiceHttps.Configure(builder);
            await using WebApplication app = builder.Build();
            app.Urls.Add("https://127.0.0.1:0");
            app.MapGet("/", () => "ready");
            await app.StartAsync(TestContext.Current.CancellationToken);
            string address = app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single();

            using HttpClient existing = CreateClient(original);
            (await existing.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
            File.WriteAllText(path, "incomplete");
            await Task.Delay(TimeSpan.FromSeconds(6), TestContext.Current.CancellationToken);
            using (HttpClient probe = CreateClient(original))
            {
                (await probe.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
            }

            File.WriteAllBytes(path + ".new", renewed.Export(X509ContentType.Pfx, password));
            File.Move(path + ".new", path, overwrite: true);
            using HttpClient renewedClient = CreateClient(renewed);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            while (true)
            {
                try
                {
                    (await renewedClient.GetStringAsync(address, timeout.Token)).ShouldBe("ready");
                    break;
                }
                catch (HttpRequestException) when (!timeout.IsCancellationRequested)
                {
                    await Task.Delay(200, timeout.Token);
                }
            }

            (await existing.GetStringAsync(address, TestContext.Current.CancellationToken)).ShouldBe("ready");
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static X509Certificate2 CreateCertificate(DateTimeOffset expiry)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), expiry);
    }

    private static HttpClient CreateClient(X509Certificate2 trustedCertificate)
    {
        var handler = new SocketsHttpHandler { UseProxy = false };
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
            DisableCertificateDownloads = true
        };
        policy.CustomTrustStore.Add(trustedCertificate);
        handler.SslOptions.CertificateChainPolicy = policy;
        handler.SslOptions.AllowTlsResume = false;
        return new HttpClient(handler);
    }
}
