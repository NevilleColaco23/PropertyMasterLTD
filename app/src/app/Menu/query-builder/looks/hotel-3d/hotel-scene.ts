import {
  AdditiveBlending, BoxGeometry, BufferAttribute, BufferGeometry, CanvasTexture, Color, ColorManagement, ConeGeometry, DirectionalLight, DoubleSide, FogExp2, Group, HemisphereLight,
  InstancedMesh, Material, Matrix4, Mesh, MeshBasicMaterial, MeshLambertMaterial, Object3D, PerspectiveCamera, PlaneGeometry, PointLight, Points, PointsMaterial, Quaternion,
  Raycaster, Scene, Texture, Vector2, Vector3
} from 'three';
import { Building, MAX_LABELS, Place, ROOM_HEIGHT, Tower, turnSoftly } from './hotel-3d.logic';

// The colours are shown as they are written. This must be set before the first Color is made
ColorManagement.enabled = false;

const NIGHT = 0x060c1c, SNOW = 0xd9e6ff;
const DARK = new Color(0x20315f), WALL = new Color(0x2a3d74), GLOW = new Color(0xe89a2c), ICE = new Color(0x9fd8ff), GOLD = new Color(0xffc040), OFF = new Color(0x101a36);
const TOWER_COLORS = [0xffc864, 0x7fd0ff, 0xff8f7a, 0x9be0a8, 0xc9a8ff, 0xffe28f, 0x6fd6cf, 0xff9ec4];
const TOWER_HEIGHT = 4.4;
/** Seconds between two rooms that light up. With 12 of them, the last one is out within a second. */
const STEP = 0.04, ANIMATED = 12;
/** The hotel sways this much to both sides, in radians. */
const SWAY = 0.12;
/** The camera stays between these angles: 0 is in front of the hotel, a quarter turn is the side with rooms. */
const LEFT_END = -1.05, RIGHT_END = 1.35;
/** Snowflakes: their size in the scene, and the largest one on the screen in pixels. */
const FLAKE = 0.09, LARGEST_FLAKE = 5;

interface Room { place: Place; group: Group; wall: Mesh<BoxGeometry, MeshLambertMaterial>; window: Mesh<PlaneGeometry, MeshBasicMaterial>; home: Vector3; out: Vector3; slid: number; }
interface LitRoom { index: number; delay: number; }
interface StandingTower { mesh: Mesh<BoxGeometry, MeshBasicMaterial>; label: string; color: string; height: number; to: number; delay: number; }

export interface StepOptions {
  /** How far the user has turned the hotel, in radians. */
  turn: number;
  dragging: boolean;
  /** Everything is at its place at once. */
  still: boolean;
  /** No snow and no sway. */
  calm: boolean;
}
export interface Label { key: string; text: string; x: number; y: number; strong: boolean; /** Of its tower. */ color?: string; }

interface View { yaw: number; pitch: number; distance: number; target: Vector3; }

/** The hotel at night with three.js: what is in it, how it moves and what is where on the screen. It does not draw itself. */
export class HotelScene {
  readonly scene = new Scene();
  readonly camera = new PerspectiveCamera(34, 1, 0.1, 400);

  private rooms = new Map<string, Room>();
  private lit = new Map<string, LitRoom>();
  private towers: StandingTower[] = [];
  private selected: { room: string; label: string } | null = null;
  private showing = false;
  private thinking = false;

  private box = new BoxGeometry(1, 1, 1);
  private snow: Points<BufferGeometry, PointsMaterial>;
  private lobbyLight = new PointLight(0xffb050, 1.3 * Math.PI, 9, 1);
  private sheet: Mesh<PlaneGeometry, MeshBasicMaterial>;

  private size = { width: 1, height: 1 };
  private reach: number;
  /** How far away the camera sees the whole hotel, the sign included. */
  private away: number;
  private body: Mesh;
  private yaw = 0.5;
  private pitch = 0.2;
  private distance: number;
  private look: Vector3;
  /** Seconds of movement at rest, and since the result came in. */
  private clock = 0;
  private age = 0;
  private scan = 0;
  private snap = true;
  private effectsOn = true;

