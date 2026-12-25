[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Debug"
)

. (Join-Path $PSScriptRoot "Common.ps1")

try {
    $startedAt = Get-Date
    $resultStamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $resultsDirectory = Join-Path $RepositoryRoot ("TestResults\unit-{0}" -f $resultStamp)
    New-Item -ItemType Directory -Path $resultsDirectory -Force | Out-Null
    $env:AUTH_BUILD_CONFIGURATION = $Configuration

    $solutionPath = Join-Path $RepositoryRoot "AuthService.slnx"
    $arguments = @(
        "test", $solutionPath,
        "--configuration", $Configuration,
        "--logger", "trx",
        "--results-directory", $resultsDirectory
    )
    Write-Log "Running tests from all test projects in the solution."
    Write-Log ("Results directory: {0}" -f $resultsDirectory)
    & dotnet @arguments
    $testExitCode = $LASTEXITCODE

    Write-AuthTestSummary -ResultsDirectory $resultsDirectory
    $elapsed = (Get-Date) - $startedAt
    Write-Log ("TEST RUN FINISHED | Exit code: {0} | Duration: {1:mm\:ss}" -f
        $testExitCode, $elapsed) $(if ($testExitCode -eq 0) { "SUCCESS" } else { "ERROR" })
    if ($testExitCode -ne 0) {
        throw "dotnet test failed with exit code $testExitCode. Review the test output and TRX report."
    }
}
catch {
    Write-AuthFailure $_
    exit 1
}
