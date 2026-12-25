param(
    [Parameter(Mandatory = $true)]
    [string] $Path
)

. (Join-Path $PSScriptRoot "Common.ps1")
try {
    Import-AuthEnvironment -Path $Path
}
catch {
    Write-AuthFailure $_
    exit 1
}
