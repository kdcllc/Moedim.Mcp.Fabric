using AwesomeAssertions;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

/// <summary>Tests for the authentication and HTTP option contracts.</summary>
public sealed class AuthHttpOptionsTests
{
    private const string Tenant = "11111111-2222-3333-4444-555555555555";

    private static FabricAuthOptions ValidAuth() => new()
    {
        Enabled = true,
        TenantId = Tenant,
        ClientId = "client",
        ClientSecret = "placeholder",
    };

    private static ValidateOptionsResult ValidateAuth(FabricAuthOptions options)
        => new FabricAuthOptionsValidator().Validate(null, options);

    private static ValidateOptionsResult ValidateHttp(HttpServerOptions options, bool authEnabled = true)
        => new HttpServerOptionsValidator(Options.Create(new FabricAuthOptions { Enabled = authEnabled }))
            .Validate(null, options);

    private static HttpServerOptions Exposed(string bindAddress = "0.0.0.0")
        => new() { BindAddress = bindAddress, AllowedHosts = ["mcp.example.com"] };

    /// <summary>Verifies FabricAuthOptions WhenCreated HasDocumentedDefaults.</summary>
    [Fact]
    public void FabricAuthOptions_WhenCreated_HasDocumentedDefaults()
    {
        var options = new FabricAuthOptions();

        FabricAuthOptions.SectionName.Should().Be("Authentication");
        options.Enabled.Should().BeFalse();
        options.Instance.Should().Be("https://login.microsoftonline.com/");
        options.TenantId.Should().BeNull();
        options.ClientId.Should().BeNull();
        options.Audience.Should().BeNull();
        options.Scope.Should().Be("access_as_user");
        options.ClientSecret.Should().BeNull();
        options.ClientCertificatePath.Should().BeNull();
        options.ClientCertificatePassword.Should().BeNull();
        options.UseManagedIdentity.Should().BeFalse();
        options.ManagedIdentityClientId.Should().BeNull();
        options.TokenCacheSizeLimitMb.Should().Be(100);
        options.TokenCacheExpirationMinutes.Should().Be(60);
    }

    /// <summary>Verifies GetAudience WithOrWithoutAudience ReturnsEffectiveAudience.</summary>
    [Theory]
    [InlineData(null, "api://client")]
    [InlineData("api://custom", "api://custom")]
    public void GetAudience_WithOrWithoutAudience_ReturnsEffectiveAudience(string? audience, string expected)
        => new FabricAuthOptions { ClientId = "client", Audience = audience }.GetAudience().Should().Be(expected);

    /// <summary>Verifies GetAuthority WithOrWithoutTrailingSlash ReturnsV2Authority.</summary>
    [Theory]
    [InlineData("https://login.microsoftonline.com/")]
    [InlineData("https://login.microsoftonline.com")]
    public void GetAuthority_WithOrWithoutTrailingSlash_ReturnsV2Authority(string instance)
        => new FabricAuthOptions { Instance = instance, TenantId = Tenant }.GetAuthority()
            .Should().Be($"https://login.microsoftonline.com/{Tenant}/v2.0");

    /// <summary>Verifies Validate WithDisabledAuthAndNothingConfigured Succeeds.</summary>
    [Fact]
    public void Validate_WithDisabledAuthAndNothingConfigured_Succeeds()
        => ValidateAuth(new FabricAuthOptions { Instance = "bad", TokenCacheSizeLimitMb = 0 }).Succeeded.Should().BeTrue();

    /// <summary>Verifies Validate WithExactlyOneCredentialSource Succeeds.</summary>
    [Theory]
    [InlineData("secret")]
    [InlineData("certificate")]
    [InlineData("identity")]
    public void Validate_WithExactlyOneCredentialSource_Succeeds(string source)
    {
        var options = ValidAuth();
        options.ClientSecret = source == "secret" ? "placeholder" : null;
        options.ClientCertificatePath = source == "certificate" ? "/certs/app.pfx" : null;
        options.UseManagedIdentity = source == "identity";

        ValidateAuth(options).Succeeded.Should().BeTrue();
    }

