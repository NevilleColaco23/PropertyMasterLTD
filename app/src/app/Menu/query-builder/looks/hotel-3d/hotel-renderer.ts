import { InjectionToken } from '@angular/core';
import { LinearSRGBColorSpace, WebGLRenderer } from 'three';

/** What the picture needs from three's renderer. */
export type HotelRenderer = Pick<WebGLRenderer, 'render' | 'setSize' | 'setPixelRatio' | 'dispose' | 'forceContextLoss'>;

/** Drawing by the processor: far too slow, and it would make the whole page slow. */
const SOFTWARE = /swiftshader|llvmpipe|softpipe|software|basic render/i;

/** A renderer for the canvas, or null when the graphics card cannot draw it. */
export function createHotelRenderer(canvas: HTMLCanvasElement): HotelRenderer | null {
  const context = canvas.getContext('webgl2', { antialias: true, alpha: false, failIfMajorPerformanceCaveat: true });
  if (!context) return null;
  const info = context.getExtension('WEBGL_debug_renderer_info');
  if (SOFTWARE.test(String(context.getParameter(info ? info.UNMASKED_RENDERER_WEBGL : context.RENDERER)))) {
    context.getExtension('WEBGL_lose_context')?.loseContext();
    return null;
  }
  const renderer = new WebGLRenderer({ canvas, context, antialias: true });
  renderer.outputColorSpace = LinearSRGBColorSpace;   // as it is, see ColorManagement in hotel-scene.ts
  return renderer;
}

export const HOTEL_RENDERER = new InjectionToken<typeof createHotelRenderer>('HOTEL_RENDERER', { providedIn: 'root', factory: () => createHotelRenderer });
