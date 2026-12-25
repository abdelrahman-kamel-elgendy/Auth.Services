[CmdletBinding()]
param(
    [string] $BaseUrl
)

. (Join-Path $PSScriptRoot "Common.ps1")

function Get-AuthHttpStatus {
    param([Parameter(Mandatory = $true)][string] $Uri)

    $request = [System.Net.HttpWebRequest]::Create($Uri)
    $request.Method = "GET"
    $request.Timeout = 5000
    $request.ReadWriteTimeout = 5000
    try {
        $response = $request.GetResponse()
        try { return [int]$response.StatusCode }
        finally { $response.Dispose() }
    }
    catch [System.Net.WebException] {
        if ($null -ne $_.Exception.Response) {
            $statusCode = [int]$_.Exception.Response.StatusCode
            $_.Exception.Response.Dispose()
            return $statusCode
        }
        throw
    }
}

try {
    Import-AuthEnvironment
    Assert-AuthEnvironment
    if ([string]::IsNullOrWhiteSpace($BaseUrl)) {
        $BaseUrl = (Get-AuthBaseUrls)[0]
    }
    $BaseUrl = $BaseUrl.TrimEnd("/")

    $apiStatus = Get-AuthHttpStatus -Uri "$BaseUrl/api/auth/register"
    if ($apiStatus -ne 405) {
        throw "API route probe expected HTTP 405 for GET /api/auth/register, received HTTP $apiStatus."
    }
    Write-Log "API reachable (GET /api/auth/register returned HTTP 405 as expected)." "SUCCESS"

    foreach ($healthPath in @("/health/live", "/health/ready")) {
        $healthStatus = Get-AuthHttpStatus -Uri "$BaseUrl$healthPath"
        if ($healthStatus -ne 200) {
            throw "Health probe failed: GET $healthPath returned HTTP $healthStatus."
        }
        Write-Log ("{0} health endpoint reachable (HTTP 200)." -f $healthPath) "SUCCESS"
    }

    $swaggerStatus = Get-AuthHttpStatus -Uri "$BaseUrl/swagger/v1/swagger.json"
    if ($swaggerStatus -ne 200) {
        throw "Swagger probe failed: GET /swagger/v1/swagger.json returned HTTP $swaggerStatus."
    }
    Write-Log "Swagger reachable (HTTP 200)." "SUCCESS"

    $databaseResult = Invoke-AuthSqlQuery -Query "SELECT 1" -Scalar
    if ([int]$databaseResult -ne 1) {
        throw "Database probe returned an unexpected result."
    }
    Write-Log "SQL Server reachable (SELECT 1 succeeded)." "SUCCESS"
    Write-Log "All health checks passed." "SUCCESS"
}
catch {
    Write-AuthFailure $_
    exit 1
}
