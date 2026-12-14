using System;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace ContosoUniversity.API;

public static class AzureDevHosting
{
    public static bool IsValid(IConfiguration configuration, string environment, SqlConnectionStringBuilder sql)
    {
        return environment == "AzureDev" &&
            configuration["Hosting:Mode"] == "AzureDev" &&
            Guid.TryParse(configuration["Authentication:TenantId"], out var tenant) && tenant != Guid.Empty &&
            Guid.TryParse(configuration["Authentication:FrontendClientId"], out var client) && client != Guid.Empty &&
            (Guid.TryParse(configuration["Authentication:Audience"], out var audienceId) && audienceId != Guid.Empty ||
             Uri.TryCreate(configuration["Authentication:Audience"], UriKind.Absolute, out var audience) &&
             audience.Scheme == "api" && audience.Query.Length == 0 && audience.Fragment.Length == 0) &&
            sql.DataSource.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase) &&
            sql.DataSource.EndsWith(".database.windows.net,1433", StringComparison.OrdinalIgnoreCase) &&
            sql.DataSource.Length > "tcp:.database.windows.net,1433".Length &&
            sql.InitialCatalog == configuration["Database:ExpectedName"] &&
            !string.IsNullOrWhiteSpace(sql.InitialCatalog) &&
            !new[] { "master", "model", "msdb", "tempdb" }.Contains(sql.InitialCatalog, StringComparer.OrdinalIgnoreCase) &&
            sql.Authentication == SqlAuthenticationMethod.ActiveDirectoryManagedIdentity &&
            sql.Encrypt == SqlConnectionEncryptOption.Mandatory && !sql.TrustServerCertificate &&
            !sql.IntegratedSecurity && IsSqlIdentityConfigured(configuration, sql.UserID) && sql.Password.Length == 0 &&
            sql.AttachDBFilename.Length == 0 && sql.FailoverPartner.Length == 0;
    }

    private static bool IsSqlIdentityConfigured(IConfiguration configuration, string userId)
    {
        var clientId = configuration["AZURE_CLIENT_ID"];
        return string.IsNullOrEmpty(clientId) && userId.Length == 0 ||
            Guid.TryParse(clientId, out var identity) && identity != Guid.Empty &&
            Guid.TryParse(userId, out var selectedIdentity) && selectedIdentity == identity;
    }

    public static void AddAuthentication(IServiceCollection services, IConfiguration configuration)
    {
        var tenant = configuration["Authentication:TenantId"];
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.Authority = $"https://login.microsoftonline.com/{tenant}/v2.0";
            options.Audience = configuration["Authentication:Audience"];
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuers = new[]
                {
                    $"https://login.microsoftonline.com/{tenant}/v2.0",
                    $"https://sts.windows.net/{tenant}/"
                },
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                ClockSkew = TimeSpan.FromMinutes(1)
            };
        });
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireAssertion(context => IsFrontend(context.User, configuration["Authentication:FrontendClientId"]))
                .Build();
        });
    }

    public static bool IsFrontend(ClaimsPrincipal user, string frontendClientId) =>
        user.Identity?.IsAuthenticated == true &&
        !user.HasClaim(claim => claim.Type == "scp") &&
        user.HasClaim("roles", "University.Read") &&
        (user.FindFirstValue("azp") ?? user.FindFirstValue("appid")) == frontendClientId;

    public static void UseReadOnly(WebApplication app) =>
        app.Use(async (context, next) =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next(context);
        });
}