  constructor(private building: Building, name: string, font: string) {
    const { width, depth, height } = building;
    this.reach = Math.hypot(width, height + 1, depth) / 2;
    const far = Math.max(1, this.reach / 5.4);
    this.away = Math.max(this.reach * 2.9, (height * 0.55 + 1.2) / Math.tan(this.camera.fov / 2 * Math.PI / 180) + depth / 2);
    this.distance = this.away * 1.25;
    this.look = new Vector3(0, height / 2, 0);

    this.scene.background = new Color(NIGHT);
    this.scene.fog = new FogExp2(NIGHT, 0.022 / far);
    const moon = new DirectionalLight(0xa9c4ff, 0.8 * Math.PI);
    moon.position.set(-6, 12, 9);
    this.lobbyLight.position.set(0, 0.9, depth / 2 + 1.6);
    this.scene.add(new HemisphereLight(0x6f8fd8, 0x0a1020, 0.75 * Math.PI), moon, this.lobbyLight);

    // Ground, body, lobby, roof with snow
    this.block(90 * far, 0.1, 90 * far, 0, -0.05, 0, 0x101b38);
    this.body = this.block(width - 0.7, height, depth - 0.7, 0, height / 2, 0, 0x18264d);
    this.block(width + 0.3, 0.16, depth + 0.3, 0, 1.12, 0, 0x2c4078);
    this.block(width + 0.3, 0.2, depth + 0.3, 0, height + 0.06, 0, 0x2c4078);
    this.block(width + 0.1, 0.12, depth + 0.1, 0, height + 0.21, 0, SNOW);
    this.block(width, 0.1, depth, 0, 0.05, 0, 0x24366a);
    const columns = Math.max(2, Math.round(width / 1.9) + 1);
    for (let i = 0; i < columns; i++) this.block(0.12, 1.1, 0.12, -width / 2 + 0.2 + i * (width - 0.4) / (columns - 1), 0.55, depth / 2 - 0.05, 0x36508f);
    const lobby = new Mesh(new PlaneGeometry(width - 1, 0.8), new MeshBasicMaterial({ color: 0xffb95a }));
    lobby.position.set(0, 0.55, depth / 2 - 0.33);
    this.scene.add(lobby, this.sign(name, font));

    this.surroundings(far);
    for (const place of building.places) this.rooms.set(place.room, this.room(place));

    this.sheet = new Mesh(new PlaneGeometry(width + 1.6, depth + 1.6), new MeshBasicMaterial({ color: 0x8fdcff, transparent: true, opacity: 0, side: DoubleSide, blending: AdditiveBlending, depthWrite: false }));
    this.sheet.rotation.x = Math.PI / 2;
    this.scene.add(this.sheet);
    this.snow = this.snowfall();
  }

  // ---------- what is in it ----------

  private block(w: number, h: number, d: number, x: number, y: number, z: number, color: number): Mesh {
    const mesh = new Mesh(this.box, new MeshLambertMaterial({ color }));
    mesh.scale.set(w, h, d);
    mesh.position.set(x, y, z);
    this.scene.add(mesh);
    return mesh;
  }

  private sign(name: string, font: string): Object3D {
    const canvas = document.createElement('canvas');
    canvas.width = 1024;
    canvas.height = 144;
    const pen = canvas.getContext('2d')!;
    let size = 92;
    do pen.font = `700 ${size}px ${font}`; while (pen.measureText(name).width > 1000 && (size -= 4) > 28);
    pen.textAlign = 'center';
    pen.textBaseline = 'middle';
    pen.fillStyle = '#ffd48a';
    pen.fillText(name, 512, 76, 1000);
    const width = Math.max(4.2, this.building.width * 0.55);
    const sign = new Mesh(new PlaneGeometry(width, width * 144 / 1024), new MeshBasicMaterial({ map: new CanvasTexture(canvas), transparent: true, side: DoubleSide }));
    sign.position.set(0, this.building.height + 0.35 + width * 0.07, this.building.depth / 2 - 0.4);
    return sign;
  }

