param([Parameter(Mandatory)][string]$Assembly)
$ErrorActionPreference = 'Stop'
$api = (Resolve-Path $Assembly).Path
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = $listener.LocalEndpoint.Port
$listener.Stop()
$start = [Diagnostics.ProcessStartInfo]::new('dotnet')
$start.ArgumentList.Add($api)
$start.WorkingDirectory = Split-Path $api
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
foreach ($key in @($start.Environment.Keys)) {
    if ($key -match '^(ASPNETCORE_|DOTNET_ENVIRONMENT|Hosting__|Authentication__|ConnectionStrings__|Kestrel__|URLS$|AZURE_CLIENT_ID$)') {
        $start.Environment.Remove($key) | Out-Null
    }
}
$settings = @{
    ASPNETCORE_ENVIRONMENT = 'AzureDev'
    ASPNETCORE_URLS = "http://127.0.0.1:$port"
    Hosting__Mode = 'AzureDev'
    Authentication__TenantId = '16b3c013-d300-468d-ac64-7eda0820b6d3'
    Authentication__FrontendClientId = '11111111-2222-3333-4444-555555555555'
    Authentication__Audience = 'api://contoso-university-backend'
    Database__ExpectedName = 'university-dev'
    ConnectionStrings__ContosoUniversityAPIContext = 'Server=tcp:unreachable.database.windows.net,1433;Database=university-dev;Authentication=Active Directory Managed Identity;Encrypt=True;TrustServerCertificate=False'
}
foreach ($key in $settings.Keys) { $start.Environment[$key] = $settings[$key] }
$process = [Diagnostics.Process]::Start($start)
$stdout = $process.StandardOutput.ReadToEndAsync()
$stderr = $process.StandardError.ReadToEndAsync()
try {
    $base = "http://127.0.0.1:$port"
    $ready = $false
    for ($i = 0; $i -lt 50; $i++) {
        if ($process.HasExited) { throw 'AzureDev exited before liveness without a database connection.' }
        try {
            $response = Invoke-WebRequest "$base/health/live" -TimeoutSec 2 -SkipHttpErrorCheck
            if ($response.StatusCode -eq 200) { $ready = $true; break }
        } catch { }
        Start-Sleep -Milliseconds 200
    }
    if (-not $ready) { throw 'AzureDev liveness was not healthy.' }
    foreach ($method in @('GET', 'POST', 'PUT', 'DELETE')) {
        $response = Invoke-WebRequest "$base/api/Students" -Method $method -SkipHttpErrorCheck -TimeoutSec 5
        if ($response.StatusCode -ne 401) { throw "Anonymous $method was not rejected by authentication." }
    }
    $response = Invoke-WebRequest "$base/api/Values" -Headers @{ Authorization = 'Bearer invalid' } -SkipHttpErrorCheck -TimeoutSec 5
    if ($response.StatusCode -ne 401) { throw 'Malformed bearer token was not rejected.' }
    Write-Output 'PASS: AzureDev starts without DDL or SQL access, health is live, API rejects anonymous requests and invalid tokens.'
} finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    $process.WaitForExit()
    $process.Dispose()
}
