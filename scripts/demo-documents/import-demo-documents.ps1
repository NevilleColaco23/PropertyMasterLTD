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

# The key is made from the file name only (no language prefix), exactly as the Assistant Documents screen makes it
. (Join-Path $PSScriptRoot "DocumentKey.ps1")

$failed = 0
foreach ($lang in "en", "de") {
    foreach ($file in Get-ChildItem (Join-Path $PSScriptRoot $lang) -Filter *.md) {
        # Read with .NET, not Get-Content: in Windows PowerShell 5.1 a string from Get-Content carries extra properties
        # (PSPath, ReadCount, ...) and ConvertTo-Json then writes "content" as an object, which the API refuses with a 400.
        $content = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)
        $title = ($content -split "`n" | Select-Object -First 1).TrimStart([char]0xFEFF).TrimStart("# ").Trim()
        $key = Get-DocumentKey $file.Name
        if (-not $key) { $failed++; Write-Host ("{0}: FAILED no usable document key can be made from this file name" -f $file.Name) -ForegroundColor Red; continue }
        $body = @{ propertyId = $PropertyId; documentKey = $key; title = $title; language = $lang; content = $content } | ConvertTo-Json
        try {
            $r = Invoke-RestMethod -Method Post -Uri "$ApiUrl/Documents/Import" -Headers @{ Authorization = "Bearer $env:PM_TOKEN" } `
                -ContentType "application/json; charset=utf-8" -Body ([Text.Encoding]::UTF8.GetBytes($body))
            "{0}: {1} chunks ({2} embedded, {3} reused, {4} removed) documentId {5}" -f $file.Name, $r.chunks, $r.embedded, $r.reused, $r.removed, $r.documentId
        }
        catch {
            # The API's reason is in the response body (a validation problem lists the failing fields), not in the exception text
            $failed++
            $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { "no response" }
            $detail = $_.ErrorDetails.Message
            if (-not $detail -and $_.Exception.Response) {
                $detail = (New-Object IO.StreamReader($_.Exception.Response.GetResponseStream())).ReadToEnd()
            }
            if (-not $detail) { $detail = $_.Exception.Message }
            Write-Host ("{0}: FAILED ({1}) {2}" -f $file.Name, $status, $detail) -ForegroundColor Red
        }
    }
}
if ($failed -gt 0) { throw "$failed file(s) failed to import." }
