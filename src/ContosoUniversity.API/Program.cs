using System;
using System.Linq;
using System.Net;
using ContosoUniversity.API;
using ContosoUniversity.API.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

const string connectionVariable = "ConnectionStrings__ContosoUniversityAPIContext";

if (args.SequenceEqual(new[] { "--export-dev-schema" }))
{
    var options = new DbContextOptionsBuilder<ContosoUniversityAPIContext>()
        .UseSqlServer("Server=unused;Database=unused;Integrated Security=True").Options;
    await using var schemaContext = new ContosoUniversityAPIContext(options);
    Console.Write(schemaContext.Database.GenerateCreateScript());
    return 0;
}

var builder = WebApplication.CreateBuilder(args);
var azureDev = builder.Configuration["Hosting:Mode"] == "AzureDev";
if ((!azureDev && !builder.Environment.IsDevelopment()) ||
    (azureDev && builder.Environment.EnvironmentName != "AzureDev"))
{
    Console.Error.WriteLine("This backend can run only in isolated local Development or explicitly configured AzureDev.");
    return 1;
}

var address = builder.Configuration[WebHostDefaults.ServerUrlsKey] ?? "http://127.0.0.1:5080";
Uri url = null;
if (!azureDev && (!Uri.TryCreate(address, UriKind.Absolute, out url) ||
    url.Scheme != Uri.UriSchemeHttp || url.Host != "127.0.0.1" ||
    url.AbsolutePath != "/" || url.Query.Length != 0 ||
    url.Fragment.Length != 0 || url.UserInfo.Length != 0))
{
    Console.Error.WriteLine("Configure exactly one HTTP loopback URL (http://127.0.0.1:<port>).");
    return 1;
}

var configuredConnection = Environment.GetEnvironmentVariable(connectionVariable);
if (string.IsNullOrWhiteSpace(configuredConnection))
{
    Console.Error.WriteLine($"Set {connectionVariable} for an isolated synthetic LocalDB fixture.");
    return 1;
}

SqlConnectionStringBuilder database;
try
{
    database = new SqlConnectionStringBuilder(configuredConnection);
}
catch (ArgumentException)
{
    Console.Error.WriteLine($"Invalid SQL configuration in {connectionVariable}.");
    return 1;
}

const string localDbPrefix = @"(localdb)\";
var instance = database.DataSource.StartsWith(localDbPrefix, StringComparison.OrdinalIgnoreCase)
    ? database.DataSource[localDbPrefix.Length..]
    : string.Empty;
var systemDatabases = new[] { "master", "model", "msdb", "tempdb" };
if (!azureDev && (instance.Length == 0 || instance.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_') ||
    instance.Equals("MSSQLLocalDB", StringComparison.OrdinalIgnoreCase) ||
    instance.Equals("ProjectsV13", StringComparison.OrdinalIgnoreCase) ||
    string.IsNullOrWhiteSpace(database.InitialCatalog) ||
    systemDatabases.Contains(database.InitialCatalog, StringComparer.OrdinalIgnoreCase) ||
    !database.IntegratedSecurity || database.UserID.Length != 0 || database.Password.Length != 0 ||
    database.AttachDBFilename.Length != 0 || database.FailoverPartner.Length != 0))
{
    Console.Error.WriteLine("Use an explicitly named database on a dedicated, non-default private LocalDB instance with Windows integrated authentication.");
    return 1;
}

if (azureDev)
{
    if (!AzureDevHosting.IsValid(builder.Configuration, builder.Environment.EnvironmentName, database))
    {
        Console.Error.WriteLine("Invalid AzureDev hosting, authentication or managed-identity SQL configuration.");
        return 1;
    }
    AzureDevHosting.AddAuthentication(builder.Services, builder.Configuration);
}
else
{
    builder.WebHost.PreferHostingUrls(false);
    builder.WebHost.UseKestrel(options =>
    {
        // Do not load additional listeners from inherited Kestrel configuration.
        options.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
        options.Listen(IPAddress.Loopback, url.Port);
    });
}

var connectionString = database.ConnectionString;
builder.Services.AddDbContext<ContosoUniversityAPIContext>(options =>
    options.UseSqlServer(connectionString, sqlOptions => sqlOptions.EnableRetryOnFailure()));
builder.Services.AddControllers();
builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
    "sql", _ => new SqlReadinessCheck(connectionString), HealthStatus.Unhealthy,
    new[] { "ready" }, TimeSpan.FromSeconds(4)));

var app = builder.Build();
try
{
    if (!azureDev)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ContosoUniversityAPIContext>();
        await DbInitializer.Initialize(db);
    }
}
catch (Exception error) when (error is SqlException or DbUpdateException or RetryLimitExceededException)
{
    var reason = (error as SqlException ?? error.InnerException as SqlException) is { } sqlError
        ? $"SQL Server error {sqlError.Number}"
        : error.GetType().Name;
    Console.Error.WriteLine($"The synthetic SQL fixture could not be initialized ({reason}). Verify the dedicated LocalDB instance and its database.");
    return 1;
}

if (azureDev)
{
    app.UseAuthentication();
    app.UseAuthorization();
    AzureDevHosting.UseReadOnly(app);
}

app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

await app.RunAsync();
return 0;
