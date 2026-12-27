export function formatBytes(bytes: number | null | undefined): string {
  if (
    bytes == null ||
    Number.isNaN(Number(bytes)) ||
    !Number.isFinite(Number(bytes)) ||
    Number(bytes) === 0
  ) {
    return "0 B";
  }
  const n = Number(bytes);
  const isNegative = n < 0;
  const absBytes = Math.abs(n);
  const units = ["B", "KB", "MB", "GB", "TB", "PB"];
  const i = Math.max(
    0,
    Math.min(units.length - 1, Math.floor(Math.log(absBytes) / Math.log(1024))),
  );
  const val = absBytes / Math.pow(1024, i);
  let unit = units[0];
  for (const [index, name] of units.entries()) {
    if (index === i) {
      unit = name;
    }
  }
  return `${isNegative ? "-" : ""}${val.toFixed(i > 0 ? 1 : 0)} ${unit}`;
}

export function formatSpeed(bytesPerSecond: number | null | undefined): string {
  return `${formatBytes(bytesPerSecond)}/s`;
}

export function formatRatio(ratio?: number | null): string {
  if (ratio == null || Number.isNaN(Number(ratio)) || !Number.isFinite(Number(ratio)))
    return "-";
  return Number(ratio).toFixed(2);
}

export const formatFileSize = formatBytes;

export function formatDate(dateString: string | null): string {
  if (!dateString) return "-";
  return new Date(dateString).toLocaleString();
}

export function formatDuration(startDate: string): string {
  const start = new Date(startDate).getTime();
  const now = Date.now();
  const seconds = Math.floor((now - start) / 1000);
  const days = Math.floor(seconds / 86400);
  const hours = Math.floor((seconds % 86400) / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  if (days > 0) return `${days}d ${hours}h`;
  if (hours > 0) return `${hours}h ${minutes}m`;
  return `${minutes}m`;
}

export function formatSeconds(seconds: number | undefined | null): string {
  if (!seconds || Number.isNaN(Number(seconds)) || Number(seconds) <= 0) return "-";
  const sec = Math.floor(Number(seconds));
  const h = Math.floor(sec / 3600);
  const m = Math.floor((sec % 3600) / 60);
  const s = sec % 60;
  if (h > 0) return `${h}h ${m}m ${s}s`;
  if (m > 0) return `${m}m ${s}s`;
  return `${s}s`;
}

export function formatUptime(seconds: number | undefined | null): string {
  if (!seconds || Number.isNaN(Number(seconds)) || Number(seconds) <= 0) return "0m";
  const sec = Number(seconds);
  const days = Math.floor(sec / 86400);
  const hours = Math.floor((sec % 86400) / 3600);
  const minutes = Math.floor((sec % 3600) / 60);
  if (days > 0) return `${days}d ${hours}h ${minutes}m`;
  if (hours > 0) return `${hours}h ${minutes}m`;
  return `${minutes}m`;
}

function isSchemeChar(c: string): boolean {
  const lower = c.toLowerCase();
  return (
    (lower >= "a" && lower <= "z") ||
    (c >= "0" && c <= "9") ||
    c === "+" ||
    c === "." ||
    c === "-"
  );
}

export function extractTrackerDomain(url: string | null | undefined): string {
  if (!url || typeof url !== "string") return "Unknown";
  const trimmed = url.trim();
  if (!trimmed) return "Unknown";
  try {
    const parsed = new URL(trimmed);
    if (parsed.hostname) return parsed.hostname.toLowerCase();
  } catch {
    // Fallback to regex parser
  }
  // Same result as trimmed.match(/^(?:[a-z0-9+.-]+:\/\/)?([^/:]+)/i),
  // found by scanning the string instead of with a regex.
  let start = 0;
  const schemeEnd = trimmed.indexOf("://");
  if (schemeEnd > 0) {
    let schemeValid = true;
    for (const c of trimmed.slice(0, schemeEnd).split("")) {
      if (!isSchemeChar(c)) {
        schemeValid = false;
        break;
      }
    }
    if (schemeValid) {
      start = schemeEnd + 3;
    }
  }
  let end = start;
  for (const c of trimmed.slice(start).split("")) {
    if (c === "/" || c === ":") {
      break;
    }
    end++;
  }
  if (end > start) {
    return trimmed.slice(start, end).toLowerCase();
  }
  if (start > 0) {
    // The scheme matched but nothing follows it, so match without the scheme
    end = 0;
    for (const c of trimmed.split("")) {
      if (c === "/" || c === ":") {
        break;
      }
      end++;
    }
    if (end > 0) {
      return trimmed.slice(0, end).toLowerCase();
    }
  }
  return "Unknown";
}

export function normalizeGenres(
  genres: string[] | string | undefined | null,
): string[] {
  if (!genres) return [];
  if (Array.isArray(genres)) return genres;
  if (typeof genres === "string") {
    return genres
      .split(",")
      .map((g) => g.trim())
      .filter((g) => g.length > 0);
  }
  return [];
}
