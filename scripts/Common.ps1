Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$script:RepositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$script:LogDirectory = Join-Path $script:RepositoryRoot "logs"
$script:LogPath = Join-Path $script:LogDirectory ("dev-scripts-{0}.log" -f (Get-Date -Format "yyyyMMdd"))

function Write-Log {
    param(
        [Parameter(Mandatory = $true)][string] $Message,
        [ValidateSet("INFO", "SUCCESS", "WARN", "ERROR")][string] $Level = "INFO"
    )

    $color = switch ($Level) {
        "SUCCESS" { "Green" }
        "WARN" { "Yellow" }
        "ERROR" { "Red" }
        default { "Cyan" }
    }
    $entry = "{0} [{1}] {2}" -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss"), $Level, $Message
    Write-Host $entry -ForegroundColor $color

    if (-not (Test-Path -LiteralPath $script:LogDirectory)) {
        New-Item -ItemType Directory -Path $script:LogDirectory -Force | Out-Null
    }
    Add-Content -LiteralPath $script:LogPath -Value $entry -Encoding UTF8
}

function Invoke-AuthCommand {
    param(
        [Parameter(Mandatory = $true)][string] $Command,
        [Parameter(Mandatory = $true)][string[]] $Arguments,
        [Parameter(Mandatory = $true)][string] $Description
    )

    Write-Log $Description
    Write-Log ("Running: {0} {1}" -f $Command, ($Arguments -join " "))
    & $Command @Arguments
    $commandExitCode = $LASTEXITCODE
    if ($commandExitCode -ne 0) {
        throw ("{0} failed with exit code {1}." -f $Description, $commandExitCode)
    }
}

function New-AuthJwtPrivateKey {
    param(
        [Parameter(Mandatory = $true)][string] $Path
    )

    $resolvedPath = if ([System.IO.Path]::IsPathRooted($Path)) {
        $Path
    }
    else {
        Join-Path $script:RepositoryRoot $Path
    }
    if (Test-Path -LiteralPath $resolvedPath) {
        throw "Refusing to overwrite existing signing key file: $resolvedPath"
    }

    $parentDirectory = Split-Path -Parent $resolvedPath
    New-Item -ItemType Directory -Path $parentDirectory -Force | Out-Null
    $rsa = [System.Security.Cryptography.RSA]::Create(3072)
    try {
        $pkcs8 = if ($rsa -is [System.Security.Cryptography.RSACng]) {
            $rsa.Key.Export([System.Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob)
        }
        else {
            $rsa.ExportPkcs8PrivateKey()
        }

        $base64 = [Convert]::ToBase64String($pkcs8)
        $pemLines = for ($offset = 0; $offset -lt $base64.Length; $offset += 64) {
            $length = [Math]::Min(64, $base64.Length - $offset)
            $base64.Substring($offset, $length)
        }
        $pem = "-----BEGIN PRIVATE KEY-----`n{0}`n-----END PRIVATE KEY-----`n" -f ($pemLines -join "`n")
        [System.IO.File]::WriteAllText(
            $resolvedPath,
            $pem,
            [System.Text.UTF8Encoding]::new($false))
        return $resolvedPath
    }
    finally {
        $rsa.Dispose()
    }
}

function Set-AuthEnvFileValue {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][string] $Name,
        [Parameter(Mandatory = $true)][string] $Value
    )

    $lines = @(Get-Content -LiteralPath $Path -Encoding UTF8)
    $pattern = '^\s*' + [regex]::Escape($Name) + '\s*='
    $keptLines = @($lines | Where-Object { $_ -notmatch $pattern })
    $keptLines += "{0}={1}" -f $Name, $Value
    Set-Content -LiteralPath $Path -Value $keptLines -Encoding UTF8
}

function Remove-AuthEnvFileValue {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][string] $Name
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return
    }

    $lines = @(Get-Content -LiteralPath $Path -Encoding UTF8)
    $pattern = '^\s*' + [regex]::Escape($Name) + '\s*='
    Set-Content -LiteralPath $Path -Value @($lines | Where-Object { $_ -notmatch $pattern }) -Encoding UTF8
}

function Merge-AuthEnvFileDefaults {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][string] $TemplatePath
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Environment file not found: $Path"
    }
    if (-not (Test-Path -LiteralPath $TemplatePath -PathType Leaf)) {
        throw "Environment template not found: $TemplatePath"
    }

    $existingLines = @(Get-Content -LiteralPath $Path -Encoding UTF8)
    $existingNames = @{}
    foreach ($line in $existingLines) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=') {
            $existingNames[$Matches[1]] = $true
        }
    }

    $missingLines = @(
        foreach ($line in Get-Content -LiteralPath $TemplatePath -Encoding UTF8) {
            if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=' -and
                -not $existingNames.ContainsKey($Matches[1])) {
                $existingNames[$Matches[1]] = $true
                $line
            }
        }
    )
    if ($missingLines.Count -eq 0) {
        return
    }

    $updatedLines = @($existingLines) + @(
        "",
        "# Missing development defaults merged from .env.development.example"
    ) + $missingLines
    Set-Content -LiteralPath $Path -Value $updatedLines -Encoding UTF8
    Write-Log ("Added {0} missing development settings; existing local values were preserved." -f $missingLines.Count)
}

