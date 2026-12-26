[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Debug"
)

. (Join-Path $PSScriptRoot "Common.ps1")

try {
    Import-AuthEnvironment
    Assert-AuthEnvironment
    $env:AUTH_BUILD_CONFIGURATION = $Configuration
    $infrastructureProject = Join-Path $RepositoryRoot "AuthService.Infrastructure\AuthService.Infrastructure.csproj"
    $apiProject = Join-Path $RepositoryRoot "AuthService.API\AuthService.API.csproj"

    Assert-AuthEfToolVersion
    Invoke-AuthEfCommand -Arguments @(
        "database", "update",
        "--project", $infrastructureProject,
        "--startup-project", $apiProject,
        "--configuration", $Configuration
    ) "Applying pending EF Core migrations."
    Write-Log "Database migrations applied successfully." "SUCCESS"
}
catch {
    Write-AuthFailure $_
    exit 1
}
