<#
Restores a backup into a SEPARATE test database, never over the live one. Whatever that test database held is replaced.
See README.md in this folder.

  ./Restore-Database.ps1 -File "$env:OneDrive\PropertyMaster Backups\ListingDB-20260101-020000.archive.gz"

An encrypted backup from the Admin Settings page (.pmbackup) also needs the private key file, and asks for its passphrase:

  ./Restore-Database.ps1 -File "PropertyMaster-20260101-020000.pmbackup" -KeyFile "D:\Keys\propertymaster-backup-key.pem"
#>
param(
    [Parameter(Mandatory)][string]$File,
    [string]$KeyFile,
    [string]$Database = "ListingDB",
    [string]$TargetDatabase = "ListingDB_restore_test"
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "MongoTools.ps1")

if ($TargetDatabase -notmatch "_restore_\w+$") { throw "The target database name must end in _restore_<something>, so a live database is never overwritten." }
if (-not (Test-Path -LiteralPath $File -PathType Leaf)) { throw "Backup file not found: $File" }

$archive = (Resolve-Path -LiteralPath $File).ProviderPath
$decrypted = $null
try {
    if ($archive -like "*.pmbackup") {
        if (-not $KeyFile) { throw "This backup is encrypted. Pass -KeyFile with your private key file." }
        $decrypted = Join-Path ([IO.Path]::GetTempPath()) ("restore-" + [guid]::NewGuid() + ".archive.gz")
        dotnet run --project (Join-Path $PSScriptRoot "..\..\..\DatabaseBackupTool") -- decrypt $KeyFile $archive $decrypted | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "The backup could not be decrypted." }
        $archive = $decrypted
    }
    Invoke-MongoTool (Find-MongoTool "mongorestore") @(
        "--gzip", "--archive=$archive", "--drop",
        "--nsInclude=$Database.*", "--nsFrom=$Database.*", "--nsTo=$TargetDatabase.*")
}
finally { if ($decrypted) { Remove-Item $decrypted -Force -ErrorAction SilentlyContinue } }
"Restored into $TargetDatabase. Check it in MongoDB Compass, then drop that database."