function Import-AuthEnvironment {
    param(
        [string] $Path = (Join-Path $script:RepositoryRoot ".env.development")
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Environment file not found: $Path. Run scripts\setup.ps1 or create it from .env.development.example."
    }

    $resolvedPath = (Resolve-Path -LiteralPath $Path -ErrorAction Stop).Path
    $lineNumber = 0
    foreach ($line in Get-Content -LiteralPath $resolvedPath -Encoding UTF8) {
        $lineNumber++
        $trimmedLine = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmedLine) -or $trimmedLine.StartsWith("#")) {
            continue
        }

        $separatorIndex = $trimmedLine.IndexOf("=")
        if ($separatorIndex -lt 1) {
            throw "Invalid env-file entry at ${resolvedPath}:$lineNumber. Expected KEY=VALUE."
        }

        $name = $trimmedLine.Substring(0, $separatorIndex).Trim()
        $value = $trimmedLine.Substring($separatorIndex + 1).Trim()
        if ($name -notmatch '^[A-Za-z_][A-Za-z0-9_]*$') {
            throw "Invalid environment variable name at ${resolvedPath}:$lineNumber."
        }

        if ($value.Length -ge 2 -and
            (($value[0] -eq '"' -and $value[$value.Length - 1] -eq '"') -or
             ($value[0] -eq "'" -and $value[$value.Length - 1] -eq "'"))) {
            $value = $value.Substring(1, $value.Length - 2)
        }

        if (-not [string]::IsNullOrWhiteSpace($value)) {
            [Environment]::SetEnvironmentVariable($name, $value, "Process")
        }
    }

    Write-Log "Loaded non-empty environment settings from $resolvedPath. Secret values were not printed."
}

function Assert-AuthEnvironment {
    $requiredNames = @(
        "AllowedHosts",
        "ConnectionStrings__DefaultConnection",
        "Jwt__PrivateKeyPath",
        "Jwt__KeyId",
        "Jwt__Issuer",
        "Jwt__Audience",
        "RabbitMQ__Host",
        "RabbitMQ__Port",
        "RabbitMQ__Username",
        "RabbitMQ__Password",
        "RabbitMQ__Exchange",
        "RabbitMQ__Queue",
        "RabbitMQ__RoutingKey",
        "Email__PublicBaseUrl",
        "Jwt__AccessTokenExpirationMinutes",
        "Jwt__RefreshTokenExpirationDays",
        "Identity__Password__RequiredLength",
        "Identity__Password__RequireDigit",
        "Identity__Password__RequireNonAlphanumeric",
        "Identity__Password__RequireUppercase",
        "Identity__Password__RequireLowercase",
        "Identity__User__RequireUniqueEmail"
    )
    $missingNames = @($requiredNames | Where-Object {
        [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($_, "Process"))
    })
    if ($missingNames.Count -gt 0) {
        throw ("Required environment settings are missing or blank: {0}" -f ($missingNames -join ", "))
    }

    $privateKeyPath = [Environment]::GetEnvironmentVariable("Jwt__PrivateKeyPath", "Process")
    if (-not [System.IO.Path]::IsPathRooted($privateKeyPath)) {
        $privateKeyPath = Join-Path $script:RepositoryRoot $privateKeyPath
    }
    $privateKeyPath = [System.IO.Path]::GetFullPath($privateKeyPath)
    if (-not (Test-Path -LiteralPath $privateKeyPath -PathType Leaf)) {
        throw "Jwt__PrivateKeyPath does not refer to a PEM file. Run scripts\setup.ps1 to generate a local key."
    }

    $privateKeyContent = [System.IO.File]::ReadAllText($privateKeyPath)
    if ($privateKeyContent -notmatch '-----BEGIN (?:RSA )?PRIVATE KEY-----') {
        throw "Jwt__PrivateKeyPath must contain an RSA private-key PEM file."
    }
    [Environment]::SetEnvironmentVariable("Jwt__PrivateKeyPath", $privateKeyPath, "Process")

    foreach ($name in @("Jwt__AccessTokenExpirationMinutes", "Jwt__RefreshTokenExpirationDays")) {
        $number = 0
        $value = [Environment]::GetEnvironmentVariable($name, "Process")
        if (-not [int]::TryParse($value, [ref]$number) -or $number -le 0) {
            throw "$name must be a positive whole number."
        }
    }

    $passwordLength = 0
    $lengthValue = [Environment]::GetEnvironmentVariable("Identity__Password__RequiredLength", "Process")
    if (-not [int]::TryParse($lengthValue, [ref]$passwordLength) -or
        $passwordLength -lt 8 -or $passwordLength -gt 100) {
        throw "Identity__Password__RequiredLength must be between 8 and 100."
    }

    foreach ($name in @(
        "Identity__Password__RequireDigit",
        "Identity__Password__RequireNonAlphanumeric",
        "Identity__Password__RequireUppercase",
        "Identity__Password__RequireLowercase",
        "Identity__User__RequireUniqueEmail"
    )) {
        $boolean = $false
        $value = [Environment]::GetEnvironmentVariable($name, "Process")
        if (-not [bool]::TryParse($value, [ref]$boolean)) {
            throw "$name must be set to true or false."
        }
    }

    Write-Log "Required application settings are present and valid." "SUCCESS"
}

