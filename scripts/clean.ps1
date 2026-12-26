[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot "Common.ps1")

try {
    $paths = @(
        "AuthService.API\bin", "AuthService.API\obj", "AuthService.API\logs",
        "AuthService.Application\bin", "AuthService.Application\obj",
        "AuthService.Domain\bin", "AuthService.Domain\obj",
        "AuthService.Infrastructure\bin", "AuthService.Infrastructure\obj",
    )
    foreach ($relativePath in $paths) {
        $targetPath = Join-Path $RepositoryRoot $relativePath
        if (Test-Path -LiteralPath $targetPath) {
            Remove-Item -LiteralPath $targetPath -Recurse -Force
            Write-Log ("Removed {0}" -f $relativePath)
        }
    }

    $logsPath = Join-Path $RepositoryRoot "logs"
    if (Test-Path -LiteralPath $logsPath) {
        Remove-Item -LiteralPath $logsPath -Recurse -Force
    }
    Write-Log "Removed build outputs and repository logs." "SUCCESS"
}
catch {
    Write-AuthFailure $_
    exit 1
}
