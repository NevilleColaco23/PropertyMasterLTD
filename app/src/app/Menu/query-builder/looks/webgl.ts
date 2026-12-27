/** What the pictures with WebGL share. */

/** Snow, sway and swirl end this long after the last pointer, question or result. */
export const REST_AFTER = 20_000;
/** A pointer that moved less than this many pixels is a tap, not a drag. */
export const TAP = 8;

/** Drawing by the processor: far too slow, and it would make the whole page slow. */
const SOFTWARE = /swiftshader|llvmpipe|softpipe|software|basic render/i;

/** A WebGL context that the graphics card draws, or null. */
export function hardwareContext(canvas: HTMLCanvasElement, kind: 'webgl2', antialias: boolean): WebGL2RenderingContext | null;
export function hardwareContext(canvas: HTMLCanvasElement, kind: 'webgl', antialias: boolean): WebGLRenderingContext | null;
export function hardwareContext(canvas: HTMLCanvasElement, kind: string, antialias: boolean): WebGLRenderingContext | null {
  const context = canvas.getContext(kind, { antialias, alpha: false, failIfMajorPerformanceCaveat: true }) as WebGLRenderingContext | null;
  if (!context) return null;
  const info = context.getExtension('WEBGL_debug_renderer_info');
  if (!SOFTWARE.test(String(context.getParameter(info ? info.UNMASKED_RENDERER_WEBGL : context.RENDERER)))) return context;
  context.getExtension('WEBGL_lose_context')?.loseContext();
  return null;
}

/** Pixels drawn for each point of the screen: at most 2, and 1.5 on phones. */
export const sharpness = (): number =>
  Math.min(window.devicePixelRatio || 1, window.matchMedia('(max-width: 700px), (pointer: coarse) and (max-height: 500px)').matches ? 1.5 : 2);

/** Tells when the picture has been slower than about 30 frames per second for 2 seconds. */
export class Pace {
  private from = 0;
  private last = 0;
  private frames = 0;

  reset(): void { this.from = 0; }

  tooSlow(now: number): boolean {
    // A new start, or a long break: the computer slept, or the browser had something else to do
    if (!this.from || now - this.last > 1000) { this.from = this.last = now; this.frames = 0; return false; }
    this.last = now;
    this.frames++;
    if (now - this.from < 2000) return false;
    const perSecond = this.frames * 1000 / (now - this.from);
    this.from = now;
    this.frames = 0;
    return perSecond < 28;   // a browser that saves power draws exactly 30
  }
}
