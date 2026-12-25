[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot "Common.ps1")

try {
    Import-AuthEnvironment
    Assert-AuthEnvironment
    $urls = @(Get-AuthBaseUrls)
    foreach ($url in $urls) {
        Write-Host ("API:     {0}" -f $url) -ForegroundColor Green
        Write-Host ("Swagger: {0}/swagger" -f $url.TrimEnd("/")) -ForegroundColor Green
    }

    $project = Join-Path $RepositoryRoot "AuthService.API\AuthService.API.csproj"
    Invoke-AuthCommand dotnet @("run", "--no-launch-profile", "--project", $project) `
        "Starting AuthService.API. Press Ctrl+C to stop."
}
catch {
    Write-AuthFailure $_
    exit 1
}
