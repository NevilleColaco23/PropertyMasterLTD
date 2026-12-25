<#
Backs up the whole MongoDB database (including guest files and feed photos) to one compressed file in OneDrive.
It only reads the database. See README.md in this folder.

  ./Backup-Database.ps1
  ./Backup-Database.ps1 -Keep 60
#>
param(
    [string]$Database = "ListingDB",
    [string]$Folder = $(if ($env:OneDrive) { Join-Path $env:OneDrive "PropertyMaster Backups" }),
    [ValidateRange(1, 10000)][int]$Keep = 30   # newest backups to keep; older ones are deleted
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "MongoTools.ps1")

if (-not $Folder) { throw "OneDrive was not found. Pass -Folder." }
$mongodump = Find-MongoTool "mongodump"
New-Item -ItemType Directory -Force $Folder | Out-Null

$file = Join-Path $Folder ("{0}-{1}.archive.gz" -f $Database, (Get-Date -Format "yyyyMMdd-HHmmss"))
$partial = "$file.partial"
try {
    Invoke-MongoTool $mongodump @("--db=$Database", "--gzip", "--archive=$partial")

    # Read the whole file back: this fails if the file is cut short or damaged
    $stream = New-Object IO.Compression.GZipStream([IO.File]::OpenRead($partial), [IO.Compression.CompressionMode]::Decompress)
    try {
        $buffer = New-Object byte[] 1048576
        $bytes = 0L
        while (($read = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) { $bytes += $read }
    }
    finally { $stream.Dispose() }
    if ($bytes -lt 10KB) { throw "The backup is almost empty ($bytes bytes). Check the database name." }

    Move-Item $partial $file
}
finally { Remove-Item $partial -Force -ErrorAction SilentlyContinue }

# Only after a good backup, and only files this script names
$pattern = "^" + [regex]::Escape($Database) + "-\d{8}-\d{6}\.archive\.gz$"
Get-ChildItem $Folder -File | Where-Object { $_.Name -match $pattern } |
    Sort-Object Name -Descending | Select-Object -Skip $Keep | Remove-Item

"Backup saved: {0} ({1:N1} MB, {2:N1} MB uncompressed)" -f $file, ((Get-Item $file).Length / 1MB), ($bytes / 1MB)
