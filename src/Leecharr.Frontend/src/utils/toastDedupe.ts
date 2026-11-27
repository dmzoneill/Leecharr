export type ToastDedupeType = "success" | "error" | "info" | "warning";

export const TOAST_DEDUP_WINDOW_MS = 1000;

export function toastDedupeKey(
  message: string,
  type: ToastDedupeType,
): string {
  return `${type}:${message}`;
}

export function shouldAcceptToast(
  recent: Map<string, number>,
  message: string,
  type: ToastDedupeType,
  now: number = Date.now(),
  windowMs: number = TOAST_DEDUP_WINDOW_MS,
): boolean {
  const key = toastDedupeKey(message, type);
  const prev = recent.get(key);
  if (prev !== undefined && now - prev < windowMs) {
    return false;
  }
  recent.set(key, now);
  return true;
}
