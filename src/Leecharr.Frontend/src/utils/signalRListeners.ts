/**
 * SignalR JS lowercases hub method names, so TorrentDeleted and torrentDeleted
 * are the same listener slot. Keep the first spelling and drop case-duplicates.
 */
export function uniqueSignalRListenerEvents(
  eventNames: Iterable<string>,
): string[] {
  const seen = new Set<string>();
  const unique: string[] = [];
  for (const event of eventNames) {
    const key = event.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    unique.push(event);
  }
  return unique;
}

export const SIGNALR_TOAST_DEDUP_WINDOW_MS = 1000;

export function createRecentKeyGate(
  windowMs: number = SIGNALR_TOAST_DEDUP_WINDOW_MS,
): (key: string, now?: number) => boolean {
  const recent = new Map<string, number>();
  return (key: string, now: number = Date.now()): boolean => {
    const prev = recent.get(key);
    if (prev !== undefined && now - prev < windowMs) {
      return false;
    }
    recent.set(key, now);
    return true;
  };
}
