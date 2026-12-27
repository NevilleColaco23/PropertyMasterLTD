import { InjectionToken } from '@angular/core';
import { LinearSRGBColorSpace, WebGLRenderer } from 'three';
import { hardwareContext } from '../webgl';

/** What the picture needs from three's renderer. */
export type HotelRenderer = Pick<WebGLRenderer, 'render' | 'setSize' | 'setPixelRatio' | 'dispose' | 'forceContextLoss'>;

/** A renderer for the canvas, or null when the graphics card cannot draw it. */
export function createHotelRenderer(canvas: HTMLCanvasElement): HotelRenderer | null {
  const context = hardwareContext(canvas, 'webgl2', true);
  if (!context) return null;
  const renderer = new WebGLRenderer({ canvas, context, antialias: true });
  renderer.outputColorSpace = LinearSRGBColorSpace;   // as it is, see ColorManagement in hotel-scene.ts
  return renderer;
}

export const HOTEL_RENDERER = new InjectionToken<typeof createHotelRenderer>('HOTEL_RENDERER', { providedIn: 'root', factory: () => createHotelRenderer });
