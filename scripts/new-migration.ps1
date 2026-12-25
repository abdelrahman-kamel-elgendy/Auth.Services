[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidatePattern('^[A-Za-z][A-Za-z0-9_]*$')]
    [string] $Name,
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
    Invoke-AuthCommand dotnet @(
        "ef", "migrations", "add", $Name,
        "--project", $infrastructureProject,
        "--startup-project", $apiProject,
        "--output-dir", "Data\Migrations",
        "--configuration", $Configuration
    ) ("Creating EF Core migration '{0}'." -f $Name)
    Write-Log ("Migration '{0}' was created under AuthService.Infrastructure\Data\Migrations." -f $Name) "SUCCESS"
}
catch {
    Write-AuthFailure $_
    exit 1
}
