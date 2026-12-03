import { Pipe, PipeTransform } from '@angular/core';

export interface TextSegment {
  text: string;
  mention: boolean;
}

/**
 * Splits post or comment text into plain parts and @mentions, so mentions can be highlighted without using innerHTML.
 * Only the names the server recorded as mentions (people who can see the post) are highlighted; any other "@word" stays plain text.
 * Matching follows the server: "@" + the name (any case), not inside an email address and not followed by more name characters.
 */
@Pipe({ name: 'mentionSegments', standalone: true })
export class MentionSegmentsPipe implements PipeTransform {
  transform(text: string | null | undefined, mentions: string[] | null | undefined): TextSegment[] {
    const value = text ?? '';
    const names = (mentions ?? []).filter(n => !!n).sort((a, b) => b.length - a.length);
    if (!names.length || !value.includes('@')) {
      return [{ text: value, mention: false }];
    }

    const escaped = names.map(n => n.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
    const pattern = new RegExp(`(?<![\\w.@])@(?:${escaped.join('|')})(?![\\w\\-]|\\.\\w)`, 'gi');

    const segments: TextSegment[] = [];
    let last = 0;
    for (const match of value.matchAll(pattern)) {
      const start = match.index ?? 0;
      if (start > last) {
        segments.push({ text: value.slice(last, start), mention: false });
      }
      segments.push({ text: match[0], mention: true });
      last = start + match[0].length;
    }
    if (last < value.length) {
      segments.push({ text: value.slice(last), mention: false });
    }
    return segments;
  }
}
