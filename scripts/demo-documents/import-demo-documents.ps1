<#
Imports the demo documents (en/ and de/) into a property through the API. Re-running is safe: unchanged files are not
embedded again. The caller must be a system admin with the property in their own property list (the demo property is -1).

  $env:PM_TOKEN = "<JWT of an admin>"          # copy it from the browser's local storage; never save it in a file
  ./import-demo-documents.ps1 -ApiUrl http://localhost:5000/api/v1 -PropertyId -1
#>
param(
    [string]$ApiUrl = "http://localhost:5000/api/v1",
    [int]$PropertyId = -1
)
if (-not $env:PM_TOKEN) { throw "Set `$env:PM_TOKEN to an admin's JWT first." }

foreach ($lang in "en", "de") {
    foreach ($file in Get-ChildItem (Join-Path $PSScriptRoot $lang) -Filter *.md) {
        $content = Get-Content $file.FullName -Raw -Encoding UTF8
        $title = ($content -split "`n" | Select-Object -First 1).TrimStart("# ").Trim()
        $body = @{ propertyId = $PropertyId; documentKey = "demo-$lang-$($file.BaseName)"; title = $title; language = $lang; content = $content } | ConvertTo-Json
        $r = Invoke-RestMethod -Method Post -Uri "$ApiUrl/Documents/Import" -Headers @{ Authorization = "Bearer $env:PM_TOKEN" } `
            -ContentType "application/json; charset=utf-8" -Body ([Text.Encoding]::UTF8.GetBytes($body))
        "{0}: {1} chunks ({2} embedded, {3} reused, {4} removed) documentId {5}" -f $file.Name, $r.chunks, $r.embedded, $r.reused, $r.removed, $r.documentId
    }
}