  private surroundings(far: number): void {
    let seed = 7;
    const random = () => (seed = seed * 16807 % 2147483647) / 2147483647;
    const city = new InstancedMesh(this.box, new MeshLambertMaterial({ color: 0x14224a }), 46);
    const at = new Matrix4(), turned = new Quaternion();
    for (let i = 0; i < city.count; i++) {
      const angle = random() * 2 * Math.PI, away = (19 + random() * 16) * far, height = 2 + random() * 8;
      city.setMatrixAt(i, at.compose(new Vector3(Math.cos(angle) * away, height / 2, Math.sin(angle) * away), turned, new Vector3(1.5 + random() * 2.5, height, 1.5 + random() * 2.5)));
    }
    city.frustumCulled = false;
    this.scene.add(city);

    const { width, depth } = this.building;
    const green = new MeshLambertMaterial({ color: 0x274b63 }), white = new MeshLambertMaterial({ color: 0xdbe8ff });
    const cones = [0, 1, 2].map(k => new ConeGeometry(0.75 - k * 0.18, 0.95, 8));
    for (const [x, z] of [[-1.6, 0.6], [-2.6, -1.4], [-1.2, 2.4], [1.9, 1.4], [2.8, -3.8], [-3.4, 1.8]])
      cones.forEach((cone, k) => {
        const part = new Mesh(cone, k === 2 ? white : green);
        part.position.set(x + Math.sign(x) * width / 2, 0.6 + k * 0.5, z + depth / 2);
        this.scene.add(part);
      });
  }

  private room(place: Place): Room {
    const group = new Group();
    const wall = new Mesh(this.box, new MeshLambertMaterial({ color: WALL }));
    wall.scale.set(0.93, 0.86, 0.9);
    wall.position.z = -0.45;
    const window = new Mesh(new PlaneGeometry(0.62, 0.56), new MeshBasicMaterial({ color: DARK }));
    window.position.z = 0.012;
    const sill = new Mesh(this.box, new MeshLambertMaterial({ color: SNOW }));
    sill.scale.set(0.74, 0.05, 0.1);
    sill.position.set(0, -0.33, 0.04);
    group.add(wall, window, sill);
    group.position.set(place.x, place.y, place.z);
    if (place.side) group.rotation.y = Math.PI / 2;
    wall.userData['room'] = window.userData['room'] = place.room;
    this.scene.add(group);
    return { place, group, wall, window, home: group.position.clone(), out: place.side ? new Vector3(1, 0, 0) : new Vector3(0, 0, 1), slid: 0 };
  }

  private snowfall(): Points<BufferGeometry, PointsMaterial> {
    const wide = this.building.width + 22, deep = this.building.depth + 16, at = new Float32Array(2100);
    for (let i = 0; i < at.length; i += 3) at.set([(Math.random() - 0.5) * wide, Math.random() * this.skyHeight, Math.random() * deep - deep * 0.6], i);
    const shape = new BufferGeometry();
    shape.setAttribute('position', new BufferAttribute(at, 3));
    const snow = new Points(shape, new PointsMaterial({ color: 0xe6f0ff, size: FLAKE, map: this.flake(), transparent: true, opacity: 0.9, depthWrite: false }));
    // Close to the camera a flake would be as large as a window
    snow.material.onBeforeCompile = shader => {
      shader.vertexShader = shader.vertexShader.replace('#include <logdepthbuf_vertex>', `gl_PointSize = min(gl_PointSize, size * ${(LARGEST_FLAKE / FLAKE).toFixed(1)});
	#include <logdepthbuf_vertex>`);
    };
    snow.frustumCulled = false;
    this.scene.add(snow);
    return snow;
  }
  /** Round, and soft at the edge. */
  private flake(): Texture {
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = 32;
    const pen = canvas.getContext('2d')!, light = pen.createRadialGradient(16, 16, 0, 16, 16, 16);
    light.addColorStop(0, '#ffffff');
    light.addColorStop(0.4, '#ffffffd0');
    light.addColorStop(1, '#ffffff00');
    pen.fillStyle = light;
    pen.fillRect(0, 0, 32, 32);
    return new CanvasTexture(canvas);
  }

