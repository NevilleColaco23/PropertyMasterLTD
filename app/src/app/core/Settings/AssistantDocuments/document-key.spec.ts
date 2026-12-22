import { DOCUMENT_KEY_PATTERN, documentKeyFromFileName } from './document-key';

/**
 * The same table is run through scripts/demo-documents/DocumentKey.ps1 (Get-DocumentKey): the demo import script and the
 * screen must give the same key for the same file name.
 */
export const KEY_CASES: [string, string][] = [
  ['house-rules.md', 'house-rules'],
  ['House Rules.md', 'house-rules'],
  ['check-in-guide.md', 'check-in-guide'],
  ['fruehstueck-und-parken.md', 'fruehstueck-und-parken'],
  ['Frühstück & Parken.md', 'fruehstueck-parken'],
  ['Hausordnung für Gäste.MD', 'hausordnung-fuer-gaeste'],
  ['Öffnungszeiten.md', 'oeffnungszeiten'],
  ['Straße.md', 'strasse'],
  ['Café Menü.md', 'cafe-menue'],
  ['Brandschutz_2024.md', 'brandschutz-2024'],
  ['  --Spa  &  Pool--  .md', 'spa-pool'],
  ['notes.v2.md', 'notes-v2'],
  ['guide.markdown', 'guide']
];

describe('documentKeyFromFileName', () => {
  for (const [name, key] of KEY_CASES) {
    it(`${name} -> ${key}`, () => expect(documentKeyFromFileName(name)).toBe(key));
  }

  it('gives only keys the server accepts, with no language or demo prefix', () => {
    for (const [name] of KEY_CASES) {
      const key = documentKeyFromFileName(name);
      expect(DOCUMENT_KEY_PATTERN.test(key)).toBeTrue();
      expect(key.startsWith('demo-')).toBeFalse();
    }
  });

  it('the server pattern is the one in DocumentImport.cs', () => {
    expect(DOCUMENT_KEY_PATTERN.source).toBe('^[a-z0-9][a-z0-9_-]{0,79}$');
  });

  it('cuts a long name to 80 characters without a trailing dash', () => {
    const key = documentKeyFromFileName('a'.repeat(79) + ' b' + 'c'.repeat(30) + '.md');
    expect(key.length).toBeLessThanOrEqual(80);
    expect(key.endsWith('-')).toBeFalse();
    expect(DOCUMENT_KEY_PATTERN.test(key)).toBeTrue();
    const dashed = documentKeyFromFileName('a'.repeat(79) + '-b.md');
    expect(dashed).toBe('a'.repeat(79));
  });

  it('gives an empty key when nothing usable is left, so the file is refused', () => {
    expect(documentKeyFromFileName('###.md')).toBe('');
    expect(documentKeyFromFileName('.md')).toBe('');
    expect(documentKeyFromFileName('日本語.md')).toBe('');
  });

  it('gives the same key for the same file name every time (re-upload updates the document)', () => {
    expect(documentKeyFromFileName('House Rules.md')).toBe(documentKeyFromFileName('House Rules.md'));
  });
});
