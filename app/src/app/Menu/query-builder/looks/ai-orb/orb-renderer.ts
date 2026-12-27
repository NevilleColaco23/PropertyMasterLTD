import { InjectionToken } from '@angular/core';
import { hardwareContext } from '../webgl';

/** One picture of the orb. Lengths are in pixels of the canvas. */
export interface OrbFrame { x: number; y: number; radius: number; time: number; /** 0 to 1: how wild. */ energy: number; /** 0 to 1: darker in the middle, behind the text. */ dim: number; }
export interface OrbRenderer { size(width: number, height: number): void; draw(frame: OrbFrame): void; /** Gives the context and everything in it back. */ free(): void; }

const VERTEX = 'attribute vec2 p;void main(){gl_Position=vec4(p,0,1);}';
/** Liquid light in a sphere, from three layers of noise. */
const FRAGMENT = `precision highp float;uniform vec2 size,center;uniform float time,energy,radius,dim;
float h(vec3 p){p=fract(p*.3183099+.1);p*=17.;return fract(p.x*p.y*p.z*(p.x+p.y+p.z));}
float n(vec3 x){vec3 i=floor(x),f=fract(x);f=f*f*(3.-2.*f);return mix(mix(mix(h(i),h(i+vec3(1,0,0)),f.x),mix(h(i+vec3(0,1,0)),h(i+vec3(1,1,0)),f.x),f.y),mix(mix(h(i+vec3(0,0,1)),h(i+vec3(1,0,1)),f.x),mix(h(i+vec3(0,1,1)),h(i+vec3(1,1,1)),f.x),f.y),f.z);}
float f(vec3 p){return n(p)*.55+n(p*2.1+3.)*.28+n(p*4.3+7.)*.17;}
void main(){
  vec2 p=(gl_FragCoord.xy-center)/radius;float a=length(p);vec2 q=p/max(a,.001);
  float w=1.+(f(vec3(q*1.6,time*.7))-.5)*(.16+energy*.5),x=a/w;
  vec3 col=vec3(.012,.02,.06);
  col+=vec3(.16,.32,1.)*exp(-max(x-1.,0.)*3.4)*.30*(1.+energy)+vec3(1.,.25,.5)*exp(-max(x-1.,0.)*7.)*.22*(1.+energy);
  if(x<1.){
    float z=sqrt(1.-x*x);vec3 N=vec3(p/w,z),m=N*1.5+vec3(0,time*.35,time*.25);
    float k=f(m+f(m*1.3+time*.3)*(1.6+energy)),s=smoothstep(.34,.72,k);
    vec3 o=mix(vec3(.03,.10,.62),vec3(.20,.52,1.),smoothstep(.25,.55,k));
    o=mix(o,vec3(1.,.25,.52),s);o=mix(o,vec3(1.,.86,.78),smoothstep(.62,.85,k));
    o*=.42+.75*z;o+=vec3(.55,.75,1.)*pow(1.-z,3.)*.75;o+=pow(max(dot(N,normalize(vec3(-.45,.6,.66))),0.),40.)*.55;
    o*=mix(1.,.3+.6*smoothstep(.6,1.,x),dim);
    col=mix(col,o,smoothstep(1.,.985,x));
  }
  gl_FragColor=vec4(col,1.);
}`;

/** The orb on a canvas, with plain WebGL. Null when the graphics card cannot draw it. */
export function createOrbRenderer(canvas: HTMLCanvasElement): OrbRenderer | null {
  const gl = hardwareContext(canvas, 'webgl', false);
  if (!gl) return null;
  const lose = gl.getExtension('WEBGL_lose_context');
  const program = gl.createProgram(), buffer = gl.createBuffer();
  const shaders = ([[gl.VERTEX_SHADER, VERTEX], [gl.FRAGMENT_SHADER, FRAGMENT]] as const).map(([type, source]) => {
    const shader = gl.createShader(type)!;
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    gl.attachShader(program, shader);
    return shader;
  });
  const free = () => {
    shaders.forEach(s => gl.deleteShader(s));
    gl.deleteProgram(program);
    gl.deleteBuffer(buffer);
    lose?.loseContext();
  };
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS)) { free(); return null; }
  gl.useProgram(program);

  // One triangle that covers everything
  gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  const corner = gl.getAttribLocation(program, 'p');
  gl.enableVertexAttribArray(corner);
  gl.vertexAttribPointer(corner, 2, gl.FLOAT, false, 0, 0);
  const at = (name: string) => gl.getUniformLocation(program, name);
  const size = at('size'), center = at('center'), time = at('time'), energy = at('energy'), radius = at('radius'), dim = at('dim');

  return {
    size(width, height) {
      canvas.width = width;
      canvas.height = height;
      gl.viewport(0, 0, width, height);
      gl.uniform2f(size, width, height);
    },
    draw(frame) {
      gl.uniform2f(center, frame.x, canvas.height - frame.y);
      gl.uniform1f(time, frame.time);
      gl.uniform1f(energy, frame.energy);
      gl.uniform1f(radius, frame.radius);
      gl.uniform1f(dim, frame.dim);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    },
    free
  };
}

export const ORB_RENDERER = new InjectionToken<typeof createOrbRenderer>('ORB_RENDERER', { providedIn: 'root', factory: () => createOrbRenderer });
