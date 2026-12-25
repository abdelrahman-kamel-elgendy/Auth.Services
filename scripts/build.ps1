[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Release",
    [switch] $NoRestore
)

. (Join-Path $PSScriptRoot "Common.ps1")

try {
    $startedAt = Get-Date
    $env:AUTH_BUILD_CONFIGURATION = $Configuration
    $solutionPath = Join-Path $RepositoryRoot "AuthService.slnx"
    if (-not $NoRestore) {
        Invoke-AuthCommand dotnet @("restore", $solutionPath) "Restoring solution packages."
    }

    Invoke-AuthCommand dotnet @(
        "build", $solutionPath,
        "--no-restore",
        "--configuration", $Configuration,
        "-warnaserror"
    ) "Building the solution with warnings treated as errors."

    $elapsed = (Get-Date) - $startedAt
    Write-Log ("BUILD SUCCEEDED | Configuration: {0} | Warnings as errors: enabled | Duration: {1:mm\:ss}" -f
        $Configuration, $elapsed) "SUCCESS"
}
catch {
    Write-AuthFailure $_
    exit 1
}
