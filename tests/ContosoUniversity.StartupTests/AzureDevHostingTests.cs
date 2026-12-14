using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using ContosoUniversity.API;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ContosoUniversity.StartupTests;

[TestClass]
public sealed class AzureDevHostingTests
{
    private const string Tenant = "16b3c013-d300-468d-ac64-7eda0820b6d3";
    private const string Client = "11111111-2222-3333-4444-555555555555";
    private const string Audience = "api://contoso-university-backend";
    private const string Connection = "Server=tcp:contoso.database.windows.net,1433;Database=university-dev;Authentication=Active Directory Managed Identity;Encrypt=True;TrustServerCertificate=False";

    private static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["Hosting:Mode"] = "AzureDev", ["Database:ExpectedName"] = "university-dev",
            ["Authentication:TenantId"] = Tenant, ["Authentication:Audience"] = Audience,
            ["Authentication:FrontendClientId"] = Client
        }).Build();

    [TestMethod]
    public void DevRequiresExplicitEnvironmentAndPasswordlessEncryptedSql()
    {
        var config = Configuration();
        Assert.IsTrue(AzureDevHosting.IsValid(config, "AzureDev", new(Connection)));
        foreach (var environment in new[] { "Production", "Development", "Staging", "QA" })
            Assert.IsFalse(AzureDevHosting.IsValid(config, environment, new(Connection)));
        foreach (var suffix in new[]
        {
            ";Password=not-a-secret", ";User ID=other-identity", ";TrustServerCertificate=True",
            ";Encrypt=False", ";Database=university-production", ";Server=tcp:other.example.org,1433",
            ";Authentication=Active Directory Default", ";Integrated Security=True"
        })
            Assert.IsFalse(AzureDevHosting.IsValid(config, "AzureDev", new(Connection + suffix)), suffix);
        config["Authentication:Audience"] = "https://management.azure.com/";
        Assert.IsFalse(AzureDevHosting.IsValid(config, "AzureDev", new(Connection)));
        config["Authentication:Audience"] = "db36f240-838a-4ef2-839a-ed3fb19eab0e";
        config["AZURE_CLIENT_ID"] = Client;
        Assert.IsTrue(AzureDevHosting.IsValid(config, "AzureDev", new(Connection + $";User ID={Client}")));
        Assert.IsFalse(AzureDevHosting.IsValid(config, "AzureDev", new(Connection)));
        Assert.IsFalse(AzureDevHosting.IsValid(config, "AzureDev", new(Connection + ";User ID=00000000-0000-0000-0000-000000000001")));
        config["AZURE_CLIENT_ID"] = "invalid";
        Assert.IsFalse(AzureDevHosting.IsValid(config, "AzureDev", new(Connection + ";User ID=invalid")));
    }

    [TestMethod]
    public async Task SignedTokensEnforceIssuerAudienceLifetimeCallerAndAppRole()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test-key" };
        var issuer = $"https://login.microsoftonline.com/{Tenant}/v2.0";
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        AzureDevHosting.AddAuthentication(builder.Services, Configuration());
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var metadata = new OpenIdConnectConfiguration { Issuer = issuer };
            metadata.SigningKeys.Add(key);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
        });
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        AzureDevHosting.UseReadOnly(app);
        app.MapGet("/api/probe", () => "authorized");
        app.MapPost("/api/probe", () => "must not execute");
        app.MapGet("/health/live", () => "Healthy").AllowAnonymous();
        await app.StartAsync();
        using var http = app.GetTestClient();
        Assert.AreEqual(HttpStatusCode.OK, (await http.GetAsync("/health/live")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/probe")).StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await http.PostAsync("/api/probe", null)).StatusCode);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            Token(issuer, Audience, Client, "University.Read"));
        Assert.AreEqual(HttpStatusCode.Forbidden, (await http.PostAsync("/api/probe", null)).StatusCode);

        string Token(string tokenIssuer, string audience, string caller, string role, bool expired = false, bool delegated = false)
        {
            var claims = new List<Claim> { new("azp", caller), new("roles", role) };
            if (delegated) claims.Add(new("scp", "University.Read"));
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                tokenIssuer, audience, claims, DateTime.UtcNow.AddMinutes(-20),
                expired ? DateTime.UtcNow.AddMinutes(-10) : DateTime.UtcNow.AddMinutes(10),
                new SigningCredentials(key, SecurityAlgorithms.RsaSha256)));
        }
        var signed = Token(issuer, Audience, Client, "University.Read").Split('.');
        var forged = $"{signed[0]}.{signed[1]}.{Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(256))}";

        foreach (var (token, expected) in new[]
        {
            (Token(issuer, Audience, Client, "University.Read"), HttpStatusCode.OK),
            (Token($"https://sts.windows.net/{Tenant}/", Audience, Client, "University.Read"), HttpStatusCode.OK),
            (Token("https://issuer.invalid", Audience, Client, "University.Read"), HttpStatusCode.Unauthorized),
            (Token(issuer, "api://other", Client, "University.Read"), HttpStatusCode.Unauthorized),
            (Token(issuer, Audience, Client, "University.Read", expired: true), HttpStatusCode.Unauthorized),
            (Token(issuer, Audience, "other-client", "University.Read"), HttpStatusCode.Forbidden),
            (Token(issuer, Audience, Client, "University.Write"), HttpStatusCode.Forbidden),
            (Token(issuer, Audience, Client, "University.Read", delegated: true), HttpStatusCode.Forbidden),
            (forged, HttpStatusCode.Unauthorized),
            ("not-a-jwt", HttpStatusCode.Unauthorized)
        })
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.AreEqual(expected, (await http.GetAsync("/api/probe")).StatusCode);
        }
    }
}
