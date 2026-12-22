/**
 * The document key of an uploaded file, made from the FILE NAME only (no language or other prefix), so uploading the
 * same file again for the same property replaces that document. Must give what the API accepts
 * (`^[a-z0-9][a-z0-9_-]{0,79}$`) and the same result as the demo import script (scripts/demo-documents/import-demo-documents.ps1).
 *
 * "House Rules.md" -> "house-rules", "Frühstück & Parken.md" -> "fruehstueck-parken", "Straße.MD" -> "strasse".
 * Returns '' when nothing usable is left (for example "###.md"); the caller must refuse such a file.
 */
export const DOCUMENT_KEY_PATTERN = /^[a-z0-9][a-z0-9_-]{0,79}$/;

export function documentKeyFromFileName(fileName: string): string {
  const key = fileName
    .replace(/\.(md|markdown)$/i, '')
    .toLowerCase()
    // German umlauts and sharp s spelled out; any other accent is dropped below
    .replace(/\u00e4/g, 'ae').replace(/\u00f6/g, 'oe').replace(/\u00fc/g, 'ue').replace(/\u00df/g, 'ss')
    .normalize('NFD').replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 80)
    .replace(/-+$/g, '');
  return DOCUMENT_KEY_PATTERN.test(key) ? key : '';
}
