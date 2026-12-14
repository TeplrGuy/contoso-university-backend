param(
    [string]$Assembly = (Join-Path $PSScriptRoot '..\src\ContosoUniversity.API\bin\Release\net10.0\ContosoUniversity.API.dll'),
    [string]$DotnetPath = (Get-Command dotnet -CommandType Application -TotalCount 1).Source,
    [string]$JUnitReport,
    [switch]$DefaultEnvironmentOnly
)

$ErrorActionPreference = 'Stop'
$assemblyPath = (Resolve-Path -LiteralPath $Assembly).Path
$dotnetPath = (Resolve-Path -LiteralPath $DotnetPath).Path
$connectionVariable = 'ConnectionStrings__ContosoUniversityAPIContext'

function Assert-StartupRejected {
    param(
        [string]$Name,
        [hashtable]$Environment,
        [string]$Expected,
        [string]$MustNotContain
    )

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $dotnetPath
    $startInfo.Arguments = '"' + $assemblyPath + '"'
    $startInfo.WorkingDirectory = Split-Path -Parent $assemblyPath
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true

    foreach ($key in @('DOTNET_ENVIRONMENT', 'ASPNETCORE_ENVIRONMENT', 'ASPNETCORE_URLS', 'URLS', $connectionVariable)) {
        $startInfo.EnvironmentVariables.Remove($key)
    }

    foreach ($key in $Environment.Keys) {
        $startInfo.EnvironmentVariables[$key] = $Environment[$key]
    }

    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(15000)) {
            Stop-Process -Id $process.Id -Force
            throw "$Name did not exit promptly."
        }

        $output = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 1 -or -not $output.Contains($Expected)) {
            $diagnostic = ''
            if ($Name -eq 'Default non-Development is closed') {
                if ($output -match '(?im)^\s*You must install or update \.NET to run this application') {
                    $diagnostic = 'The .NET runtime required by the API is unavailable.'
                } elseif ($output -match '(?im)^\s*Unhandled exception\. ([A-Za-z0-9_.+]+)') {
                    $diagnostic = "The API process threw $($Matches[1])."
                } elseif ($output -match '(?im)^\s*A fatal error was encountered\.') {
                    $diagnostic = 'The .NET host encountered a fatal startup error.'
                } else {
                    $diagnostic = "Unexpected startup output was suppressed for safety (expected message observed: $($output.Contains($Expected)); characters: $($output.Length))."
                }
                $diagnostic = " Diagnostic: $diagnostic"
            }
            throw "$Name did not return the expected safe startup rejection (exit $($process.ExitCode)).$diagnostic"
        }

        if ($MustNotContain -and $output.Contains($MustNotContain)) {
            throw "$Name exposed a configuration value."
        }
    } finally {
        $process.Dispose()
    }

    Write-Output "PASS: $Name"
}

$cases = @(
    @{
        Name = 'Default non-Development is closed'
        Environment = @{}
        Expected = 'only in isolated local Development'
    }
    @{
        Name = 'Non-loopback listener is rejected'
        Environment = @{ ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = 'http://0.0.0.0:0' }
        Expected = 'exactly one HTTP loopback URL'
    }
    @{
        Name = 'A second listener is rejected'
        Environment = @{ ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = 'http://127.0.0.1:0;http://0.0.0.0:0' }
        Expected = 'exactly one HTTP loopback URL'
    }
    @{
        Name = 'Dynamic loopback still requires explicit SQL configuration'
        Environment = @{ ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = 'http://127.0.0.1:0' }
        Expected = "Set $connectionVariable"
    }
    @{
        Name = 'Default shared LocalDB instance is rejected'
        Environment = @{
            ASPNETCORE_ENVIRONMENT = 'Development'
            ASPNETCORE_URLS = 'http://127.0.0.1:0'
            $connectionVariable = 'Server=(localdb)\MSSQLLocalDB;Initial Catalog=ContosoUniversityFixture;Integrated Security=True'
        }
        Expected = 'dedicated, non-default private LocalDB instance'
    }
    @{
        Name = 'Malformed SQL configuration is redacted'
        Environment = @{ ASPNETCORE_ENVIRONMENT = 'Development'; $connectionVariable = 'test-secret-marker' }
        Expected = 'Invalid SQL configuration'
        MustNotContain = 'test-secret-marker'
    }
)

if ($DefaultEnvironmentOnly) {
    $cases = @($cases | Where-Object Name -eq 'Default non-Development is closed')
    if ($cases.Count -ne 1) {
        throw 'Expected exactly one default environment startup guard.'
    }
}

$failures = 0
if ($JUnitReport) {
    $report = [System.Xml.XmlDocument]::new()
    $suite = $report.AppendChild($report.CreateElement('testsuite'))
    $suite.SetAttribute('name', 'Contoso University Backend Startup Guards')
    $suite.SetAttribute('tests', [string]$cases.Count)
}

foreach ($case in $cases) {
    if ($JUnitReport) {
        $result = $suite.AppendChild($report.CreateElement('testcase'))
        $result.SetAttribute('classname', 'ContosoUniversity.API.StartupGuards')
        $result.SetAttribute('name', $case.Name)
    }

    try {
        Assert-StartupRejected @case
    } catch {
        if (-not $JUnitReport) {
            throw
        }

        $failures++
        $failure = $result.AppendChild($report.CreateElement('failure'))
        $failure.SetAttribute('message', $_.Exception.Message)
        Write-Error -ErrorRecord $_ -ErrorAction Continue
    }
}

if ($JUnitReport) {
    $suite.SetAttribute('failures', [string]$failures)
    $report.Save($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($JUnitReport))
}
if ($failures -gt 0) {
    throw "$failures backend startup guard(s) failed."
}