  private get skyHeight(): number { return Math.max(12, this.building.height + 6); }

  // ---------- what it shows ----------

  private empty(): void {
    this.lit.clear();
    this.selected = null;
    this.thinking = this.showing = false;
    this.towers.forEach(t => { this.scene.remove(t.mesh); t.mesh.geometry.dispose(); t.mesh.material.dispose(); });
    this.towers = [];
  }

  rest(): void { this.empty(); }

  search(): void {
    this.empty();
    this.thinking = true;
    this.scan = 0;
  }

  /** Lights the rooms, in the order of the rows. Without the sequence they are lit at once. */
  light(rooms: string[], sequence: boolean): void {
    this.empty();
    this.showing = true;
    this.age = 0;
    this.snap = !sequence;
    for (const room of rooms) {
      const index = this.lit.size;
      if (this.rooms.has(room) && !this.lit.has(room)) this.lit.set(room, { index, delay: sequence && index < ANIMATED ? index * STEP : 0 });
    }
  }

  raise(towers: Tower[], sequence: boolean): void {
    this.empty();
    this.showing = true;
    this.age = 0;
    this.snap = !sequence;
    const between = Math.min(2.5, Math.max(1.5, (this.building.width + 1) / towers.length));
    this.towers = towers.map((tower, i) => {
      const mesh = new Mesh(new BoxGeometry(1, 1, 1), new MeshBasicMaterial({ color: TOWER_COLORS[i % TOWER_COLORS.length], transparent: true, opacity: 0.92 }));
      mesh.position.set((i - (towers.length - 1) / 2) * between, 0, this.building.depth / 2 + 2.6);
      mesh.scale.set(1.1, 0.001, 1.1);
      this.scene.add(mesh);
      return { mesh, label: tower.label, color: `#${mesh.material.color.getHexString()}`, height: 0, to: Math.max(0.03, tower.part * TOWER_HEIGHT), delay: sequence ? i * STEP : 0 };
    });
  }

  select(room: string | null, label = ''): void { this.selected = room !== null && this.lit.has(room) ? { room, label } : null; }
  get litRooms(): string[] { return [...this.lit.keys()]; }
  get towerLabels(): string[] { return this.towers.map(t => t.label); }

  /** Snow and light that cost the most. */
  effects(on: boolean): void {
    this.effectsOn = on;
    this.snow.visible = this.lobbyLight.visible = on;
  }

  resize(width: number, height: number): void {
    this.size = { width, height };
    this.camera.aspect = width / height;
    this.camera.updateProjectionMatrix();
  }

  // ---------- how it moves ----------

  /** Where the camera wants to be, before the user turns the hotel. */
  private view(still: boolean): View {
    const narrow = Math.max(1, 1.08 / (this.size.width / this.size.height));
    const target = new Vector3(0.1, this.building.height * 0.52, 0);
    let yaw = 0.52, pitch = 0.17, distance = this.away * narrow;
    const chosen = this.selected && this.rooms.get(this.selected.room);
    if (this.thinking && !still) { yaw += 0.45; pitch = 0.36; distance *= 0.94; }
    if (this.towers.length) {
      const wide = this.towers[this.towers.length - 1].mesh.position.x * 2 + 2;
      yaw = 0.16;
      pitch = 0.2;
      target.set(0, 3.6, this.building.depth / 2 - 0.5);   // above the towers: their labels need room below the title
      distance = Math.max(Math.max(this.reach * 3.25, wide * 1.9) * narrow, this.towersFit(target, pitch));
    }
    if (chosen) {
      target.lerp(chosen.home, 0.75);
      yaw = chosen.place.side ? 0.95 : 0.22;
      distance *= 0.72;
    }
    return { yaw, pitch, distance, target };
  }

