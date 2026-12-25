import qrcode from 'qrcode-generator';

/** A QR code as one SVG path, one unit per square, with the empty edge that scanners need. */
export interface QrPicture { size: number; path: string; }

/** Drawn here in the browser: the text holds the user's secret key, so it must never go to a QR code website. */
export function qrPicture(text: string): QrPicture {
  const edge = 4;
  const code = qrcode(0, 'M');
  code.addData(text);
  code.make();

  const count = code.getModuleCount();
  let path = '';
  for (let row = 0; row < count; row++)
    for (let col = 0; col < count; col++)
      if (code.isDark(row, col)) path += `M${col + edge} ${row + edge}h1v1h-1z`;
  return { size: count + 2 * edge, path };
}