function Get-AuthDatabaseConnection {
    $connectionString = [Environment]::GetEnvironmentVariable(
        "ConnectionStrings__DefaultConnection",
        "Process")
    if ([string]::IsNullOrWhiteSpace($connectionString)) {
        throw "ConnectionStrings__DefaultConnection is not set. Load .env.development first."
    }
    return $connectionString
}

function Assert-AuthEfToolVersion {
    $manifestPath = Join-Path $script:RepositoryRoot ".config\dotnet-tools.json"
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        throw "The local .NET tool manifest is missing: $manifestPath"
    }

    Invoke-AuthCommand dotnet @(
        "tool", "restore",
        "--tool-manifest", $manifestPath
    ) "Restoring repository-local .NET tools."

    Push-Location $script:RepositoryRoot
    try {
        $output = & dotnet tool run dotnet-ef --version
        $toolExitCode = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }

    if ($toolExitCode -ne 0) {
        throw "The repository-local dotnet-ef tool could not be run. Restore the tool manifest at $manifestPath."
    }

    $versionMatch = [regex]::Match(($output -join " "), '(\d+)\.\d+\.\d+')
    if (-not $versionMatch.Success) {
        throw "Could not determine the dotnet-ef version from its output."
    }
    if ([int]$versionMatch.Groups[1].Value -ne 8) {
        throw ("The repository-local dotnet-ef 8.x tool is required to match the EF Core 8 projects; found {0}." -f
            $versionMatch.Value)
    }

    Write-Log ("Repository-local EF Core CLI version {0} is compatible with the projects." -f $versionMatch.Value) "SUCCESS"
}

function Invoke-AuthEfCommand {
    param(
        [Parameter(Mandatory = $true)][string[]] $Arguments,
        [Parameter(Mandatory = $true)][string] $Description
    )

    Push-Location $script:RepositoryRoot
    try {
        Invoke-AuthCommand dotnet (@("tool", "run", "dotnet-ef") + $Arguments) $Description
    }
    finally {
        Pop-Location
    }
}

function Invoke-AuthSqlQuery {
    param(
        [Parameter(Mandatory = $true)][string] $Query,
        [switch] $Scalar
    )

    if ($PSVersionTable.PSEdition -eq "Desktop") {
        Add-Type -AssemblyName System.Data
        $connectionType = "System.Data.SqlClient.SqlConnection" -as [type]
    }
    else {
        $configuration = [Environment]::GetEnvironmentVariable("AUTH_BUILD_CONFIGURATION", "Process")
        if ([string]::IsNullOrWhiteSpace($configuration)) {
            $configuration = "Debug"
        }
        $clientAssembly = Join-Path $script:RepositoryRoot (
            "AuthService.API\bin\{0}\net8.0\Microsoft.Data.SqlClient.dll" -f $configuration)
        if (-not (Test-Path -LiteralPath $clientAssembly -PathType Leaf)) {
            throw "Microsoft.Data.SqlClient was not found at $clientAssembly. Build the API project first."
        }
        if ($null -eq ("Microsoft.Data.SqlClient.SqlConnection" -as [type])) {
            Add-Type -Path $clientAssembly
        }
        $connectionType = "Microsoft.Data.SqlClient.SqlConnection" -as [type]
    }

    if ($null -eq $connectionType) {
        throw "A SQL Server client provider could not be loaded for this PowerShell runtime."
    }
    $connection = New-Object -TypeName $connectionType.FullName -ArgumentList (Get-AuthDatabaseConnection)
    $command = $null
    try {
        $connection.Open()
        $command = $connection.CreateCommand()
        $command.CommandText = $Query
        $command.CommandTimeout = 10
        if ($Scalar) {
            return $command.ExecuteScalar()
        }
        return $command.ExecuteNonQuery()
    }
    finally {
        if ($null -ne $command) {
            $command.Dispose()
        }
        if ($null -ne $connection) {
            $connection.Dispose()
        }
    }
}

function Get-AuthBaseUrls {
    $configuredUrls = [Environment]::GetEnvironmentVariable("ASPNETCORE_URLS", "Process")
    if ([string]::IsNullOrWhiteSpace($configuredUrls)) {
        return @("http://localhost:5000")
    }
    return @($configuredUrls.Split(";") | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Write-AuthFailure {
    param([Parameter(Mandatory = $true)][System.Management.Automation.ErrorRecord] $ErrorRecord)

    try {
        Write-Log $ErrorRecord.Exception.Message "ERROR"
        Write-Log ("Details: {0}" -f $ErrorRecord.ScriptStackTrace) "ERROR"
    }
    catch {
        Write-Host ("[ERROR] {0}" -f $ErrorRecord.Exception.Message) -ForegroundColor Red
    }
}