  /** How far away the camera sees every tower from its foot to its top, however the hotel is turned. */
  private towersFit(target: Vector3, pitch: number): number {
    const high = Math.tan(this.camera.fov / 2 * Math.PI / 180) * 0.92, wide = high * this.camera.aspect;
    const { x, z } = this.towers[this.towers.length - 1].mesh.position;
    let distance = 0;
    for (const yaw of [LEFT_END, -0.5, 0, 0.5, 1, RIGHT_END]) {
      const back = new Vector3(Math.sin(yaw) * Math.cos(pitch), Math.sin(pitch), Math.cos(yaw) * Math.cos(pitch));
      const right = new Vector3(Math.cos(yaw), 0, -Math.sin(yaw)), up = back.clone().cross(right);
      for (const cx of [-x - 0.55, x + 0.55]) for (const cy of [0, TOWER_HEIGHT]) for (const cz of [z - 0.55, z + 0.55]) {
        const corner = new Vector3(cx, cy, cz).sub(target);
        distance = Math.max(distance, corner.dot(back) + Math.max(Math.abs(corner.dot(up)) / high, Math.abs(corner.dot(right)) / wide));
      }
    }
    return distance;
  }

  /** The angles that the user can turn to: rooms are always in sight, and the name is never seen from behind. */
  private ends({ yaw, pitch, distance, target }: View): [number, number] {
    const beforeSign = Math.acos(Math.min(1, Math.max(0, (this.building.depth / 2 + 0.5 - target.z) / (Math.cos(pitch) * distance))));
    const right = this.building.places.some(p => p.side) ? Math.min(RIGHT_END, beforeSign) : Math.min(-LEFT_END, beforeSign);
    return [LEFT_END + SWAY, Math.max(yaw, right - SWAY)];
  }

  /** The turn after the user has dragged a bit further, with a soft stop at both ends. */
  turned(turn: number, by: number): number {
    const view = this.view(false), [from, to] = this.ends(view);
    return view.yaw - turnSoftly(view.yaw - turn, -by, from, to);
  }

  /** Moves everything on by some seconds. False when nothing will change any more. */
  step(seconds: number, { turn, dragging, still, calm }: StepOptions): boolean {
    const atOnce = still || this.snap;
    this.snap = false;
    let moving = this.thinking && !still;
    const part = (rate: number) => atOnce ? 1 : 1 - Math.exp(-seconds * rate);
    /** From a value towards another one, and exactly there at the end. */
    const toward = (now: number, to: number, rate: number) => {
      const next = now + (to - now) * part(rate);
      if (Math.abs(to - next) < 0.002) return to;
      moving = true;
      return next;
    };
    if (!calm) this.clock += seconds;
    this.age += seconds;

    // The camera
    const view = this.view(still), { pitch, distance, target } = view, [from, to] = this.ends(view);
    const yaw = Math.min(to, Math.max(from, view.yaw - turn)) + Math.sin(this.clock / 5.2) * SWAY;
    this.yaw = toward(this.yaw, yaw, dragging ? 14 : 2.4);
    this.pitch = toward(this.pitch, pitch, 2);
    this.distance = toward(this.distance, distance, 2.2);
    this.look.set(toward(this.look.x, target.x, 2.6), toward(this.look.y, target.y, 2.6), toward(this.look.z, target.z, 2.6));
    this.camera.position.set(
      this.look.x + Math.sin(this.yaw) * Math.cos(this.pitch) * this.distance, this.look.y + Math.sin(this.pitch) * this.distance,
      this.look.z + Math.cos(this.yaw) * Math.cos(this.pitch) * this.distance);
    this.camera.lookAt(this.look);
    this.camera.updateMatrixWorld();

    // The sheet of light, from the roof to the lobby
    this.scan = this.thinking ? (this.scan + seconds * 0.95) % 1.15 : 0;
    const level = this.building.height + 0.4 - this.scan * this.building.height;
    this.sheet.visible = this.thinking && !still;
    this.sheet.position.y = level;
    this.sheet.material.opacity = 0.28;

    // Rooms
    const paint = (color: Color, to: Color, rate: number) => {
      const next = part(rate);
      if (Math.max(Math.abs(color.r - to.r), Math.abs(color.g - to.g), Math.abs(color.b - to.b)) < 0.01) color.copy(to);
      else { color.lerp(to, next); if (next < 1) moving = true; }
    };
    for (const [code, room] of this.rooms) {
      const light = this.lit.get(code), on = !!light && (atOnce || this.age >= light.delay);
      if (light && !on) moving = true;
      room.slid = toward(room.slid, on ? (code === this.selected?.room ? 1.15 : 0.55) : 0, on ? 9 : 7);
      room.group.position.copy(room.home).addScaledVector(room.out, room.slid);
      if (this.sheet.visible && Math.abs(level - room.place.y) < ROOM_HEIGHT * 0.45) room.window.material.color.copy(ICE);
      else paint(room.window.material.color, on ? GOLD : this.showing ? OFF : DARK, on ? 9 : 4);
      paint(room.wall.material.color, on ? GLOW : WALL, 9);
      room.wall.material.emissive.copy(on ? GLOW : OFF);
      room.wall.material.emissiveIntensity = on ? 0.42 : 0.05;
    }

    for (const tower of this.towers) {
      if (atOnce || this.age >= tower.delay) tower.height = toward(tower.height, tower.to, 8); else moving = true;
      tower.mesh.scale.y = Math.max(0.001, tower.height);
      tower.mesh.position.y = tower.height / 2;
    }

    if (!calm && this.effectsOn) this.fall(seconds);
    this.scene.updateMatrixWorld();
    return moving;
  }

