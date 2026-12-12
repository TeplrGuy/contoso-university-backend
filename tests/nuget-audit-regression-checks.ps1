$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$repo = Split-Path $PSScriptRoot -Parent
$fixtureRoot = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
$auditConfig = Join-Path $repo 'build\nuget-audit.config'
$auditArguments = @(
    '--force-evaluate'
    '-p:NuGetAudit=true'
    '-p:NuGetAuditMode=all'
    '-p:NuGetAuditLevel=high'
    '-p:WarningsAsErrors=NU1900%3BNU1903%3BNU1904%3BNU1905'
)

function New-AuditFixture {
    param(
        [string]$Name,
        [string]$Package,
        [string]$Version
    )

    $directory = New-Item -ItemType Directory -Path (Join-Path $fixtureRoot.FullName $Name)
    $project = Join-Path $directory.FullName "$Name.csproj"
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageReference Include="$Package" Version="$Version" /></ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8
    return $project
}

function Invoke-AuditRestore {
    param(
        [string]$Project,
        [string]$Config,
        [string]$PackageCache
    )

    $output = & dotnet restore $Project --configfile $Config --packages $PackageCache @auditArguments 2>&1
    return [pscustomobject]@{
        ExitCode = $LASTEXITCODE
        Output = ($output | Out-String)
    }
}

Push-Location $repo
try {
    $cleanProject = New-AuditFixture -Name 'CleanPackage' -Package 'Newtonsoft.Json' -Version '13.0.3'
    $cleanResult = Invoke-AuditRestore `
        -Project $cleanProject `
        -Config $auditConfig `
        -PackageCache (Join-Path $fixtureRoot.FullName 'clean-packages')
    if ($cleanResult.ExitCode -ne 0) {
        Write-Output $cleanResult.Output
        throw 'A clean package graph did not pass the NuGet audit.'
    }
    Write-Output 'PASS: clean package graph restores with NuGet audit enabled.'

    $vulnerableProject = New-AuditFixture -Name 'VulnerablePackage' -Package 'System.Text.Encodings.Web' -Version '4.7.1'
    $vulnerableResult = Invoke-AuditRestore `
        -Project $vulnerableProject `
        -Config $auditConfig `
        -PackageCache (Join-Path $fixtureRoot.FullName 'vulnerable-packages')
    if ($vulnerableResult.ExitCode -eq 0 -or $vulnerableResult.Output -notmatch '\berror NU1904\b') {
        Write-Output $vulnerableResult.Output
        throw 'A critical vulnerable package did not fail restore with NU1904.'
    }
    Write-Output 'PASS: a critical vulnerable package fails restore with NU1904.'

    $missingDataProject = New-AuditFixture -Name 'MissingAdvisoryData' -Package 'Newtonsoft.Json' -Version '13.0.3'
    $missingDataSource = New-Item -ItemType Directory -Path (Join-Path $fixtureRoot.FullName 'empty-advisories')
    [xml]$missingDataConfig = Get-Content -LiteralPath $auditConfig -Raw
    $missingDataConfig.configuration.auditSources.add.SetAttribute('value', $missingDataSource.FullName)
    $missingDataConfigPath = Join-Path $fixtureRoot.FullName 'NuGet.Config'
    $missingDataConfig.Save($missingDataConfigPath)

    $missingDataResult = Invoke-AuditRestore `
        -Project $missingDataProject `
        -Config $missingDataConfigPath `
        -PackageCache (Join-Path $fixtureRoot.FullName 'missing-data-packages')
    if ($missingDataResult.ExitCode -eq 0 -or $missingDataResult.Output -notmatch '\berror NU1905\b') {
        Write-Output $missingDataResult.Output
        throw 'Restore did not fail with NU1905 when vulnerability data was unavailable.'
    }
    Write-Output 'PASS: missing vulnerability data fails restore with NU1905.'
} finally {
    Pop-Location
    Remove-Item -LiteralPath $fixtureRoot.FullName -Recurse -Force
}

exit 0
