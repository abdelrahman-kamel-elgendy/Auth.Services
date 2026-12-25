[CmdletBinding(    [string] $Path = "secrets\auth-service-private.pem"
)]
param()

. (Join-Path $PSScriptRoot "Common.ps1")

try {
    $resolvedPath = New-AuthJwtPrivateKey -Path $Path
    $keyId = "authservice-{0}" -f ([Guid]::NewGuid().ToString("N"))
    Write-Log "Generated a 3072-bit RSA private key. The PEM file is not printed and must not be committed." "SUCCESS"
    Write-Output ("Jwt__PrivateKeyPath={0}" -f $resolvedPath)
    Write-Output ("Jwt__KeyId={0}" -f $keyId)
}
catch {
    Write-AuthFailure $_
    exit 1
}
