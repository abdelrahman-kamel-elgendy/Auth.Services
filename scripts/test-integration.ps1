[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Debug"
)

. (Join-Path $PSScriptRoot "Common.ps1")

$previousEnvironment = [Environment]::GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Process")
try {
    $env:ASPNETCORE_ENVIRONMENT = "Testing"
    $env:AUTH_BUILD_CONFIGURATION = $Configuration

    $docker = Get-Command docker -ErrorAction SilentlyContinue
    if ($null -eq $docker) {
        throw "Docker CLI was not found. Install Docker Desktop and start its daemon; Testcontainers starts SQL Server automatically."
    }
    & $env:ComSpec /d /c "docker info 1>nul 2>nul"
    $dockerExitCode = $LASTEXITCODE
    if ($dockerExitCode -ne 0) {
        throw "Docker is installed but its daemon is unavailable. Start Docker Desktop, then retry; SQL Server is provisioned by Testcontainers."
    }
    Write-Log "Docker daemon is available; Testcontainers will manage the SQL Server container." "SUCCESS"

    $startedAt = Get-Date
    $resultStamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $resultsDirectory = Join-Path $RepositoryRoot ("TestResults\integration-{0}" -f $resultStamp)
    New-Item -ItemType Directory -Path $resultsDirectory -Force | Out-Null
    $testProject = Join-Path $RepositoryRoot "tests\AuthService.IntegrationTests\AuthService.IntegrationTests.csproj"
    $arguments = @(
        "test", $testProject,
        "--configuration", $Configuration,
        "--logger", "trx;LogFileName=integration-tests.trx",
        "--results-directory", $resultsDirectory,
        "--collect:XPlat Code Coverage"
    )
    Write-Log "Running SQL Server-backed integration tests with coverage collection."
    Write-Log ("Results and Cobertura coverage files: {0}" -f $resultsDirectory)
    & dotnet @arguments
    $testExitCode = $LASTEXITCODE

    Write-AuthTestSummary -ResultsDirectory $resultsDirectory
    $coverageFiles = @(Get-ChildItem -LiteralPath $resultsDirectory -Filter "coverage.cobertura.xml" -File -Recurse)
    if ($coverageFiles.Count -gt 0) {
        Write-Log ("Coverage reports: {0}" -f (($coverageFiles | ForEach-Object { $_.FullName }) -join "; ")) "SUCCESS"
    }
    else {
        Write-Log "Coverage collector did not produce a Cobertura report." "WARN"
    }

    $elapsed = (Get-Date) - $startedAt
    Write-Log ("INTEGRATION RUN FINISHED | Exit code: {0} | Duration: {1:mm\:ss}" -f
        $testExitCode, $elapsed) $(if ($testExitCode -eq 0) { "SUCCESS" } else { "ERROR" })
    if ($testExitCode -ne 0) {
        throw "Integration tests failed with exit code $testExitCode. Review the test output and TRX report."
    }
}
catch {
    Write-AuthFailure $_
    exit 1
}
finally {
    [Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", $previousEnvironment, "Process")
}
