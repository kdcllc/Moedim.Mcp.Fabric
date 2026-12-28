using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AwesomeAssertions;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using Moedim.Mcp.Fabric.Configuration;
using Moedim.Mcp.Fabric.Services.Http;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class MsalOnBehalfOfClientTests
{
    private static FabricAuthOptions Options() => new()
    {
        TenantId = "11111111-1111-1111-1111-111111111111",
        ClientId = "22222222-2222-2222-2222-222222222222"
    };

    private static MsalOnBehalfOfClient Create(FabricAuthOptions options)
        => new(Microsoft.Extensions.Options.Options.Create(options));

    [Fact]
    public void Constructor_WithClientSecret_Builds()
    {
        var options = Options();
        options.ClientSecret = "placeholder-not-a-secret";

        var action = () => Create(options);

        action.Should().NotThrow();
    }

    [Fact]
    public void Constructor_WithCertificate_LoadsPfxAndBuilds()
    {
        var directory = Directory.CreateTempSubdirectory("obo-cert-");
        try
        {
            const string password = "placeholder-not-a-secret";
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=obo-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            var options = Options();
            options.ClientCertificatePath = Path.Combine(directory.FullName, "client.pfx");
            options.ClientCertificatePassword = password;
            File.WriteAllBytes(options.ClientCertificatePath, certificate.Export(X509ContentType.Pfx, password));

            var action = () => Create(options);

            action.Should().NotThrow();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("33333333-3333-3333-3333-333333333333")]
    public void Constructor_WithManagedIdentity_Builds(string? identityClientId)
    {
        var options = Options();
        options.UseManagedIdentity = true;
        options.ManagedIdentityClientId = identityClientId;

        var action = () => Create(options);

        action.Should().NotThrow();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("placeholder-not-a-secret", true)]
    public void Constructor_WithoutExactlyOneCredential_Throws(string? secret, bool useManagedIdentity)
    {
        var options = Options();
        options.ClientSecret = secret;
        options.UseManagedIdentity = useManagedIdentity;

        var action = () => Create(options);

        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ToAccessToken_FromAuthenticationResult_MapsTokenAndExpiry()
    {
        var expiresOn = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var result = new AuthenticationResult(
            "downstream-token",
            isExtendedLifeTimeToken: false,
            uniqueId: "user",
            expiresOn,
            extendedExpiresOn: expiresOn.AddHours(1),
            tenantId: "tenant",
            account: null,
            idToken: null,
            scopes: ["scope-a"],
            correlationId: Guid.Empty);

        var token = MsalOnBehalfOfClient.ToAccessToken(result);

        token.Token.Should().Be("downstream-token");
        token.ExpiresOn.Should().Be(expiresOn);
    }
}