  private fall(seconds: number): void {
    const at = this.snow.geometry.attributes['position'] as BufferAttribute, values = at.array;
    for (let i = 1; i < values.length; i += 3) {
      values[i] -= seconds * (0.5 + (i % 7) * 0.07);
      values[i - 1] += Math.sin(this.clock / 1.5 + i) * seconds * 0.12;
      if (values[i] < 0) values[i] = this.skyHeight;
    }
    at.needsUpdate = true;
  }

  // ---------- where it is on the screen ----------

  private onScreen(point: Vector3): { x: number; y: number } {
    const p = point.project(this.camera);
    return { x: (p.x + 1) / 2 * this.size.width, y: (1 - p.y) / 2 * this.size.height };
  }

  labels(): Label[] {
    const labels = this.towers.filter(t => t.height > 0).map((t, i): Label =>
      ({ key: `tower ${i}`, text: t.label, strong: false, color: t.color, ...this.onScreen(new Vector3(t.mesh.position.x, t.height + 0.45, t.mesh.position.z)) }));
    for (const [code, light] of this.lit) {
      const strong = this.selected?.room === code, room = this.rooms.get(code)!;
      if (this.selected ? !strong : light.index >= MAX_LABELS || room.slid < 0.2) continue;
      // Not through the wall: only when the room faces the camera
      if (this.camera.position.clone().sub(room.home).normalize().dot(room.out) < 0.12) continue;
      const above = room.group.position.clone();
      above.y += 0.52;
      labels.push({ key: code, text: strong ? this.selected!.label : code, strong, ...this.onScreen(above) });
    }
    return labels;
  }

  /** The glowing room at a point of the picture; not one behind a wall. */
  roomAt(x: number, y: number): string | null {
    const ray = new Raycaster();
    ray.setFromCamera(new Vector2(x / this.size.width * 2 - 1, 1 - y / this.size.height * 2), this.camera);
    const parts = [this.body, ...[...this.rooms.values()].flatMap(r => [r.wall, r.window])];
    const room: string | undefined = ray.intersectObjects(parts, false)[0]?.object.userData['room'];
    return room !== undefined && this.lit.has(room) ? room : null;
  }

  /** Where a room is on the picture. */
  whereIs(code: string): { x: number; y: number } | null {
    const room = this.rooms.get(code);
    return room ? this.onScreen(room.group.position.clone()) : null;
  }

  /** three keeps shapes, materials and textures on the graphics card until it is told to let them go. */
  dispose(): void {
    this.scene.traverse(object => {
      const { geometry, material } = object as Partial<Mesh>;
      geometry?.dispose();
      for (const m of material ? [material].flat() as (Material & { map?: Texture | null })[] : []) { m.map?.dispose(); m.dispose(); }
      if (object instanceof InstancedMesh) object.dispose();
    });
    this.scene.clear();
    this.rooms.clear();
    this.lit.clear();
    this.towers = [];
  }
}
