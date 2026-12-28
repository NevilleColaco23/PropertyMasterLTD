import { Type } from '@angular/core';
import { getCurrentUserId } from '../../../core/auth/current-user';
import { LookPicture } from './look-picture';

/** The colours a look can set. Without one, the page keeps those in query-builder.component.css. */
export interface LookColors {
  page: string; panel: string; field: string; head: string; line: string; rule: string; 'rule-soft': string; border: string; 'border-soft': string;
  ink: string; text: string; dim: string; faint: string; accent: string; 'accent-soft': string; 'on-accent': string;
  error: string; warn: string; 'warn-mark': string; hover: string;
}

export interface Look {
  key: string;
  name: string;
  /** Null: the app's own colours. They are here and not with the picture, so the page has them from its first moment. */
  colors: LookColors | null;
  /** Loads the picture, only when the look is in use. Null: no picture. */
  picture: (() => Promise<Type<LookPicture>>) | null;
  /** The picture's height, for one that takes a moment to load: its place is there from the start. */
  height?: string;
  /** It draws the rooms of one hotel. Results that do not fit in there get the replacement. */
  needsHotel?: boolean;
  /** Its groups can be selected. */
  picksGroups?: boolean;
}

const HEIGHT = 'clamp(320px, 46vh, 520px)';

/** Shows every result, so it is also the replacement for the pictures of a hotel. */
export const ORB: Look = {
  key: 'ai-orb', name: 'AI orb', height: HEIGHT, picksGroups: true,
  colors: {
    page: '#03050f', panel: '#0c1128', field: '#121936', head: '#10162f', line: '#29335f', rule: '#29335f', 'rule-soft': '#1d2547', border: '#7482bd', 'border-soft': '#414e85',
    ink: '#f5f7ff', text: '#dde3f8', dim: '#aab4da', faint: '#95a0cb', accent: '#ff7ba6', 'accent-soft': '#251a42', 'on-accent': '#2c0212',
    error: '#ff9d94', warn: '#ffd58a', 'warn-mark': '#ffc65c', hover: '#151c3b'
  },
  picture: () => import('./ai-orb/ai-orb.component').then(m => m.AiOrbComponent)
};

/** The looks in the "Look" menu. The first one is the start look. */
export const LOOKS: Look[] = [
  {
    key: 'hotel-3d', name: '3D hotel', height: HEIGHT, needsHotel: true,
    colors: {
      page: '#060c1c', panel: '#0d1730', field: '#14203f', head: '#101b38', line: '#233560', rule: '#233560', 'rule-soft': '#1c2a4e', border: '#6d83b8', 'border-soft': '#3d5288',
      ink: '#f1f6ff', text: '#dbe5f7', dim: '#a8b8d8', faint: '#93a5cb', accent: '#ffc864', 'accent-soft': '#1d2b52', 'on-accent': '#2a1a00',
      error: '#ff9d94', warn: '#ffd58a', 'warn-mark': '#ffc864', hover: '#16234a'
    },
    picture: () => import('./hotel-3d/hotel-3d.component').then(m => m.Hotel3dComponent)
  },
  {
    key: 'hotel-windows', name: 'Hotel windows', needsHotel: true,
    colors: {
      page: '#050b1d', panel: '#0b1633', field: '#101f45', head: '#0f1c40', line: '#1f3160', rule: '#1f3160', 'rule-soft': '#1a2a55', border: '#6680b8', 'border-soft': '#3a5190',
      ink: '#eaf2ff', text: '#d5e0f5', dim: '#a3b4d6', faint: '#8fa3cc', accent: '#3ee0ff', 'accent-soft': '#0e2f52', 'on-accent': '#04101f',
      error: '#ff9d94', warn: '#ffd58a', 'warn-mark': '#ffc65c', hover: '#12244d'
    },
    picture: () => import('./hotel-windows/hotel-windows.component').then(m => m.HotelWindowsComponent)
  },
  ORB,
  {
    key: 'points-of-light', name: 'Points of light', height: HEIGHT, picksGroups: true,
    colors: {
      page: '#0e0914', panel: '#1b1226', field: '#241932', head: '#21162f', line: '#3b2a50', rule: '#3b2a50', 'rule-soft': '#2c1f3d', border: '#8d74a8', 'border-soft': '#5a4474',
      ink: '#fff3ec', text: '#eee0ea', dim: '#bfb0cc', faint: '#a898b8', accent: '#ff7a59', 'accent-soft': '#3a1c2c', 'on-accent': '#2b0d04',
      error: '#ff9db0', warn: '#ffd58a', 'warn-mark': '#ffd166', hover: '#2a1c3a'
    },
    picture: () => import('./points-of-light/points-of-light.component').then(m => m.PointsOfLightComponent)
  },
  {
    key: 'key-cards', name: 'Key cards', height: HEIGHT, picksGroups: true,
    colors: {
      page: '#07090f', panel: '#12161f', field: '#181e2a', head: '#161b26', line: '#2b3342', rule: '#2b3342', 'rule-soft': '#212835', border: '#74829b', 'border-soft': '#465268',
      ink: '#f4f8ff', text: '#dde5f0', dim: '#a9b4c6', faint: '#95a1b5', accent: '#b8fff0', 'accent-soft': '#1b3a3d', 'on-accent': '#04211c',
      error: '#ff9d94', warn: '#ffd58a', 'warn-mark': '#ffc65c', hover: '#1b2230'
    },
    picture: () => import('./key-cards/key-cards.component').then(m => m.KeyCardsComponent)
  },
  { key: 'none', name: 'No picture', colors: null, picture: null }
];

/** The look as CSS variables. The last two are the Transparent theme's, which would otherwise make the panels light. */
export const lookStyle = (look: Look): Record<string, string> => look.colors
  ? { ...Object.fromEntries(Object.entries(look.colors).map(([name, color]) => [`--qb-${name}`, color])), '--glass-panel': look.colors.panel, '--glass-line': look.colors.line }
  : {};

export const lookKey = (): string => `queryBuilderLook:${getCurrentUserId()}`;

/** The user's look, or the start look when none is remembered, it no longer exists, or the browser stores nothing. */
export function rememberedLook(): Look {
  let key: string | null = null;
  try { key = localStorage.getItem(lookKey()); } catch { /* the start look */ }
  return LOOKS.find(l => l.key === key) ?? LOOKS[0];
}

export function rememberLook(look: Look): void {
  try { localStorage.setItem(lookKey(), look.key); } catch { /* it stays until the page is left */ }
}
