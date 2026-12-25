# Shared by Backup-Database.ps1 and Restore-Database.ps1

function Find-MongoTool([string]$Name) {
    $command = Get-Command $Name -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $installed = Get-ChildItem "$env:ProgramFiles\MongoDB\Tools\*\bin\$Name.exe" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime | Select-Object -Last 1
    if ($installed) { return $installed.FullName }
    throw "$Name was not found. Install it with: winget install --id MongoDB.DatabaseTools -e"
}

# The same connection string the API uses in local development (.NET user secrets)
function Get-MongoConnectionString {
    $project = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "..\..\..\WebApi\WebApi.csproj"))
    $id = [regex]::Match($project, "<UserSecretsId>(.+?)</UserSecretsId>").Groups[1].Value
    $path = "$env:APPDATA\Microsoft\UserSecrets\$id\secrets.json"
    if (-not (Test-Path $path)) { throw "No user secrets found for WebApi. Set ConnectionStrings:MongoDb first." }
    $uri = ([IO.File]::ReadAllText($path) | ConvertFrom-Json)."ConnectionStrings:MongoDb"
    if (-not $uri) { throw "ConnectionStrings:MongoDb is not in the WebApi user secrets." }
    return $uri
}

# Runs a tool with the connection string in a short-lived config file, so the password is not on the command line
function Invoke-MongoTool([string]$Tool, [string[]]$Arguments) {
    $config = Join-Path ([IO.Path]::GetTempPath()) ("mongo-" + [guid]::NewGuid() + ".yaml")
    try {
        [IO.File]::WriteAllText($config, "uri: '" + (Get-MongoConnectionString).Replace("'", "''") + "'")
        & $Tool "--config=$config" @Arguments | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $Tool -Leaf) failed with exit code $LASTEXITCODE." }
    }
    finally { Remove-Item $config -Force -ErrorAction SilentlyContinue }
}
