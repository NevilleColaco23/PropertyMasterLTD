import { MAX_ROOMS, roomKey } from './hotel-windows/hotel-windows.logic';
import { PictureInput } from './look-picture';

const roomCount = (codes: string[]): number => new Set(codes.map(roomKey).filter(Boolean)).size;

/** The rooms can be drawn as a hotel. */
export const fitsHotel = (codes: string[] | null): codes is string[] => !!codes && roomCount(codes) > 0 && roomCount(codes) <= MAX_ROOMS;

/**
 * Why a picture of one hotel cannot show this, as a sentence; null when it can.
 * @param codes The hotel's rooms. undefined: still loading, null: could not be loaded.
 * @returns undefined when that depends on rooms that are still loading.
 */
export function whyNotHotel(name: string, input: PictureInput, codes: string[] | null | undefined): string | null | undefined {
  const { hotels, canSeeRooms, state, grouped, groups, page, roomColumn } = input;
  if (!canSeeRooms) return `${name} needs access to Rooms Master.`;
  if (hotels.length !== 1) return `${name} can show only one hotel.`;
  if (state === 'result' && page?.rows.length) {
    if (grouped && !groups) return `${name} cannot draw these groups.`;
    if (!grouped && !page.columns.some(c => c.key === roomColumn)) return `${name} can show only results with rooms.`;
  }
  if (codes === undefined) return undefined;
  if (codes === null) return 'The rooms could not be loaded.';
  const count = roomCount(codes);
  if (!count) return 'This hotel has no rooms yet.';
  return count > MAX_ROOMS ? `${name} can show at most ${MAX_ROOMS} rooms, and this hotel has ${count}.` : null;
}
