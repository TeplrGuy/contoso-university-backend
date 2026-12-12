using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace ContosoUniversity.StartupTests;

[TestClass]
public sealed class StartupSafetyTests
{
    [TestMethod]
    public async Task DefaultNonDevelopmentIsClosed()
    {
        var bundle = AppContext.BaseDirectory;
        var guard = Path.Combine(bundle, "startup-guards.ps1");
        var api = Path.Combine(bundle, "api", "ContosoUniversity.API.dll");
        Assert.IsTrue(File.Exists(guard) && File.Exists(api), "The test bundle is missing the guard or compiled API.");

        var startInfo = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = bundle
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", guard,
                                        "-Assembly", api, "-DefaultEnvironmentOnly" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the PowerShell startup guard.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            throw new TimeoutException("The startup guard did not finish in 30 seconds.");
        }

        var stdout = await output;
        var stderr = await error;
        var diagnostics = stderr.Trim();
        if (diagnostics.Length > 2048)
        {
            diagnostics = diagnostics[..2048] + "... [truncated]";
        }

        Assert.AreEqual(0, process.ExitCode, $"The default environment guard failed. {diagnostics}");
        StringAssert.Contains(stdout, "PASS: Default non-Development is closed");
    }
}
