[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Debug"
)

. (Join-Path $PSScriptRoot "Common.ps1")

try {
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $dotnet) {
        throw ".NET SDK was not found on PATH. Install the .NET 8 SDK or newer."
    }

    $sdkList = & dotnet --list-sdks
    if ($LASTEXITCODE -ne 0) {
        throw "Could not query installed .NET SDKs."
    }
    $supportedSdks = @($sdkList | Where-Object {
        if ($_ -match '^(\d+)\.') { [int]$Matches[1] -ge 10 } else { $false }
    })
    if ($supportedSdks.Count -eq 0) {
        throw ".NET SDK 10 or newer is required to work with AuthService.slnx. The projects target .NET 8."
    }
    Write-Log ("Using .NET SDK {0}" -f ((& dotnet --version).Trim())) "SUCCESS"
    $runtimes = & dotnet --list-runtimes
    if ($LASTEXITCODE -ne 0 -or
        -not ($runtimes | Where-Object { $_ -match '^Microsoft\.NETCore\.App 8\.' }) -or
        -not ($runtimes | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 8\.' })) {
        throw ".NET 8 and ASP.NET Core 8 runtimes are required to run this net8.0 application."
    }
    Write-Log ".NET 8 and ASP.NET Core 8 runtimes are installed." "SUCCESS"

    $envFile = Join-Path $RepositoryRoot ".env.development"
    $environmentTemplate = Join-Path $RepositoryRoot ".env.development.example"
    if (-not (Test-Path -LiteralPath $envFile -PathType Leaf)) {
        Copy-Item -LiteralPath $environmentTemplate -Destination $envFile
        Write-Log "Created .env.development from the checked-in template."
    }
    else {
        Merge-AuthEnvFileDefaults -Path $envFile -TemplatePath $environmentTemplate
    }

    Import-AuthEnvironment $envFile
    # Remove the obsolete HMAC secret so local configuration uses RSA exclusively.
    Remove-AuthEnvFileValue -Path $envFile -Name "Jwt__SecretKey"
    [Environment]::SetEnvironmentVariable("Jwt__SecretKey", $null, "Process")

    $privateKeyPath = [Environment]::GetEnvironmentVariable("Jwt__PrivateKeyPath", "Process")
    if ([string]::IsNullOrWhiteSpace($privateKeyPath)) {
        $privateKeyPath = "secrets\auth-service-private.pem"
        Set-AuthEnvFileValue -Path $envFile -Name "Jwt__PrivateKeyPath" -Value $privateKeyPath
        [Environment]::SetEnvironmentVariable("Jwt__PrivateKeyPath", $privateKeyPath, "Process")
    }
    $resolvedPrivateKeyPath = if ([System.IO.Path]::IsPathRooted($privateKeyPath)) {
        $privateKeyPath
    }
    else {
        Join-Path $RepositoryRoot $privateKeyPath
    }
    if (-not (Test-Path -LiteralPath $resolvedPrivateKeyPath -PathType Leaf)) {
        $resolvedPrivateKeyPath = New-AuthJwtPrivateKey -Path $resolvedPrivateKeyPath
        Write-Log "Generated a local RSA signing key in an ignored PEM file." "SUCCESS"
    }

    $keyId = [Environment]::GetEnvironmentVariable("Jwt__KeyId", "Process")
    if ([string]::IsNullOrWhiteSpace($keyId)) {
        $keyId = "authservice-dev-{0}" -f ([Guid]::NewGuid().ToString("N"))
        Set-AuthEnvFileValue -Path $envFile -Name "Jwt__KeyId" -Value $keyId
        [Environment]::SetEnvironmentVariable("Jwt__KeyId", $keyId, "Process")
    }
    Assert-AuthEnvironment

    $env:AUTH_BUILD_CONFIGURATION = $Configuration
    $solutionPath = Join-Path $RepositoryRoot "AuthService.slnx"
    Invoke-AuthCommand dotnet @("restore", $solutionPath) "Restoring solution packages."
    Invoke-AuthCommand dotnet @(
        "build", $solutionPath,
        "--no-restore",
        "--configuration", $Configuration,
        "-warnaserror",
        "-p:WarningsNotAsErrors=NU1902"
    ) "Building with warnings as errors except for the reported NuGet vulnerability warning."

    Write-Log "Verifying SQL Server connectivity."
    $connectivity = Invoke-AuthSqlQuery -Query "SELECT 1" -Scalar
    if ([int]$connectivity -ne 1) {
        throw "SQL Server connectivity check returned an unexpected result."
    }
    Write-Log "SQL Server connectivity verified." "SUCCESS"

    $infrastructureProject = Join-Path $RepositoryRoot "AuthService.Infrastructure\AuthService.Infrastructure.csproj"
    $apiProject = Join-Path $RepositoryRoot "AuthService.API\AuthService.API.csproj"
    Assert-AuthEfToolVersion
    Invoke-AuthEfCommand -Arguments @(
        "database", "update",
        "--project", $infrastructureProject,
        "--startup-project", $apiProject,
        "--configuration", $Configuration
    ) "Applying EF Core migrations."

    $roleCount = Invoke-AuthSqlQuery -Query @"
SELECT COUNT(DISTINCT NormalizedName)
FROM dbo.Roles
WHERE NormalizedName IN (N'ADMIN', N'MANAGER', N'USER');
"@ -Scalar
    if ([int]$roleCount -ne 3) {
        throw "Database schema is present, but all expected Identity roles (Admin, Manager, User) were not found."
    }
    Write-Log "Database migration and Admin/Manager/User role verification succeeded." "SUCCESS"
    Write-Log "Setup completed successfully." "SUCCESS"
}
catch {
    Write-AuthFailure $_
    exit 1
}
