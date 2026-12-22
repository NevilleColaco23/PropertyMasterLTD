# The document key of a file, from the FILE NAME only. Must give the same key as documentKeyFromFileName in
# app/src/app/core/Settings/AssistantDocuments/document-key.ts (the Assistant Documents screen), so a file imported by
# this script and uploaded on the screen is the same document. The API accepts ^[a-z0-9][a-z0-9_-]{0,79}$.
#
#   Get-DocumentKey "House Rules.md"   -> house-rules
#   Get-DocumentKey "Hausordnung für Gäste.md" -> hausordnung-fuer-gaeste   (umlauts: ae oe ue, sharp s: ss)
#
# Umlauts are written as [char] codes so the file reads the same in Windows PowerShell 5.1 whatever its encoding.
function Get-DocumentKey([string]$FileName) {
    $k = $FileName -replace '\.(md|markdown)$', ''
    $k = $k.ToLowerInvariant()
    $k = $k.Replace([string][char]0xE4, 'ae').Replace([string][char]0xF6, 'oe').Replace([string][char]0xFC, 'ue').Replace([string][char]0xDF, 'ss')
    $k = $k.Normalize([Text.NormalizationForm]::FormD) -creplace '\p{Mn}', ''
    $k = $k -creplace '[^a-z0-9]+', '-'
    $k = $k.Trim('-')
    if ($k.Length -gt 80) { $k = $k.Substring(0, 80).TrimEnd('-') }
    if ($k -cnotmatch '^[a-z0-9][a-z0-9_-]{0,79}$') { return '' }
    return $k
}
