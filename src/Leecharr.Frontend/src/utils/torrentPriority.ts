export type TorrentPriority = "high" | "normal" | "low";

export function getTorrentPriority(
  priority: number | null | undefined,
): TorrentPriority {
  return priority === 2 ? "high" : priority === 1 ? "normal" : "low";
}

export function getTorrentPriorityIndicator(
  priority: number | null | undefined,
): "↑" | "" | "↓" {
  const normalized = getTorrentPriority(priority);
  return normalized === "high" ? "↑" : normalized === "low" ? "↓" : "";
}

export function getTorrentPriorityBackground(
  priority: number | null | undefined,
): string | undefined {
  const normalized = getTorrentPriority(priority);
  return normalized === "high"
    ? "rgba(34, 197, 94, 0.06)"
    : normalized === "low"
      ? "rgba(239, 68, 68, 0.06)"
      : undefined;
}
