/** The user asked their system for less movement. */
export const wantsNoMovement = (): boolean => window.matchMedia('(prefers-reduced-motion: reduce)').matches;

/**
 * The running animations of one part of the page. The end state is always set first and the animation only leads up to it,
 * so stopping one never loses anything. While the tab is hidden they are paused. Call destroy() when the part goes away.
 */
export class Motion {
  private running = new Set<Animation>();
  private extras = new Set<HTMLElement>();
  private frame = 0;
  private readonly onVisibility = () => this.running.forEach(a => document.hidden ? a.pause() : a.play());

  /** @param onError An error in a later frame, which no caller can catch. */
  constructor(private onError: () => void) { document.addEventListener('visibilitychange', this.onVisibility); }

  /** Animates to how the element looks now. Null, and nothing happens, when the user wants no movement. */
  play(element: Element, keyframes: Keyframe[], options: KeyframeAnimationOptions): Animation | null {
    if (wantsNoMovement()) return null;
    const animation = element.animate(keyframes, { fill: 'backwards', easing: 'cubic-bezier(.2,.8,.2,1)', ...options });
    this.running.add(animation);
    animation.onfinish = () => this.running.delete(animation);
    if (document.hidden) animation.pause();
    return animation;
  }

  /** An element that exists only for its animation. */
  playOnce(parent: Element, element: HTMLElement, keyframes: Keyframe[], options: KeyframeAnimationOptions): void {
    if (wantsNoMovement()) return;
    parent.append(element);
    this.extras.add(element);
    const animation = this.play(element, keyframes, options)!;
    animation.onfinish = () => { this.running.delete(animation); this.extras.delete(element); element.remove(); };
  }

  /** Calls step with 0 to 1 for the given time, and always ends with 1. */
  count(milliseconds: number, step: (part: number) => void): void {
    cancelAnimationFrame(this.frame);
    if (wantsNoMovement() || document.hidden) return step(1);
    const start = performance.now();
    const next = (now: number) => {
      try {
        const part = Math.min(1, Math.max(0, (now - start) / milliseconds));
        step(1 - (1 - part) ** 3);
        if (part < 1) this.frame = requestAnimationFrame(next);
      } catch { this.onError(); }
    };
    step(0);
    this.frame = requestAnimationFrame(next);
  }

  /** Ends everything at once. */
  stop(): void {
    cancelAnimationFrame(this.frame);
    this.running.forEach(a => a.cancel());
    this.running.clear();
    this.extras.forEach(e => e.remove());
    this.extras.clear();
  }

  destroy(): void {
    this.stop();
    document.removeEventListener('visibilitychange', this.onVisibility);
  }
}