    /// <summary>Verifies Validate WithZeroOrSeveralCredentialSources Fails.</summary>
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("placeholder", "/certs/app.pfx", false)]
    [InlineData("placeholder", null, true)]
    [InlineData(null, "/certs/app.pfx", true)]
    [InlineData("placeholder", "/certs/app.pfx", true)]
    public void Validate_WithZeroOrSeveralCredentialSources_Fails(string? secret, string? certificate, bool identity)
    {
        var options = ValidAuth();
        options.ClientSecret = secret;
        options.ClientCertificatePath = certificate;
        options.UseManagedIdentity = identity;

        ValidateAuth(options).FailureMessage.Should().Contain("Authentication:ClientSecret");
    }

    /// <summary>Verifies Validate WithBadTenantId Fails.</summary>
    [Theory]
    [InlineData(null, "Authentication:TenantId is required when Authentication:Enabled is true")]
    [InlineData("contoso.onmicrosoft.com", "Authentication:TenantId must be a GUID")]
    public void Validate_WithBadTenantId_Fails(string? tenantId, string expected)
    {
        var options = ValidAuth();
        options.TenantId = tenantId;

        ValidateAuth(options).FailureMessage.Should().Be(expected);
    }

    /// <summary>Verifies Validate WithoutClientId Fails.</summary>
    [Fact]
    public void Validate_WithoutClientId_Fails()
    {
        var options = ValidAuth();
        options.ClientId = " ";

        ValidateAuth(options).FailureMessage.Should().Be("Authentication:ClientId is required when Authentication:Enabled is true");
    }

    /// <summary>Verifies Validate WithNonHttpsInstance Fails.</summary>
    [Theory]
    [InlineData("http://login.microsoftonline.com/")]
    [InlineData("login.microsoftonline.com")]
    [InlineData("")]
    public void Validate_WithNonHttpsInstance_Fails(string instance)
    {
        var options = ValidAuth();
        options.Instance = instance;

        ValidateAuth(options).FailureMessage.Should().Contain("Authentication:Instance");
    }

    /// <summary>Verifies Validate WithCacheLimits EnforcesRanges.</summary>
    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(4096, 1440, true)]
    [InlineData(0, 60, false)]
    [InlineData(4097, 60, false)]
    [InlineData(100, 0, false)]
    [InlineData(100, 1441, false)]
    public void Validate_WithCacheLimits_EnforcesRanges(int sizeMb, int minutes, bool valid)
    {
        var options = ValidAuth();
        options.TokenCacheSizeLimitMb = sizeMb;
        options.TokenCacheExpirationMinutes = minutes;

        ValidateAuth(options).Succeeded.Should().Be(valid);
    }

    /// <summary>Verifies HttpServerOptions WhenCreated HasDocumentedDefaults.</summary>
    [Fact]
    public void HttpServerOptions_WhenCreated_HasDocumentedDefaults()
    {
        var options = new HttpServerOptions();

        HttpServerOptions.SectionName.Should().Be("Http");
        options.BindAddress.Should().Be("localhost");
        options.AllowedHosts.Should().BeEmpty();
        options.AllowedOrigins.Should().BeEmpty();
        options.PublicBaseUrl.Should().BeNull();
        options.TrustForwardedHeaders.Should().BeFalse();
        options.KnownProxies.Should().BeEmpty();
        options.KnownNetworks.Should().BeEmpty();
    }

    /// <summary>Verifies IsLoopbackBind WithAddress ReturnsExpected.</summary>
    [Theory]
    [InlineData("localhost", true)]
    [InlineData("LocalHost", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("[::1]", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.0.0.5", false)]
    public void IsLoopbackBind_WithAddress_ReturnsExpected(string address, bool expected)
        => new HttpServerOptions { BindAddress = address }.IsLoopbackBind().Should().Be(expected);

    /// <summary>Verifies Validate WithLoopbackBindAndAuthDisabled Succeeds.</summary>
    [Fact]
    public void Validate_WithLoopbackBindAndAuthDisabled_Succeeds()
        => ValidateHttp(new HttpServerOptions(), authEnabled: false).Succeeded.Should().BeTrue();

    /// <summary>Verifies Validate WithExposedBindAuthAndHosts Succeeds.</summary>
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("*")]
    [InlineData("Any")]
    [InlineData("10.0.0.5")]
    [InlineData("::")]
    public void Validate_WithExposedBindAuthAndHosts_Succeeds(string address)
        => ValidateHttp(Exposed(address)).Succeeded.Should().BeTrue();

    /// <summary>Verifies Validate WithUnknownBindAddress Fails.</summary>
    [Theory]
    [InlineData("example.com")]
    public void Validate_WithUnknownBindAddress_Fails(string address)
        => ValidateHttp(Exposed(address)).FailureMessage.Should().Contain("Http:BindAddress");

    /// <summary>Verifies Validate WithExposedBindAndAuthDisabled Fails.</summary>
    [Fact]
    public void Validate_WithExposedBindAndAuthDisabled_Fails()
        => ValidateHttp(Exposed(), authEnabled: false).FailureMessage
            .Should().Be("Http:BindAddress '0.0.0.0' is not loopback; set Authentication:Enabled=true to expose the server");

    /// <summary>Verifies Validate WithExposedBindAndNoAllowedHosts Fails.</summary>
    [Fact]
    public void Validate_WithExposedBindAndNoAllowedHosts_Fails()
        => ValidateHttp(new HttpServerOptions { BindAddress = "0.0.0.0" }).FailureMessage
            .Should().Contain("Http:AllowedHosts");

    /// <summary>Verifies Validate WithPublicBaseUrl RequiresAbsoluteHttpUri.</summary>
    [Theory]
    [InlineData("https://mcp.example.com", true)]
    [InlineData("https://mcp.example.com/", true)]
    [InlineData("http://localhost:8080", true)]
    [InlineData("/relative", false)]
    [InlineData("ftp://mcp.example.com", false)]
    public void Validate_WithPublicBaseUrl_RequiresAbsoluteHttpUri(string url, bool valid)
        => ValidateHttp(new HttpServerOptions { PublicBaseUrl = url }).Succeeded.Should().Be(valid);

    /// <summary>Verifies Validate WithAllowedOrigin RequiresHttpOrigin.</summary>
    [Theory]
    [InlineData("https://app.example.com", true)]
    [InlineData("http://localhost:3000", true)]
    [InlineData("app.example.com", false)]
    [InlineData("ftp://app.example.com", false)]
    [InlineData("https://app.example.com/path", false)]
    [InlineData("https://app.example.com?q=1", false)]
    [InlineData("https://user@app.example.com", false)]
    public void Validate_WithAllowedOrigin_RequiresHttpOrigin(string origin, bool valid)
        => ValidateHttp(new HttpServerOptions { AllowedOrigins = [origin] }).Succeeded.Should().Be(valid);

    // Backlog B1
    [Theory]
    [InlineData("https://login.microsoftonline.com/", null, $"https://sts.windows.net/{Tenant}/")]
    [InlineData("https://LOGIN.microsoftonline.com", "https://ignored.example/", $"https://sts.windows.net/{Tenant}/")]
    [InlineData("https://login.microsoftonline.us/", null, null)]
    [InlineData("https://login.microsoftonline.us/", " ", null)]
    [InlineData("https://login.microsoftonline.us/", "https://v1.example/", "https://v1.example/")]
    public void GetValidIssuers_WithInstance_ReturnsDerivedIssuers(string instance, string? v1Issuer, string? expectedV1)
    {
        var options = new FabricAuthOptions { Instance = instance, TenantId = Tenant, V1Issuer = v1Issuer };

        string[] expected = expectedV1 is null ? [options.GetAuthority()] : [options.GetAuthority(), expectedV1];

        options.GetValidIssuers().Should().Equal(expected);
    }

    // Backlog B1
    [Theory]
    [InlineData(null, true)]
    [InlineData("https://sts.example/tenant/", true)]
    [InlineData("http://sts.example/tenant/", false)]
    [InlineData("sts.example", false)]
    public void Validate_WithV1Issuer_RequiresAbsoluteHttpsUri(string? issuer, bool valid)
    {
        var options = ValidAuth();
        options.V1Issuer = issuer;

        var result = ValidateAuth(options);

        result.Succeeded.Should().Be(valid);
        if (!valid)
        {
            result.FailureMessage.Should().Contain("Authentication:V1Issuer");
        }
    }

    // Backlog B7
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void IsLoopbackBind_WithBlankAddress_ReturnsTrue(string? address)
    {
        var options = new HttpServerOptions { BindAddress = address! };

        options.IsLoopbackBind().Should().BeTrue();
        ValidateHttp(options, authEnabled: false).Succeeded.Should().BeTrue();
    }

    // Backlog B7
    [Theory]
    [InlineData("1")]
    [InlineData("10.1")]
    [InlineData("10.0.1")]
    [InlineData("010.0.0.1")]
    [InlineData("0x7f.0.0.1")]
    [InlineData("10.0.0.5:80")]
    [InlineData("[2001:db8::1]:80")]
    public void Validate_WithIpShortForm_Fails(string address)
        => ValidateHttp(Exposed(address)).FailureMessage.Should().Contain("Http:BindAddress");

    // Backlog B7
    [Theory]
    [InlineData("192.168.1.10")]
    [InlineData("2001:db8::1")]
    [InlineData("[2001:db8::1]")]
    public void Validate_WithFullIpAddress_Succeeds(string address)
        => ValidateHttp(Exposed(address)).Succeeded.Should().BeTrue();

    // Backlog B13
    [Theory]
    [InlineData("10.0.0.1", true)]
    [InlineData("2001:db8::1", true)]
    [InlineData("10.1", false)]
    [InlineData("proxy.example", false)]
    [InlineData("10.0.0.0/8", false)]
    [InlineData("", false)]
    public void Validate_WithKnownProxy_RequiresIpAddress(string proxy, bool valid)
    {
        var result = ValidateHttp(new HttpServerOptions { KnownProxies = [proxy] });

        result.Succeeded.Should().Be(valid);
        if (!valid)
        {
            result.FailureMessage.Should().Contain("Http:KnownProxies");
        }
    }

    // Backlog B13
    [Theory]
    [InlineData("10.0.0.0/8", true)]
    [InlineData("10.0.0.1/32", true)]
    [InlineData("0.0.0.0/0", true)]
    [InlineData("2001:db8::/32", true)]
    [InlineData("10.0.0.0", false)]
    [InlineData("10.0.0.0/33", false)]
    [InlineData("10.0.0.0/-1", false)]
    [InlineData("10/8", false)]
    [InlineData("10.0.0.0/8/8", false)]
    [InlineData("", false)]
    public void Validate_WithKnownNetwork_RequiresCidr(string network, bool valid)
    {
        var result = ValidateHttp(new HttpServerOptions { KnownNetworks = [network] });

        result.Succeeded.Should().Be(valid);
        if (!valid)
        {
            result.FailureMessage.Should().Contain("Http:KnownNetworks");
        }
    }

    // Backlog B14
    [Theory]
    [InlineData("https://mcp.example.com/base")]
    [InlineData("https://mcp.example.com?q=1")]
    public void Validate_WithPublicBaseUrlBeyondRoot_Fails(string url)
        => ValidateHttp(new HttpServerOptions { PublicBaseUrl = url }).FailureMessage
            .Should().Be("Http:PublicBaseUrl must be an absolute http or https URI without a path");
}
