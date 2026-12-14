using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ContosoUniversity.StartupTests;

[TestClass]
public sealed class SqlFixtureTests
{
    [TestMethod]
    public async Task ReviewedSchemaAndSyntheticSeedServeRealApiAndOptionalFrontend()
    {
        var bundle = AppContext.BaseDirectory;
        var api = Path.Combine(bundle, "api", "ContosoUniversity.API.dll");
        Assert.IsTrue(File.Exists(api), "Publish the tested API into the test bundle's api directory.");
        var instance = "ContosoDevCheck_" + Guid.NewGuid().ToString("N")[..12];
        var directory = Path.Combine(bundle, "fixtures", instance);
        Directory.CreateDirectory(directory);
        Process? backend = null;
        Process? frontend = null;
        var server = $@"(localdb)\{instance}";
        try
        {
            await LocalDb("create", instance, "-s");
            var master = $"Server={server};Database=master;Integrated Security=True;TrustServerCertificate=True";
            await Execute(master, $"CREATE DATABASE [ContosoFixture] ON (NAME=N'fixture', FILENAME=N'{SqlPath("fixture.mdf")}') LOG ON (NAME=N'fixture_log', FILENAME=N'{SqlPath("fixture_log.ldf")}');");
            var connection = $"Server={server};Database=ContosoFixture;Integrated Security=True;TrustServerCertificate=True";
            foreach (var _ in Enumerable.Range(0, 2))
                foreach (var script in new[] { "001-dev-baseline.sql", "002-dev-synthetic-records.sql" })
                    await Execute(connection, (await File.ReadAllTextAsync(Path.Combine(bundle, "database", script))).Replace("$(DatabaseName)", "ContosoFixture"));
            await Execute(connection, "IF (SELECT COUNT(*) FROM dbo.tbl_Student) <> 1 OR (SELECT COUNT(*) FROM dbo.tbl_StudentCourse) <> 1 THROW 51010, 'Synthetic fixture is not rerun-safe.', 1;");
            var wrongDatabase = (await File.ReadAllTextAsync(Path.Combine(bundle, "database", "001-dev-baseline.sql"))).Replace("$(DatabaseName)", "WrongDatabase");
            try
            {
                await Execute(connection, wrongDatabase);
                Assert.Fail("Schema accepted a mismatched database.");
            }
            catch (SqlException error) { Assert.AreEqual(51000, error.Number); }
            var port = Port();
            backend = Start(api, port, new() { ["ConnectionStrings__ContosoUniversityAPIContext"] = connection });
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(30) };
            await WaitForHealth(http, "/health/ready", backend);
            foreach (var route in new[] { "Students", "Instructors", "Courses", "Departments" })
            {
                using var result = JsonDocument.Parse(await http.GetStringAsync($"/api/{route}"));
                Assert.AreEqual(1, result.RootElement.GetProperty("count").GetInt32(), route);
            }
            using var search = JsonDocument.Parse(await http.GetStringAsync("/api/Students/Search?name=Synthetic"));
            var id = search.RootElement.GetProperty("students")[0].GetProperty("id").GetInt32();
            using var detail = JsonDocument.Parse(await http.GetStringAsync($"/api/Students/{id}"));
            Assert.AreEqual("Synthetic", detail.RootElement.GetProperty("firstName").GetString());

            var frontendAssembly = Environment.GetEnvironmentVariable("CU_FRONTEND_ASSEMBLY");
            if (!string.IsNullOrEmpty(frontendAssembly))
            {
                var frontendPort = Port();
                frontend = Start(frontendAssembly, frontendPort, new() { ["Api__Address"] = $"http://127.0.0.1:{port}/" });
                using var ui = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{frontendPort}"), Timeout = TimeSpan.FromSeconds(30) };
                await WaitForHealth(ui, "/health/ready", frontend);
                foreach (var (route, text) in new[]
                {
                    ("/Students", "Student One"), ("/Students?SearchString=Student", "Student One"),
                    ($"/Students/Details/{id}", "Student One"), ("/Courses", "Calculus"),
                    ("/Departments", "Mathematics"), ("/Instructors", "Instructor")
                })
                    StringAssert.Contains(await ui.GetStringAsync(route), text, route);
                Console.WriteLine("PASS: Real frontend-to-backend SQL list/search/detail contract.");
            }
            await Execute(connection, "EXEC sys.sp_rename N'dbo.tbl_Course', N'tbl_Course_Unavailable';");
            Assert.AreEqual(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/health/ready")).StatusCode,
                "Readiness must detect any missing application table, not only students.");
            Assert.AreEqual(HttpStatusCode.OK, (await http.GetAsync("/health/live")).StatusCode);
        }
        finally
        {
            Stop(frontend);
            Stop(backend);
            SqlConnection.ClearAllPools();
            await LocalDb("stop", instance, "-k");
            await LocalDb("delete", instance);
            Directory.Delete(directory, recursive: true);
        }
        string SqlPath(string name) => Path.Combine(directory, name).Replace("'", "''");
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 30;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task LocalDb(params string[] args)
    {
        var executable = new[] { "170", "160", "150", "140", "130" }
            .Select(version => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft SQL Server", version, "Tools", "Binn", "SqlLocalDB.exe"))
            .FirstOrDefault(File.Exists) ?? "SqlLocalDB.exe";
        var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90)); }
        catch (TimeoutException)
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            throw;
        }
        Assert.AreEqual(0, process.ExitCode, $"{await output} {await error}");
    }

    private static int Port()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static Process Start(string assembly, int port, Dictionary<string, string> settings)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("CU_DOTNET") ?? "dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(assembly))!,
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        start.ArgumentList.Add(Path.GetFullPath(assembly));
        foreach (var key in start.Environment.Keys.ToArray())
            if (key.StartsWith("ASPNETCORE_") || key.StartsWith("Hosting__") || key.StartsWith("Authentication__") ||
                key.StartsWith("ConnectionStrings__") || key.StartsWith("Kestrel__") || key.StartsWith("Api__") ||
                key is "URLS" or "DOTNET_ENVIRONMENT" or "AZURE_CLIENT_ID")
                start.Environment.Remove(key);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        start.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        foreach (var (key, value) in settings) start.Environment[key] = value;
        var process = Process.Start(start)!;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task WaitForHealth(HttpClient http, string route, Process process)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            Assert.IsFalse(process.HasExited, "Application exited before readiness.");
            try { if ((await http.GetAsync(route)).StatusCode == HttpStatusCode.OK) return; }
            catch (HttpRequestException) { }
            await Task.Delay(200);
        }
        Assert.Fail("Application readiness timed out.");
    }

    private static void Stop(Process? process)
    {
        if (process is null) return;
        if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(); }
        process.Dispose();
    }
}
