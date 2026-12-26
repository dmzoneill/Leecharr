import React, {
  useState,
  useCallback,
  useMemo,
  useRef,
  useEffect,
} from "react";
import { useVirtualizer, type VirtualItem } from "@tanstack/react-virtual";
import { useTorrentStore, applyTelemetry } from "../stores/useTorrentStore";
import {
  useStartSeeding,
  useStopSeeding,
  useDeleteTorrent,
  useUpdateTorrent,
  useRecheckTorrent,
  useMoveTorrentQueue,
  useMoveTorrentQueueBatch,
  useDownloadHistory,
  useArrConnections,
} from "../api/hooks";
import {
  formatBytes,
  formatSpeed,
  formatRatio,
  formatDate,
  formatSeconds,
  extractTrackerDomain,
} from "../utils/formatters";
import { getMediaDeepLink } from "../utils/arrLinks";
import { getTorrentBadges } from "../utils/milestones";
import TorrentContextMenu from "./TorrentContextMenu";
import TrackerFavicon from "./TrackerFavicon";
import { MediaArtworkImage } from "./common/MediaArtworkImage";
import type { Torrent, DownloadHistoryEntry, ArrConnection } from "../api/types";
import { filterTorrents } from "../utils/filterUtils";
import { computeTorrentListClickSelection } from "../utils/torrentListSelection";
import { useTranslation } from "../i18n";
import { useAnnounceFeedback } from "../hooks/useAnnounceFeedback";
import { TorrentBandwidthSparkline } from "./TorrentBandwidthSparkline";
import {
  getTorrentPriority,
  getTorrentPriorityBackground,
  getTorrentPriorityIndicator,
} from "../utils/torrentPriority";
import {
  type ColumnKey,
  type ColumnDef,
  ALL_COLUMNS,
  getColumnLabel,
  loadVisibleColumns,
  saveVisibleColumns,
  loadColumnOrder,
  saveColumnOrder,
  loadColumnWidths,
  saveColumnWidths,
  loadTableSortPreferences,
  saveTableSortPreferences,
  SORT_KEY_STORAGE,
  SORT_ASC_STORAGE,
} from "../pages/torrentindex/columnPreferences";

export type { ColumnKey, ColumnDef };
export { ALL_COLUMNS, getColumnLabel };

// ---------------------------------------------------------------------------
// Leaf Telemetry Cell Components (Granular React.memo Subscriptions)
// ---------------------------------------------------------------------------

export const TorrentSpeedCell: React.FC<{
  torrentId: number;
  fallbackSpeed?: number;
  type: "download" | "upload";
}> = React.memo(({ torrentId, fallbackSpeed = 0, type }) => {
  const speed = useTorrentStore((state) => {
    const tel = state.telemetry[torrentId];
    if (!tel) return fallbackSpeed;
    const effectiveStatus = (tel.status || "").toLowerCase();
    const isInactive =
      effectiveStatus === "paused" ||
      effectiveStatus === "stopped" ||
      effectiveStatus === "error" ||
      effectiveStatus === "queued";
    if (isInactive) return 0;
    return type === "download"
      ? (tel.downloadSpeed ?? fallbackSpeed)
      : (tel.uploadSpeed ?? fallbackSpeed);
  });

  const isDownload = type === "download";
  return (
    <span
      style={{
        color:
          speed > 0
            ? isDownload
              ? "var(--success, #22c55e)"
              : "var(--accent, #ffd166)"
            : "var(--text-muted, #7e8092)",
        fontWeight: speed > 0 ? 600 : 400,
      }}
    >
      {formatSpeed(speed)}
    </span>
  );
});
TorrentSpeedCell.displayName = "TorrentSpeedCell";

export const TorrentProgressCell: React.FC<{
  torrentId: number;
  fallbackProgress?: number;
  fallbackStatus?: string;
}> = React.memo(({ torrentId, fallbackProgress = 0, fallbackStatus }) => {
  const progress = useTorrentStore(
    (state) => state.telemetry[torrentId]?.progress ?? fallbackProgress,
  );
  const status = useTorrentStore(
    (state) => state.telemetry[torrentId]?.status ?? fallbackStatus,
  );

  const rawPct = Math.min(100, Math.max(0, progress * 100));
  const isChecking = (status || "").toLowerCase() === "checking";

  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        gap: "8px",
        width: 120,
      }}
    >
      <div
        style={{
          flex: 1,
          height: 6,
          backgroundColor: "rgba(255, 255, 255, 0.1)",
          borderRadius: 3,
          overflow: "hidden",
        }}
      >
        <div
          style={{
            width: `${rawPct}%`,
            height: "100%",
            backgroundColor: isChecking
              ? "var(--info, #38bdf8)"
              : rawPct >= 100
                ? "var(--success, #22c55e)"
                : "var(--accent, #ffd166)",
            transition: "width 0.3s",
          }}
        />
      </div>
      <span
        style={{
          fontSize: "0.75rem",
          fontWeight: 600,
          width: 44,
          textAlign: "right",
          color: isChecking ? "var(--info, #38bdf8)" : undefined,
        }}
      >
        {rawPct.toFixed(1)}%
      </span>
    </div>
  );
});
TorrentProgressCell.displayName = "TorrentProgressCell";

export const TorrentStatusCell: React.FC<{
  torrentId: number;
  fallbackStatus?: string;
  fallbackProgress?: number;
}> = React.memo(
  ({ torrentId, fallbackStatus = "idle", fallbackProgress = 0 }) => {
    const { t } = useTranslation();
    const rawStatus = useTorrentStore(
      (state) => state.telemetry[torrentId]?.status ?? fallbackStatus,
    );
    const progress = useTorrentStore(
      (state) => state.telemetry[torrentId]?.progress ?? fallbackProgress,
    );

    const st = (rawStatus || "idle").toLowerCase();
    let color = "var(--text-muted, #7e8092)";
    let bg = "rgba(126, 128, 146, 0.15)";

    if (st === "downloading") {
      color = "var(--accent, #ffd166)";
      bg = "rgba(255, 209, 102, 0.15)";
    } else if (st === "stalled" || st === "stalleddl" || st === "stalledup") {
      color = "#f97316";
      bg = "rgba(249, 115, 22, 0.15)";
    } else if (st === "seeding" || st === "completed") {
      color = "var(--success, #22c55e)";
      bg = "rgba(34, 197, 94, 0.15)";
    } else if (st === "checking" || st === "queued") {
      color = "var(--info, #38bdf8)";
      bg = "rgba(56, 189, 248, 0.15)";
    } else if (
      st === "queuedforchecking" ||
      st === "checking_queued" ||
      st === "queued_check"
    ) {
      color = "#f59e0b";
      bg = "rgba(245, 158, 11, 0.15)";
    }

    const isQueuedRecheck =
      st === "queuedforchecking" ||
      st === "checking_queued" ||
      st === "queued_check";
    const statusLabel =
      st === "checking"
        ? `${t("torrentStatus.checking", "Checking")} (${(progress * 100).toFixed(1)}%)`
        : isQueuedRecheck
          ? t("torrentStatus.queuedforchecking", "Queued for Recheck")
          : t(
              "torrentStatus." + (rawStatus || "idle").toLowerCase(),
              rawStatus || "Idle",
            );

    return (
      <span
        className="badge"
        style={{
          backgroundColor: bg,
          color: color,
          fontWeight: 600,
          fontSize: "0.72rem",
          padding: "0.15rem 0.5rem",
          textTransform: "capitalize",
        }}
      >
        {statusLabel}
      </span>
    );
  },
);
TorrentStatusCell.displayName = "TorrentStatusCell";

export const TorrentEtaCell: React.FC<{
  torrentId: number;
  totalSize: number;
  fallbackEta?: number;
  fallbackProgress?: number;
  fallbackSpeed?: number;
  fallbackStatus?: string;
}> = React.memo(
  ({
    torrentId,
    totalSize,
    fallbackEta,
    fallbackProgress = 0,
    fallbackSpeed = 0,
    fallbackStatus,
  }) => {
    const { t } = useTranslation();
    const eta = useTorrentStore(
      (state) => state.telemetry[torrentId]?.eta ?? fallbackEta,
    );
    const progress = useTorrentStore(
      (state) => state.telemetry[torrentId]?.progress ?? fallbackProgress,
    );
    const downloadSpeed = useTorrentStore((state) => {
      const tel = state.telemetry[torrentId];
      if (!tel) return fallbackSpeed;
      const st = (tel.status || fallbackStatus || "").toLowerCase();
      const isInactive =
        st === "paused" ||
        st === "stopped" ||
        st === "error" ||
        st === "queued";
      return isInactive ? 0 : (tel.downloadSpeed ?? fallbackSpeed);
    });
    const status = useTorrentStore(
      (state) => state.telemetry[torrentId]?.status ?? fallbackStatus,
    );

    if (progress >= 1.0) {
      return <span>{t("torrents.table.done")}</span>;
    }
    const isInactive =
      status === "paused" ||
      status === "stopped" ||
      status === "error" ||
      status === "queued";
    if (isInactive) {
      return <span>∞</span>;
    }

    const etaSec =
      eta && eta > 0
        ? typeof eta === "number"
          ? eta
          : Number(eta)
        : downloadSpeed > 0
          ? Math.floor((totalSize * (1 - (progress || 0))) / downloadSpeed)
          : 0;

    return <span>{etaSec > 0 ? formatSeconds(etaSec) : "∞"}</span>;
  },
);
TorrentEtaCell.displayName = "TorrentEtaCell";

export const TorrentDownloadedCell: React.FC<{
  torrentId: number;
  totalSize: number;
  fallbackDownloaded?: number;
  fallbackProgress?: number;
}> = React.memo(
  ({ torrentId, totalSize, fallbackDownloaded, fallbackProgress = 0 }) => {
    const downloaded = useTorrentStore((state) => {
      const tel = state.telemetry[torrentId];
      if (tel?.downloaded !== undefined) return tel.downloaded;
      if (tel?.progress !== undefined) return totalSize * tel.progress;
      if (fallbackDownloaded !== undefined) return fallbackDownloaded;
      return totalSize * fallbackProgress;
    });

    return <span>{formatBytes(downloaded)}</span>;
  },
);
TorrentDownloadedCell.displayName = "TorrentDownloadedCell";

export const TorrentUploadedCell: React.FC<{
  torrentId: number;
  fallbackUploaded?: number;
}> = React.memo(({ torrentId, fallbackUploaded = 0 }) => {
  const uploaded = useTorrentStore(
    (state) => state.telemetry[torrentId]?.uploaded ?? fallbackUploaded,
  );
  return <span>{formatBytes(uploaded)}</span>;
});
TorrentUploadedCell.displayName = "TorrentUploadedCell";

export const TorrentRatioCell: React.FC<{
  torrentId: number;
  fallbackRatio?: number;
}> = React.memo(({ torrentId, fallbackRatio = 0 }) => {
  const ratio = useTorrentStore(
    (state) => state.telemetry[torrentId]?.ratio ?? fallbackRatio,
  );
  return (
    <span
      style={{
        fontWeight: 600,
        color:
          (ratio || 0) >= 1.0
            ? "var(--success, #22c55e)"
            : "var(--text-primary, #f8f4ed)",
      }}
    >
      {formatRatio(ratio || 0)}
    </span>
  );
});
TorrentRatioCell.displayName = "TorrentRatioCell";

export const TorrentSeedsPeersCell: React.FC<{
  torrentId: number;
  type: "seeds" | "peers";
  fallbackCount?: number;
  fallbackStatus?: string;
}> = React.memo(({ torrentId, type, fallbackCount = 0, fallbackStatus }) => {
  const count = useTorrentStore((state) => {
    const tel = state.telemetry[torrentId];
    const status = (tel?.status ?? fallbackStatus ?? "").toLowerCase();
    const isInactive =
      status === "paused" ||
      status === "stopped" ||
      status === "error" ||
      status === "queued";
    if (isInactive) return 0;
    return type === "seeds"
      ? (tel?.seeders ?? fallbackCount)
      : (tel?.leechers ?? fallbackCount);
  });

  if (type === "seeds") {
    return (
      <span style={{ color: "var(--success, #22c55e)", fontWeight: 600 }}>
        {count}
      </span>
    );
  }
  return <span>{count}</span>;
});
TorrentSeedsPeersCell.displayName = "TorrentSeedsPeersCell";

export const TorrentNameCell: React.FC<{
  torrent: Torrent;
  historyByHash: Map<string, DownloadHistoryEntry>;
  historyByTitle: Map<string, DownloadHistoryEntry>;
  arrConnections?: ArrConnection[] | null;
}> = React.memo(
  ({ torrent: tTorrent, historyByHash, historyByTitle, arrConnections }) => {
    const { t } = useTranslation();
    const historyMatch =
      (tTorrent.infoHash
        ? historyByHash.get(tTorrent.infoHash.toLowerCase())
        : undefined) ||
      (tTorrent.name
        ? historyByTitle.get(tTorrent.name.toLowerCase())
        : undefined);
    const meta = historyMatch?.metadata;
    const arrLink = historyMatch
      ? getMediaDeepLink(historyMatch, arrConnections)
      : null;
    const badges = getTorrentBadges(tTorrent);
    const mediaTitle = meta?.title || tTorrent.mediaTitle;
    const hasDistinctMediaTitle = Boolean(mediaTitle && mediaTitle !== tTorrent.name);
    const posterSrc =
      tTorrent.posterUrl ||
      tTorrent.artworkUrl ||
      tTorrent.bannerUrl ||
      meta?.posterUrl;

    return (
      <div
        style={{
          position: "relative",
          display: "flex",
          alignItems: "center",
          gap: "0.6rem",
          minWidth: 200,
          maxWidth: 460,
        }}
      >
        <div
          aria-hidden="true"
          style={{
            position: "absolute",
            inset: 0,
            zIndex: 0,
            opacity: 0.29,
            pointerEvents: "none",
          }}
        >
          <TorrentBandwidthSparkline
            torrentId={tTorrent.id}
            fallbackUploadSpeed={tTorrent.uploadSpeed}
            fallbackDownloadSpeed={tTorrent.downloadSpeed}
            ariaLabel=""
            style={{ width: "100%", height: "100%" }}
          />
        </div>

        <MediaArtworkImage
          src={posterSrc}
          alt={tTorrent.name}
          width={22}
          height={32}
          loading="eager"
          borderRadius="3px"
          fallbackIcon="🧲"
          style={{
            flexShrink: 0,
            boxShadow: "0 1px 3px rgba(0,0,0,0.3)",
          }}
        />

        <div
          style={{
            position: "relative",
            zIndex: 1,
            display: "flex",
            flexDirection: "column",
            gap: "2px",
            minWidth: 0,
            overflow: "hidden",
          }}
        >
          {hasDistinctMediaTitle && (
            <span
              style={{
                fontWeight: 600,
                color: "var(--text-primary, #f8f4ed)",
                overflow: "hidden",
                textOverflow: "ellipsis",
                whiteSpace: "nowrap",
              }}
              title={mediaTitle ?? undefined}
            >
              {mediaTitle}
            </span>
          )}

          <div style={{ display: "flex", alignItems: "center", gap: "6px" }}>
            {tTorrent.isPrivate && (
              <span
                className="badge"
                title={t("torrents.table.privateTooltip")}
                style={{
                  backgroundColor: "rgba(239, 68, 68, 0.2)",
                  color: "#f87171",
                  border: "1px solid rgba(239, 68, 68, 0.4)",
                  fontSize: "0.65rem",
                  padding: "0.05rem 0.35rem",
                  display: "inline-flex",
                  alignItems: "center",
                  gap: "3px",
                  flexShrink: 0,
                }}
              >
                <i className="fas fa-lock" style={{ fontSize: "0.6rem" }} />{" "}
                {t("torrents.filters.privateBep27")}
              </span>
            )}
            <span
              style={{
                fontWeight: hasDistinctMediaTitle ? 400 : 600,
                fontSize: hasDistinctMediaTitle ? "0.72rem" : undefined,
                color: hasDistinctMediaTitle
                  ? "var(--text-muted, #7e8092)"
                  : "var(--text-primary, #f8f4ed)",
                overflow: "hidden",
                textOverflow: "ellipsis",
                whiteSpace: "nowrap",
              }}
              title={tTorrent.name}
            >
              {tTorrent.name}
            </span>
            {arrLink && (
              <a
                href={arrLink.url}
                target="_blank"
                rel="noopener noreferrer"
                onClick={(e) => { e.stopPropagation(); }}
                style={{
                  fontSize: "0.68rem",
                  padding: "0.1rem 0.35rem",
                  borderRadius: "3px",
                  backgroundColor: "rgba(255, 209, 102, 0.15)",
                  color: "var(--accent, #ffd166)",
                  textDecoration: "none",
                  fontWeight: 600,
                  flexShrink: 0,
                }}
              >
                {arrLink.label} ↗
              </a>
            )}
          </div>

          {badges.length > 0 && (
            <div
              style={{
                display: "flex",
                gap: "4px",
                flexWrap: "wrap",
                marginTop: "2px",
              }}
            >
              {badges.slice(0, 3).map((b, i) => (
                <span
                  key={i}
                  className="badge"
                  title={b.title}
                  style={{
                    fontSize: "0.65rem",
                    padding: "0.05rem 0.3rem",
                    backgroundColor: `${b.color}22`,
                    color: b.color,
                    border: `1px solid ${b.color}44`,
                  }}
                >
                  {b.icon} {b.label}
                </span>
              ))}
            </div>
          )}
        </div>
      </div>
    );
  },
);
TorrentNameCell.displayName = "TorrentNameCell";

export interface TorrentCellProps {
  columnKey: ColumnKey;
  torrent: Torrent;
  rowIndex: number;
  historyByHash: Map<string, DownloadHistoryEntry>;
  historyByTitle: Map<string, DownloadHistoryEntry>;
  arrConnections?: ArrConnection[] | null;
}

export const TorrentCell: React.FC<TorrentCellProps> = React.memo(
  ({
    columnKey,
    torrent: t,
    rowIndex,
    historyByHash,
    historyByTitle,
    arrConnections,
  }) => {
    const { t: translate } = useTranslation();

    switch (columnKey) {
      case "#":
        return (
          <span
            style={{
              color: "var(--text-muted, #7e8092)",
              fontSize: "0.75rem",
            }}
          >
            {rowIndex + 1}
          </span>
        );

      case "queuePosition":
        return (
          <span
            style={{
              color: "var(--text-muted, #7e8092)",
              fontSize: "0.75rem",
            }}
          >
            {t.queuePosition && t.queuePosition > 0 ? t.queuePosition : "-"}
          </span>
        );

      case "name":
        return (
          <TorrentNameCell
            torrent={t}
            historyByHash={historyByHash}
            historyByTitle={historyByTitle}
            arrConnections={arrConnections}
          />
        );

      case "category": {
        const cat = t.category || t.label || translate("torrents.table.none");
        return (
          <span
            className="badge"
            style={{
              fontSize: "0.72rem",
              padding: "0.15rem 0.45rem",
              backgroundColor: "rgba(255, 255, 255, 0.06)",
              color: "var(--text-secondary, #c7c5d3)",
              fontWeight: 600,
              textTransform: "uppercase",
            }}
          >
            {cat}
          </span>
        );
      }

      case "status":
        return (
          <TorrentStatusCell
            torrentId={t.id}
            fallbackStatus={t.status}
            fallbackProgress={t.progress}
          />
        );

      case "progress":
        return (
          <TorrentProgressCell
            torrentId={t.id}
            fallbackProgress={t.progress}
            fallbackStatus={t.status}
          />
        );

      case "totalSize":
        return <span>{formatBytes(t.totalSize)}</span>;

      case "downloaded":
        return (
          <TorrentDownloadedCell
            torrentId={t.id}
            totalSize={t.totalSize}
            fallbackDownloaded={t.downloaded}
            fallbackProgress={t.progress}
          />
        );

      case "uploaded":
        return (
          <TorrentUploadedCell torrentId={t.id} fallbackUploaded={t.uploaded} />
        );

      case "downloadSpeed":
        return (
          <TorrentSpeedCell
            torrentId={t.id}
            fallbackSpeed={t.downloadSpeed}
            type="download"
          />
        );

      case "activity":
        return (
          <TorrentBandwidthSparkline
            torrentId={t.id}
            fallbackUploadSpeed={t.uploadSpeed}
            fallbackDownloadSpeed={t.downloadSpeed}
            ariaLabel={`Activity for ${t.name}`}
            style={{ width: 112, height: 28, marginLeft: "auto" }}
          />
        );

      case "uploadSpeed":
        return (
          <TorrentSpeedCell
            torrentId={t.id}
            fallbackSpeed={t.uploadSpeed}
            type="upload"
          />
        );

      case "ratio":
        return <TorrentRatioCell torrentId={t.id} fallbackRatio={t.ratio} />;

      case "seeders":
        return (
          <TorrentSeedsPeersCell
            torrentId={t.id}
            type="seeds"
            fallbackCount={t.seeders}
            fallbackStatus={t.status}
          />
        );

      case "leechers":
        return (
          <TorrentSeedsPeersCell
            torrentId={t.id}
            type="peers"
            fallbackCount={t.leechers}
            fallbackStatus={t.status}
          />
        );

      case "eta":
        return (
          <TorrentEtaCell
            torrentId={t.id}
            totalSize={t.totalSize}
            fallbackEta={t.eta}
            fallbackProgress={t.progress}
            fallbackSpeed={t.downloadSpeed}
            fallbackStatus={t.status}
          />
        );

      case "trackerUrl": {
        const domain = extractTrackerDomain(t.trackerUrl);
        return (
          <div
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: "0.4rem",
            }}
          >
            <TrackerFavicon urlOrHost={domain} size={14} />
            <span>{domain || "-"}</span>
          </div>
        );
      }

      case "priority":
        return (
          <span
            aria-label={`Priority: ${getTorrentPriority(t.priority)}`}
            title={`Priority: ${getTorrentPriority(t.priority)}`}
            style={{
              color: t.priority === 2
                ? "var(--success, #22c55e)"
                : t.priority === 0
                  ? "var(--danger, #ef4444)"
                  : undefined,
              fontWeight: t.priority === 1 ? 400 : 700,
              fontSize: "1rem",
            }}
          >
            {getTorrentPriorityIndicator(t.priority)}
          </span>
        );

      case "dateAdded":
        return <span>{t.dateAdded ? formatDate(t.dateAdded) : "-"}</span>;

      case "pieceCount":
        return <span>{t.pieceCount ?? "-"}</span>;

      case "pieceLength":
        return <span>{t.pieceLength ? formatBytes(t.pieceLength) : "-"}</span>;

      case "infoHash":
        return (
          <span style={{ fontFamily: "monospace", fontSize: "0.72rem" }}>
            {t.infoHash?.substring(0, 10)}...
          </span>
        );

      case "isPrivate":
        return t.isPrivate ? (
          <span
            className="badge"
            style={{
              backgroundColor: "rgba(239, 68, 68, 0.2)",
              color: "#f87171",
              border: "1px solid rgba(239, 68, 68, 0.4)",
              fontSize: "0.7rem",
              display: "inline-flex",
              alignItems: "center",
              gap: "4px",
            }}
            title={translate("torrents.table.privateTooltip")}
          >
            <i className="fas fa-lock" style={{ fontSize: "0.65rem" }} />{" "}
            {translate("torrents.filters.privateBep27")}
          </span>
        ) : (
          <span
            className="badge"
            style={{
              backgroundColor: "rgba(59, 130, 246, 0.15)",
              color: "#60a5fa",
              fontSize: "0.7rem",
              display: "inline-flex",
              alignItems: "center",
              gap: "4px",
            }}
            title={translate("torrents.table.publicTooltip")}
          >
            <i className="fas fa-globe" style={{ fontSize: "0.65rem" }} />{" "}
            {translate("torrents.filters.publicSwarm")}
          </span>
        );

      case "uploadLimit":
        return <span>{t.uploadLimit ? formatSpeed(t.uploadLimit) : "∞"}</span>;

      case "downloadLimit":
        return (
          <span>{t.downloadLimit ? formatSpeed(t.downloadLimit) : "∞"}</span>
        );

      case "initialSeeding":
        return (
          <span>
            {t.initialSeeding
              ? translate("common.yes")
              : translate("common.no")}
          </span>
        );

      case "sequentialDownload":
        return (
          <span>
            {t.sequentialDownload
              ? translate("common.yes")
              : translate("common.no")}
          </span>
        );

      case "lastActive":
        return <span>{t.lastActive ? formatDate(t.lastActive) : "-"}</span>;

      case "comment":
        return <span>{t.comment || "-"}</span>;

      case "createdBy":
        return <span>{t.createdBy || "-"}</span>;

      case "label":
        return <span>{t.label || "-"}</span>;

      case "superSeeding": {
        const legacySuper = (t as unknown as { superSeeding?: boolean }).superSeeding;
        return (
          <span>
            {(legacySuper ?? t.initialSeeding)
              ? translate("common.yes")
              : translate("common.no")}
          </span>
        );
      }

      case "forceStart":
        return (
          <span>
            {t.forceStart
              ? translate("common.yes")
              : translate("common.no")}
          </span>
        );

      case "active":
        return (
          <span>
            {t.active
              ? translate("common.yes")
              : translate("common.no")}
          </span>
        );

      case "availability":
        return (
          <span>
            {typeof t.availability === "number"
              ? t.availability.toFixed(2)
              : "-"}
          </span>
        );

      case "sessionUploaded":
        return <span>{formatBytes(t.sessionUploaded ?? 0)}</span>;

      case "sessionDownloaded":
        return <span>{formatBytes(t.sessionDownloaded ?? 0)}</span>;

      case "announceInterval":
        return (
          <span>
            {t.announceInterval
              ? formatSeconds(t.announceInterval)
              : "-"}
          </span>
        );

      case "nextUpdate": {
        const legacyNextAnnounce = (t as unknown as { nextAnnounce?: string | number }).nextAnnounce;
        const val = legacyNextAnnounce ?? t.nextUpdate;
        return (
          <span>
            {typeof val === "number"
              ? formatSeconds(val)
              : typeof val === "string"
                ? formatDate(val)
                : "-"}
          </span>
        );
      }

      case "creationDate":
        return <span>{t.creationDate ? formatDate(t.creationDate) : "-"}</span>;

      case "threshold":
        return (
          <span>
            {t.threshold !== undefined
              ? `${t.threshold}%`
              : "-"}
          </span>
        );

      case "smallTorrentLimit":
        return (
          <span>
            {t.smallTorrentLimit
              ? formatBytes(t.smallTorrentLimit)
              : "-"}
          </span>
        );

      default:
        return <span>{String((t as unknown as Record<string, unknown>)[columnKey] ?? "-")}</span>;
    }
  },
);
TorrentCell.displayName = "TorrentCell";

// ---------------------------------------------------------------------------
// Table Row Component
// ---------------------------------------------------------------------------

interface TorrentTableRowProps {
  torrent: Torrent;
  index: number;
  virtualRow?: VirtualItem;
  columns: ColumnDef[];
  isSelected: boolean;
  isChecked: boolean;
  onSelect?: (torrent: Torrent) => void;
  onRowClick?: (
    torrent: Torrent,
    index: number,
    event: React.MouseEvent,
  ) => void;
  onToggleSelect?: (id: number) => void;
  onContextMenu: (e: React.MouseEvent, torrent: Torrent | null) => void;
  historyByHash: Map<string, DownloadHistoryEntry>;
  historyByTitle: Map<string, DownloadHistoryEntry>;
  arrConnections?: ArrConnection[] | null;
  measureElement?: (node: HTMLElement | null) => void;
}

const TorrentTableRow = React.memo<TorrentTableRowProps>(
  ({
    torrent: t,
    index: idx,
    virtualRow,
    columns,
    isSelected,
    isChecked,
    onSelect,
    onRowClick,
    onToggleSelect,
    onContextMenu,
    historyByHash,
    historyByTitle,
    arrConnections,
    measureElement,
  }) => {
    const rowIndex = virtualRow?.index ?? idx;

    const handleRowClick = useCallback(
      (e: React.MouseEvent) => {
        const telTorrent = applyTelemetry(
          t,
          useTorrentStore.getState().telemetry[t.id],
        );
        if (onRowClick) {
          onRowClick(telTorrent, rowIndex, e);
        } else {
          onSelect?.(telTorrent);
        }
      },
      [onRowClick, onSelect, t, rowIndex],
    );

    const handleRowContextMenu = useCallback(
      (e: React.MouseEvent) => {
        onContextMenu(
          e,
          applyTelemetry(t, useTorrentStore.getState().telemetry[t.id]),
        );
      },
      [onContextMenu, t],
    );

    const handleRowKeyDown = useCallback(
      (e: React.KeyboardEvent) => {
        if (e.key === "Enter" || e.key === " ") {
          e.preventDefault();
          const telTorrent = applyTelemetry(
            t,
            useTorrentStore.getState().telemetry[t.id],
          );
          if (onRowClick) {
            onRowClick(telTorrent, rowIndex, e as unknown as React.MouseEvent);
          } else {
            onSelect?.(telTorrent);
          }
        }
      },
      [onRowClick, onSelect, t, rowIndex],
    );

    return (
      <tr
        ref={measureElement}
        data-index={rowIndex}
        className={`torrent-table-row ${isSelected ? "torrent-table-row-selected" : ""}`}
        role="button"
        tabIndex={0}
        onClick={handleRowClick}
        onKeyDown={handleRowKeyDown}
        onContextMenu={handleRowContextMenu}
        style={{
          cursor: "pointer",
          userSelect: "none",
          backgroundColor: isSelected
            ? "var(--bg-card-hover, #23284b)"
            : isChecked
              ? "rgba(255, 209, 102, 0.05)"
              : getTorrentPriorityBackground(t.priority) ?? "transparent",
          borderBottom: "1px solid var(--border-light)",
          fontSize: "0.82rem",
        }}
      >
        {onToggleSelect && (
          <td
            role="button"
            tabIndex={0}
            style={{ textAlign: "center", padding: "0.5rem" }}
            onClick={(e) => {
              e.preventDefault();
              e.stopPropagation();
              handleRowClick(e);
            }}
            onKeyDown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.stopPropagation();
                handleRowKeyDown(e);
              }
            }}
          >
            <input
              type="checkbox"
              className="torrent-checkbox"
              checked={isChecked}
              onClick={(e) => {
                e.preventDefault();
                e.stopPropagation();
                handleRowClick(e);
              }}
              onChange={(e) => { e.stopPropagation(); }}
              aria-label={`Select ${t.name}`}
            />
          </td>
        )}

        {columns.map((c) => (
          <td
            key={c.key}
            style={{
              padding: "0.55rem 0.75rem",
              textAlign: c.key === "activity" ? "right" : undefined,
              whiteSpace: "nowrap",
            }}
          >
            <TorrentCell
              columnKey={c.key}
              torrent={t}
              rowIndex={rowIndex}
              historyByHash={historyByHash}
              historyByTitle={historyByTitle}
              arrConnections={arrConnections}
            />
          </td>
        ))}
      </tr>
    );
  },
);
TorrentTableRow.displayName = "TorrentTableRow";

// ---------------------------------------------------------------------------
// Main TorrentTable Component
// ---------------------------------------------------------------------------

interface ContextMenuState {
  x: number;
  y: number;
  torrent: Torrent | null;
  selectedTorrents?: Torrent[];
}

export interface TorrentTableProps {
  torrents?: Torrent[];
  filter?: string;
  stateFilter?: string;
  trackerFilter?: string;
  privacyFilter?: string;
  selectedTagIds?: Set<number>;
  tagMatchMode?: "AND" | "OR";
  selectedTag?: string;
  selectedId?: number | null;
  selectedTorrentId?: number | null;
  onSelect?: (torrent: Torrent) => void;
  onSelectTorrent?: (id: number | null) => void;
  onPause?: (id: number) => void;
  onResume?: (id: number) => void;
  onDelete?: (payload: {
    id: number;
    deleteFiles?: boolean;
    ids?: number[];
  }) => void;
  selectedIds?: Set<number>;
  onToggleSelect?: (id: number) => void;
  onSelectAll?: (ids: number[]) => void;
  onSearchIndexers?: (query: string) => void;
  onNavigateTab?: (nav: string, subNav?: string) => void;
  visibleColumns?: Set<string>;
  onToggleColumn?: (key: string) => void;
  columnOrder?: ColumnKey[];
  onColumnOrderChange?: (
    orderOrUpdater: ColumnKey[] | ((prev: ColumnKey[]) => ColumnKey[]),
  ) => void;
  columnWidths?: Record<string, number>;
  onColumnWidthsChange?: (
    widthsOrUpdater:
      | Record<string, number>
      | ((prev: Record<string, number>) => Record<string, number>),
  ) => void;
  sortKey?: ColumnKey | null;
  sortAsc?: boolean;
  onSortChange?: (key: ColumnKey | null, asc?: boolean) => void;
}

export const TorrentTable: React.FC<TorrentTableProps> = ({
  torrents: propTorrents,
  filter,
  stateFilter,
  trackerFilter,
  privacyFilter,
  selectedTagIds,
  tagMatchMode = "OR",
  selectedTag,
  selectedId,
  onSelect,
  onPause,
  onResume,
  onDelete,
  selectedIds = new Set(),
  onToggleSelect,
  onSelectAll,
  onSearchIndexers,
  onNavigateTab,
  visibleColumns: propVisibleColumns,
  onToggleColumn: propToggleColumn,
  columnOrder: propColumnOrder,
  onColumnOrderChange: propOnColumnOrderChange,
  columnWidths: propColumnWidths,
  onColumnWidthsChange: propOnColumnWidthsChange,
  sortKey: propSortKey,
  sortAsc: propSortAsc,
  onSortChange: propOnSortChange,
}) => {
  const { t } = useTranslation();
  const startSeeding = useStartSeeding();
  const stopSeeding = useStopSeeding();
  const deleteTorrent = useDeleteTorrent();
  const updateTorrent = useUpdateTorrent();
  const recheckTorrent = useRecheckTorrent();
  const moveTorrentQueue = useMoveTorrentQueue();
  const moveTorrentQueueBatch = useMoveTorrentQueueBatch();
  const { announceOne, announceMany } = useAnnounceFeedback(propTorrents || []);

  const [internalSortState, setInternalSortState] = useState<{
    sortKey: ColumnKey | null;
    sortAsc: boolean;
  }>(loadTableSortPreferences);

  const sortKey =
    propSortKey !== undefined ? propSortKey : internalSortState.sortKey;
  const sortAsc =
    propSortAsc !== undefined ? propSortAsc : internalSortState.sortAsc;

  useEffect(() => {
    if (propSortKey !== undefined) return;
    function handleStorage(e: StorageEvent) {
      if (e.key === SORT_KEY_STORAGE || e.key === SORT_ASC_STORAGE) {
        setInternalSortState(loadTableSortPreferences());
      }
    }
    window.addEventListener("storage", handleStorage);
    return () => { window.removeEventListener("storage", handleStorage); };
  }, [propSortKey]);

  const [contextMenu, setContextMenu] = useState<ContextMenuState | null>(null);
  const [internalVisibleColumns, setInternalVisibleColumns] =
    useState<Set<string>>(loadVisibleColumns);
  const [internalColumnOrder, setInternalColumnOrder] =
    useState<ColumnKey[]>(loadColumnOrder);
  const [internalColumnWidths, setInternalColumnWidths] =
    useState<Record<string, number>>(loadColumnWidths);

  const visibleColumns = propVisibleColumns ?? internalVisibleColumns;
  const columnOrder = propColumnOrder ?? internalColumnOrder;
  const columnWidths = propColumnWidths ?? internalColumnWidths;

  const setColumnOrder = propOnColumnOrderChange ?? setInternalColumnOrder;
  const setColumnWidths = propOnColumnWidthsChange ?? setInternalColumnWidths;

  // Hover and Sort snapshot tracking for freeze-on-interaction
  const [isHovered, setIsHovered] = useState(false);
  const frozenOrderRef = useRef<number[]>([]);
  const lastSortKeyRef = useRef<ColumnKey | null>(sortKey);
  const lastSortAscRef = useRef<boolean>(sortAsc);
  const lastFilterKeyRef = useRef<string>("");

  // Drag-to-reorder state
  const dragColRef = useRef<ColumnKey | null>(null);
  const dragOverColRef = useRef<ColumnKey | null>(null);
  const [dragOverKey, setDragOverKey] = useState<ColumnKey | null>(null);

  // Column resize state
  const resizeStateRef = useRef<{
    key: string;
    startX: number;
    startWidth: number;
  } | null>(null);
  const resizeListenersRef = useRef<{
    move: (e: MouseEvent) => void;
    up: (e: MouseEvent) => void;
  } | null>(null);

  useEffect(() => {
    return () => {
      if (resizeListenersRef.current) {
        document.removeEventListener(
          "mousemove",
          resizeListenersRef.current.move,
        );
        document.removeEventListener("mouseup", resizeListenersRef.current.up);
        resizeListenersRef.current = null;
      }
    };
  }, []);

  const { data: history } = useDownloadHistory();
  const { data: arrConnections } = useArrConnections();

  const { historyByHash, historyByTitle } = useMemo(() => {
    const byHash = new Map<string, DownloadHistoryEntry>();
    const byTitle = new Map<string, DownloadHistoryEntry>();
    if (history) {
      for (const h of history) {
        if (h.infoHash) {
          byHash.set(h.infoHash.toLowerCase(), h);
        }
        if (h.title) {
          byTitle.set(h.title.toLowerCase(), h);
        }
      }
    }
    return { historyByHash: byHash, historyByTitle: byTitle };
  }, [history]);

  const closeContextMenu = useCallback(() => { setContextMenu(null); }, []);

  const toggleColumn = useCallback(
    (key: string) => {
      if (propToggleColumn) {
        propToggleColumn(key);
      } else {
        setInternalVisibleColumns((prev) => {
          const next = new Set(prev);
          if (next.has(key)) {
            if (next.size > 1) next.delete(key);
          } else {
            next.add(key);
          }
          saveVisibleColumns(next);
          return next;
        });
      }
    },
    [propToggleColumn],
  );

  // Build ordered, visible column list using the user's saved column order.
  const colDefMap = useMemo(
    () => new Map(ALL_COLUMNS.map((c) => [c.key, c])),
    [],
  );
  const columns = useMemo(() => {
    const ordered = columnOrder
      .map((k) => colDefMap.get(k))
      .filter(
        (c): c is ColumnDef => c !== undefined && visibleColumns.has(c.key),
      );
    const inOrder = new Set(ordered.map((c) => c.key));
    for (const c of ALL_COLUMNS) {
      if (visibleColumns.has(c.key) && !inOrder.has(c.key)) ordered.push(c);
    }
    return ordered;
  }, [columnOrder, visibleColumns, colDefMap]);

  // --- Column drag-to-reorder ---
  const handleColDragStart = useCallback((key: ColumnKey) => {
    dragColRef.current = key;
  }, []);

  const handleColDragOver = useCallback(
    (e: React.DragEvent, key: ColumnKey) => {
      e.preventDefault();
      dragOverColRef.current = key;
      setDragOverKey(key);
    },
    [],
  );

  const handleColDrop = useCallback(
    (e: React.DragEvent, targetKey: ColumnKey) => {
      e.preventDefault();
      const fromKey = dragColRef.current;
      if (!fromKey || fromKey === targetKey) {
        dragColRef.current = null;
        dragOverColRef.current = null;
        setDragOverKey(null);
        return;
      }

      const visibleKeys = columns.map((c) => c.key);
      const fromIdx = visibleKeys.indexOf(fromKey);
      const toIdx = visibleKeys.indexOf(targetKey);
      if (fromIdx === -1 || toIdx === -1) {
        dragColRef.current = null;
        dragOverColRef.current = null;
        setDragOverKey(null);
        return;
      }

      const newVisibleOrder = [...visibleKeys];
      const [movedKey] = newVisibleOrder.splice(fromIdx, 1);
      newVisibleOrder.splice(toIdx, 0, movedKey);

      setColumnOrder((prev) => {
        const allKeys = ALL_COLUMNS.map((c) => c.key);
        const fullBase = [...new Set([...prev, ...allKeys])];
        const visibleSet = new Set(newVisibleOrder);
        let visibleIdx = 0;
        const next = fullBase.map((key) => {
          if (visibleSet.has(key)) {
            return newVisibleOrder[visibleIdx++];
          }
          return key;
        });
        saveColumnOrder(next);
        return next;
      });

      dragColRef.current = null;
      dragOverColRef.current = null;
      setDragOverKey(null);
    },
    [columns, setColumnOrder],
  );

  const handleColDragEnd = useCallback(() => {
    dragColRef.current = null;
    dragOverColRef.current = null;
    setDragOverKey(null);
  }, []);

  // --- Column resize ---
  const handleResizeMouseDown = useCallback(
    (e: React.MouseEvent, key: string, thEl: HTMLElement) => {
      e.preventDefault();
      e.stopPropagation();

      if (resizeListenersRef.current) {
        document.removeEventListener(
          "mousemove",
          resizeListenersRef.current.move,
        );
        document.removeEventListener("mouseup", resizeListenersRef.current.up);
        resizeListenersRef.current = null;
      }

      const startWidth = thEl.getBoundingClientRect().width;
      resizeStateRef.current = { key, startX: e.clientX, startWidth };

      const onMouseMove = (ev: MouseEvent) => {
        const state = resizeStateRef.current;
        if (!state) return;
        const delta = ev.clientX - state.startX;
        const newWidth = Math.max(
          48,
          state.startWidth + delta,
        );
        setColumnWidths((prev) => ({
          ...prev,
          [state.key]: newWidth,
        }));
      };

      const onMouseUp = () => {
        if (resizeStateRef.current) {
          setColumnWidths((prev) => {
            saveColumnWidths(prev);
            return prev;
          });
          resizeStateRef.current = null;
        }
        document.removeEventListener("mousemove", onMouseMove);
        document.removeEventListener("mouseup", onMouseUp);
        resizeListenersRef.current = null;
      };

      resizeListenersRef.current = { move: onMouseMove, up: onMouseUp };
      document.addEventListener("mousemove", onMouseMove);
      document.addEventListener("mouseup", onMouseUp);
    },
    [setColumnWidths],
  );

  const handleContextMenu = (e: React.MouseEvent, torrent: Torrent | null) => {
    e.preventDefault();
    e.stopPropagation();
    let effectiveSelectedIds = selectedIds;
    if (torrent) {
      if (!selectedIds.has(torrent.id)) {
        effectiveSelectedIds = new Set([torrent.id]);
        if (onSelectAll) {
          onSelectAll([torrent.id]);
        } else {
          useTorrentStore.getState().setSelectedIds(effectiveSelectedIds);
        }
        onSelect?.(torrent);
      }
    }
    const currentTorrents = propTorrents || [];
    const selectedTorrents = currentTorrents.filter((t) =>
      effectiveSelectedIds.has(t.id),
    );
    setContextMenu({
      x: e.clientX,
      y: e.clientY,
      torrent,
      selectedTorrents,
    });
  };

  const handleSort = (key: ColumnKey) => {
    const nextAsc = sortKey === key ? !sortAsc : true;
    if (propOnSortChange) {
      propOnSortChange(key, nextAsc);
    } else {
      setInternalSortState({ sortKey: key, sortAsc: nextAsc });
      saveTableSortPreferences(key, nextAsc);
    }
  };

  const filteredTorrents = useMemo(() => {
    const list = propTorrents || [];
    return filterTorrents(list, {
      filter,
      stateFilter,
      trackerFilter,
      privacyFilter,
      selectedTagIds,
      tagMatchMode,
      tagFilter: selectedTag,
    });
  }, [
    propTorrents,
    filter,
    stateFilter,
    trackerFilter,
    privacyFilter,
    selectedTagIds,
    tagMatchMode,
    selectedTag,
  ]);

  const tagIdsKey = selectedTagIds
    ? Array.from(selectedTagIds).sort((a, b) => a - b).join(",")
    : "";
  const filterSignature = `${filter || ""}|${stateFilter || ""}|${trackerFilter || ""}|${privacyFilter || ""}|${tagIdsKey}|${tagMatchMode}|${selectedTag || ""}|${sortKey || ""}|${sortAsc}`;

  const sortedTorrents = useMemo(() => {
    const isExplicitChange =
      lastSortKeyRef.current !== sortKey ||
      lastSortAscRef.current !== sortAsc ||
      lastFilterKeyRef.current !== filterSignature;

    if (isExplicitChange) {
      lastSortKeyRef.current = sortKey;
      lastSortAscRef.current = sortAsc;
      lastFilterKeyRef.current = filterSignature;
    }

    // Freeze sort order while hovering if sort or filter parameters haven't explicitly changed
    if (isHovered && !isExplicitChange && frozenOrderRef.current.length > 0) {
      const torrentMap = new Map(filteredTorrents.map((t) => [t.id, t]));
      const preserved: Torrent[] = [];
      const seen = new Set<number>();

      for (const id of frozenOrderRef.current) {
        const t = torrentMap.get(id);
        if (t) {
          preserved.push(t);
          seen.add(id);
        }
      }
      for (const t of filteredTorrents) {
        if (!seen.has(t.id)) {
          preserved.push(t);
        }
      }
      return preserved;
    }

    if (!sortKey) {
      frozenOrderRef.current = filteredTorrents.map((t) => t.id);
      return filteredTorrents;
    }

    // Compute sort using current telemetry snapshot without subscribing to telemetry updates
    const currentTelemetry = useTorrentStore.getState().telemetry;
    const sorted = [...filteredTorrents].sort((a, b) => {
      const telA = currentTelemetry[a.id];
      const telB = currentTelemetry[b.id];
      const mergedA = applyTelemetry(a, telA);
      const mergedB = applyTelemetry(b, telB);

      let valA: unknown = (mergedA as unknown as Record<string, unknown>)[sortKey];
      let valB: unknown = (mergedB as unknown as Record<string, unknown>)[sortKey];

      if (sortKey === "#" || sortKey === "queuePosition") {
        valA =
          mergedA.queuePosition && mergedA.queuePosition > 0
            ? mergedA.queuePosition
            : (mergedA.id);
        valB =
          mergedB.queuePosition && mergedB.queuePosition > 0
            ? mergedB.queuePosition
            : (mergedB.id);
      } else if (sortKey === "category") {
        valA = mergedA.category ?? mergedA.label ?? "";
        valB = mergedB.category ?? mergedB.label ?? "";
      } else if (sortKey === "eta") {
        valA =
          mergedA.eta ??
          (mergedA.downloadSpeed > 0
            ? (mergedA.totalSize * (1 - mergedA.progress)) /
              mergedA.downloadSpeed
            : 9999999);
        valB =
          mergedB.eta ??
          (mergedB.downloadSpeed > 0
            ? (mergedB.totalSize * (1 - mergedB.progress)) /
              mergedB.downloadSpeed
            : 9999999);
      }

      if (valA === valB) return 0;
      if (valA === undefined || valA === null) return 1;
      if (valB === undefined || valB === null) return -1;

      if (typeof valA === "string" || typeof valB === "string") {
        const strA = String(valA);
        const strB = String(valB);
        return sortAsc
          ? strA.localeCompare(strB, undefined, {
              numeric: true,
              sensitivity: "base",
            })
          : strB.localeCompare(strA, undefined, {
              numeric: true,
              sensitivity: "base",
            });
      }

      const numA = Number(valA);
      const numB = Number(valB);
      return sortAsc ? numA - numB : numB - numA;
    });

    frozenOrderRef.current = sorted.map((t) => t.id);
    return sorted;
  }, [filteredTorrents, sortKey, sortAsc, isHovered, filterSignature]);

  const allSelected =
    filteredTorrents.length > 0 &&
    filteredTorrents.every((t) => selectedIds.has(t.id));
  const someSelected =
    filteredTorrents.length > 0 &&
    filteredTorrents.some((t) => selectedIds.has(t.id)) &&
    !allSelected;

  const emptyState =
    filteredTorrents.length === 0 ? (
      <div
        style={{
          display: "flex",
          flexDirection: "column",
          alignItems: "center",
          justifyContent: "center",
          flex: 1,
          minHeight: "50vh",
          height: "100%",
          textAlign: "center",
          padding: "2rem",
          background: "transparent",
          border: "none",
          boxShadow: "none",
        }}
      >
        <div
          style={{ fontSize: "3.5rem", marginBottom: "1rem", opacity: 0.85 }}
        >
          📁
        </div>
        <h3
          style={{
            color: "var(--text-primary, #f8f4ed)",
            fontSize: "1.25rem",
            fontWeight: 600,
            marginBottom: "0.5rem",
          }}
        >
          {t("torrents.empty.noTorrents")}
        </h3>
        <p
          style={{
            color: "var(--text-secondary, #c7c5d3)",
            fontSize: "0.9rem",
            maxWidth: "400px",
            margin: 0,
          }}
        >
          {t("torrents.empty.noTorrentsDesc")}
        </p>
      </div>
    ) : null;

  const tableContainerRef = useRef<HTMLDivElement>(null);
  const lastClickedIndexRef = useRef<number | null>(null);
  const selectionAnchorIndexRef = useRef<number | null>(null);

  const rowVirtualizer = useVirtualizer({
    count: sortedTorrents.length,
    getScrollElement: () => tableContainerRef.current,
    estimateSize: () => 44,
    overscan: 10,
    measureElement: (element) => element?.getBoundingClientRect().height,
  });

  const handleRowClick = useCallback(
    (torrent: Torrent, index: number, e: React.MouseEvent) => {
      if (e.shiftKey) {
        e.preventDefault();
      }
      const result = computeTorrentListClickSelection({
        torrentIds: sortedTorrents.map((row) => row.id),
        clickedIndex: index,
        selectedIds,
        anchorIndex:
          selectionAnchorIndexRef.current ?? lastClickedIndexRef.current,
        shiftKey: e.shiftKey,
        ctrlKey: e.ctrlKey,
        metaKey: e.metaKey,
      });
      selectionAnchorIndexRef.current = result.anchorIndex;
      lastClickedIndexRef.current = index;
      if (onSelectAll) {
        onSelectAll(result.selectedIds);
      } else {
        useTorrentStore.getState().setSelectedIds(new Set(result.selectedIds));
      }
      onSelect?.(torrent);
    },
    [sortedTorrents, selectedIds, onSelectAll, onSelect],
  );

  useEffect(() => {
    const handleTableKeyDown = (e: KeyboardEvent) => {
      const isModalOpen = !!document.querySelector(
        'dialog[open], [role="dialog"], [aria-modal="true"], .modal-overlay, .modal-backdrop',
      );
      if (isModalOpen) return;

      const target = e.target as HTMLElement | null;
      const activeEl =
        typeof document !== "undefined"
          ? (document.activeElement as HTMLElement | null)
          : null;
      if (
        target?.closest?.(
          '.detail-panel, .quick-settings-drawer, [data-panel], [role="dialog"]',
        ) ||
        activeEl?.closest?.(
          '.detail-panel, .quick-settings-drawer, [data-panel], [role="dialog"]',
        )
      ) {
        return;
      }

      const tagName = target?.tagName?.toLowerCase();
      const isInput =
        tagName === "input" ||
        tagName === "textarea" ||
        tagName === "select" ||
        target?.isContentEditable;
      if (isInput) return;

      // Ctrl+A / Cmd+A: Select all filtered torrents
      if (
        (e.ctrlKey || e.metaKey) &&
        !e.shiftKey &&
        (e.key === "a" || e.key === "A")
      ) {
        e.preventDefault();
        const allFilteredIds = filteredTorrents.map((t) => t.id);
        if (onSelectAll) {
          onSelectAll(allFilteredIds);
        } else {
          useTorrentStore.getState().selectAllIds(allFilteredIds);
        }
        return;
      }

      // Ctrl+Shift+I / Cmd+Shift+I: Invert selection
      if (
        (e.ctrlKey || e.metaKey) &&
        e.shiftKey &&
        (e.key === "i" || e.key === "I")
      ) {
        e.preventDefault();
        const allIds = sortedTorrents.map((t) => t.id);
        const inverted = allIds.filter((id) => !selectedIds.has(id));
        if (onSelectAll) {
          onSelectAll(inverted);
        } else {
          useTorrentStore.getState().setSelectedIds(new Set(inverted));
        }
        return;
      }

      // Home / End: Jump to first / last row
      if (e.key === "Home" || e.key === "End") {
        if (sortedTorrents.length === 0) return;
        e.preventDefault();
        const targetIdx = e.key === "Home" ? 0 : sortedTorrents.length - 1;
        const targetTorrent = sortedTorrents[targetIdx];
        if (!targetTorrent) return;

        if (e.shiftKey) {
          const currentIdx = selectedId
            ? sortedTorrents.findIndex((t) => t.id === selectedId)
            : 0;
          const anchor =
            selectionAnchorIndexRef.current ??
            (currentIdx >= 0 ? currentIdx : 0);
          selectionAnchorIndexRef.current = anchor;
          const start = Math.min(anchor, targetIdx);
          const end = Math.max(anchor, targetIdx);
          const range = sortedTorrents.slice(start, end + 1).map((t) => t.id);
          if (onSelectAll) {
            onSelectAll(range);
          } else {
            useTorrentStore.getState().setSelectedIds(new Set(range));
          }
        } else {
          selectionAnchorIndexRef.current = targetIdx;
          if (onSelectAll) {
            onSelectAll([targetTorrent.id]);
          } else {
            useTorrentStore
              .getState()
              .setSelectedIds(new Set([targetTorrent.id]));
          }
        }
        lastClickedIndexRef.current = targetIdx;
        const telTorrent = applyTelemetry(
          targetTorrent,
          useTorrentStore.getState().telemetry[targetTorrent.id],
        );
        onSelect?.(telTorrent);
        rowVirtualizer.scrollToIndex(targetIdx, { align: "auto" });
        return;
      }

      // Enter: open/focus detail panel
      if (e.key === "Enter") {
        const currentIdx = selectedId
          ? sortedTorrents.findIndex((t) => t.id === selectedId)
          : sortedTorrents.length > 0
            ? 0
            : -1;
        if (currentIdx >= 0) {
          e.preventDefault();
          const targetTorrent = sortedTorrents[currentIdx];
          const telTorrent = applyTelemetry(
            targetTorrent,
            useTorrentStore.getState().telemetry[targetTorrent.id],
          );
          onSelect?.(telTorrent);
          setTimeout(() => {
            const panel = document.querySelector<HTMLElement>(
              ".detail-panel, .detail-panel-tab.active, .detail-panel button",
            );
            panel?.focus();
          }, 50);
        }
        return;
      }

      // Queue Controls: Ctrl+Up / Ctrl+Down (up/down), Ctrl+Shift+Up / Ctrl+Shift+Down (top/bottom)
      if (
        (e.ctrlKey || e.metaKey) &&
        (e.key === "ArrowUp" || e.key === "ArrowDown")
      ) {
        e.preventDefault();
        const targetIds =
          selectedIds.size > 0
            ? Array.from(selectedIds)
            : selectedId
              ? [selectedId]
              : [];
        if (targetIds.length === 0) return;

        const position: "top" | "up" | "down" | "bottom" =
          e.key === "ArrowUp"
            ? e.shiftKey
              ? "top"
              : "up"
            : e.shiftKey
              ? "bottom"
              : "down";

        const targetSet = new Set(targetIds);
        const ordered = (propTorrents || [])
          .filter((t) => targetSet.has(t.id))
          .map((t) => t.id);
        const idsToMove = ordered.length > 0 ? ordered : targetIds;

        moveTorrentQueueBatch.mutate({ ids: idsToMove, position });
        return;
      }

      // Quick Action: Ctrl+R / F5 to force recheck selected torrent(s)
      if (
        ((e.ctrlKey || e.metaKey) && (e.key === "r" || e.key === "R")) ||
        e.key === "F5"
      ) {
        const targetIds =
          selectedIds.size > 0
            ? Array.from(selectedIds)
            : selectedId
              ? [selectedId]
              : [];
        if (targetIds.length > 0) {
          e.preventDefault();
          targetIds.forEach((id) => { recheckTorrent.mutate(id); });
          return;
        }
      }

      // Quick Action: F6 to announce / update tracker
      if (e.key === "F6") {
        const targetIds =
          selectedIds.size > 0
            ? Array.from(selectedIds)
            : selectedId
              ? [selectedId]
              : [];
        if (targetIds.length > 0) {
          e.preventDefault();
          announceMany(targetIds);
          return;
        }
      }

      // Up / Down arrow navigation (with true range selection when Shift is held)
      if (e.key === "ArrowUp" || e.key === "ArrowDown") {
        if (sortedTorrents.length === 0) return;
        e.preventDefault();
        const currentIdx = selectedId
          ? sortedTorrents.findIndex((t) => t.id === selectedId)
          : -1;
        let nextIdx: number;
        if (e.key === "ArrowUp") {
          nextIdx = currentIdx <= 0 ? 0 : currentIdx - 1;
        } else {
          nextIdx =
            currentIdx < 0
              ? 0
              : Math.min(sortedTorrents.length - 1, currentIdx + 1);
        }
        const nextTorrent = sortedTorrents[nextIdx];
        if (!nextTorrent) return;

        if (e.shiftKey) {
          if (selectionAnchorIndexRef.current === null) {
            selectionAnchorIndexRef.current = currentIdx >= 0 ? currentIdx : 0;
          }
          const anchor = selectionAnchorIndexRef.current;
          const start = Math.min(anchor, nextIdx);
          const end = Math.max(anchor, nextIdx);
          const range = sortedTorrents.slice(start, end + 1).map((t) => t.id);
          if (onSelectAll) {
            onSelectAll(range);
          } else {
            useTorrentStore.getState().setSelectedIds(new Set(range));
          }
        } else {
          selectionAnchorIndexRef.current = nextIdx;
          if (selectedIds.size > 1) {
            if (onSelectAll) {
              onSelectAll([nextTorrent.id]);
            } else {
              useTorrentStore
                .getState()
                .setSelectedIds(new Set([nextTorrent.id]));
            }
          }
        }

        lastClickedIndexRef.current = nextIdx;
        const telTorrent = applyTelemetry(
          nextTorrent,
          useTorrentStore.getState().telemetry[nextTorrent.id],
        );
        onSelect?.(telTorrent);
        rowVirtualizer.scrollToIndex(nextIdx, { align: "auto" });
        return;
      }

      // Space / 'p' / 'P' to pause/resume
      if (e.key === " " || e.key === "p" || e.key === "P") {
        e.preventDefault();
        const targetIds =
          selectedIds.size > 0
            ? Array.from(selectedIds)
            : selectedId
              ? [selectedId]
              : [];
        if (targetIds.length === 0) return;

        const targetTorrents = sortedTorrents.filter((t) =>
          targetIds.includes(t.id),
        );
        const anyActive = targetTorrents.some((t) => {
          const st = (
            useTorrentStore.getState().telemetry[t.id]?.status ??
            t.status ??
            ""
          ).toLowerCase();
          return (
            st === "downloading" ||
            st === "seeding" ||
            st === "active" ||
            st === "checking"
          );
        });

        if (anyActive) {
          targetIds.forEach((id) => { if (onPause) { onPause(id); } else { stopSeeding.mutate(id); } },
          );
        } else {
          targetIds.forEach((id) => { if (onResume) { onResume(id); } else { startSeeding.mutate(id); } },
          );
        }
        return;
      }

      if (
        e.key === "Delete" ||
        (e.key === "Backspace" && (e.metaKey || e.ctrlKey))
      ) {
        const targetIds =
          selectedIds.size > 0
            ? Array.from(selectedIds)
            : selectedId
              ? [selectedId]
              : [];
        if (targetIds.length === 0) return;
        e.preventDefault();
        onDelete?.({ id: targetIds[0], ids: targetIds });
        return;
      }
    };

    window.addEventListener("keydown", handleTableKeyDown);
    return () => { window.removeEventListener("keydown", handleTableKeyDown); };
  }, [
    propTorrents,
    filteredTorrents,
    sortedTorrents,
    selectedId,
    selectedIds,
    onSelectAll,
    onSelect,
    onPause,
    onResume,
    onDelete,
    rowVirtualizer,
    startSeeding,
    stopSeeding,
    moveTorrentQueue,
    moveTorrentQueueBatch,
    recheckTorrent,
    announceOne,
    announceMany,
  ]);

  const virtualRows = rowVirtualizer.getVirtualItems();
  const totalHeight = rowVirtualizer.getTotalSize();
  const paddingTop = virtualRows.length > 0 ? virtualRows[0].start : 0;
  const paddingBottom =
    virtualRows.length > 0
      ? totalHeight - virtualRows[virtualRows.length - 1].end
      : 0;
  const totalCols = columns.length + (onToggleSelect ? 1 : 0);

  if (emptyState) {
    return emptyState;
  }

  return (
    <div
      className="torrent-table-wrapper"
      style={{
        display: "flex",
        flexDirection: "column",
        height: "100%",
        minHeight: 0,
        position: "relative",
      }}
      onMouseEnter={() => { setIsHovered(true); }}
      onMouseLeave={() => { setIsHovered(false); }}
      onContextMenu={(e) => { handleContextMenu(e, null); }}
    >
      {/* Table Action Controls / Column Customizer Trigger */}
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          padding: "0.4rem 0.75rem",
          gap: "0.5rem",
          backgroundColor: "var(--bg-secondary, #171b35)",
          borderBottom: "1px solid var(--border-light)",
          fontSize: "0.8rem",
        }}
      >
        <div
          style={{
            fontWeight: 600,
            fontSize: "0.85rem",
            color: "var(--text-primary)",
            display: "flex",
            alignItems: "center",
            gap: "0.5rem",
          }}
        >
          <span>
            {t("nav.torrents")} ({propTorrents?.length ?? sortedTorrents.length}
            )
          </span>
          {propTorrents && sortedTorrents.length !== propTorrents.length && (
            <span style={{ fontSize: "0.8em", opacity: 0.75, fontWeight: 400 }}>
              ({sortedTorrents.length} shown)
            </span>
          )}
        </div>
      </div>

      {/* Main Table */}
      <div
        ref={tableContainerRef}
        style={{ flex: "1 1 auto", minHeight: 0, overflow: "auto" }}
      >
        <table
          className="torrent-table"
          style={{ width: "100%", borderCollapse: "collapse" }}
        >
          <thead>
            <tr
              style={{
                position: "sticky",
                top: 0,
                backgroundColor: "var(--bg-primary, #10111a)",
                zIndex: 2,
                borderBottom: "1px solid var(--border-light)",
              }}
            >
              {onToggleSelect && onSelectAll && (
                <th
                  className="torrent-table-th"
                  style={{ width: 36, textAlign: "center" }}
                >
                  <input
                    type="checkbox"
                    className="torrent-checkbox"
                    checked={allSelected}
                    ref={(el) => {
                      if (el) el.indeterminate = someSelected;
                    }}
                    aria-label={t(
                      "torrents.table.selectAll",
                      "Select all torrents",
                    )}
                    onChange={() => {
                      if (allSelected) {
                        const filteredIdSet = new Set(
                          filteredTorrents.map((tor) => tor.id),
                        );
                        onSelectAll(
                          [...selectedIds].filter(
                            (id) => !filteredIdSet.has(id),
                          ),
                        );
                      } else {
                        const next = new Set(selectedIds);
                        filteredTorrents.forEach((tor) => next.add(tor.id));
                        onSelectAll(Array.from(next));
                      }
                    }}
                  />
                </th>
              )}

              {columns.map((c) => (
                <th
                  key={c.key}
                  className="torrent-table-th"
                  draggable
                  onDragStart={() => { handleColDragStart(c.key); }}
                  onDragOver={(e) => { handleColDragOver(e, c.key); }}
                  onDrop={(e) => { handleColDrop(e, c.key); }}
                  onDragEnd={handleColDragEnd}
                  role={c.sortable ? "button" : undefined}
                  tabIndex={c.sortable ? 0 : undefined}
                  onClick={() => { if (c.sortable) handleSort(c.key); }}
                  onKeyDown={
                    c.sortable
                      ? (e) => {
                          if (e.key === "Enter" || e.key === " ") {
                            e.preventDefault();
                            handleSort(c.key);
                          }
                        }
                      : undefined
                  }
                  style={{
                    cursor: c.sortable ? "pointer" : "default",
                    userSelect: "none",
                    whiteSpace: "nowrap",
                    padding: "0.6rem 0.5rem 0.6rem 0.75rem",
                    fontSize: "0.78rem",
                    position: "relative",
                    width: columnWidths[c.key]
                      ? `${columnWidths[c.key]}px`
                      : undefined,
                    minWidth: columnWidths[c.key]
                      ? `${columnWidths[c.key]}px`
                      : undefined,
                    maxWidth: columnWidths[c.key]
                      ? `${columnWidths[c.key]}px`
                      : undefined,
                    color:
                      sortKey === c.key
                        ? "var(--accent, #ffd166)"
                        : "var(--text-secondary, #c7c5d3)",
                    backgroundColor:
                      dragOverKey === c.key
                        ? "rgba(255, 209, 102, 0.12)"
                        : undefined,
                    borderLeft:
                      dragOverKey === c.key
                        ? "2px solid var(--accent, #ffd166)"
                        : "2px solid transparent",
                    transition: "background-color 0.1s, border-color 0.1s",
                  }}
                >
                  <div
                    style={{
                      display: "flex",
                      alignItems: "center",
                      gap: "4px",
                      overflow: "hidden",
                    }}
                  >
                    {/* Drag gripper */}
                    <span
                      title={t("torrents.table.dragToReorder")}
                      style={{
                        cursor: "grab",
                        opacity: 0.35,
                        fontSize: "0.7rem",
                        flexShrink: 0,
                        lineHeight: 1,
                      }}
                    >
                      ⠿
                    </span>
                    <span
                      style={{ overflow: "hidden", textOverflow: "ellipsis" }}
                    >
                      {getColumnLabel(c.key, t)}
                    </span>
                    {sortKey === c.key && (
                      <span style={{ flexShrink: 0 }}>
                        {sortAsc ? "▲" : "▼"}
                      </span>
                    )}
                  </div>

                  {/* Resize handle — right edge */}
                  <div
                    role="button"
                    tabIndex={0}
                    aria-label={t("torrents.table.dragToResize")}
                    onMouseDown={(e) => {
                      const th = e.currentTarget.parentElement as HTMLElement;
                      handleResizeMouseDown(e, c.key, th);
                    }}
                    onClick={(e) => { e.stopPropagation(); }}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.stopPropagation();
                      }
                    }}
                    title={t("torrents.table.dragToResize")}
                    style={{
                      position: "absolute",
                      top: 0,
                      right: 0,
                      width: "5px",
                      height: "100%",
                      cursor: "col-resize",
                      zIndex: 1,
                      userSelect: "none",
                    }}
                  />
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {paddingTop > 0 && (
              <tr>
                <td
                  colSpan={totalCols}
                  style={{ height: `${paddingTop}px`, padding: 0, border: 0 }}
                />
              </tr>
            )}
            {virtualRows.map((virtualRow) => {
              const tor = sortedTorrents[virtualRow.index];
              return (
                <TorrentTableRow
                  key={tor.id}
                  torrent={tor}
                  index={virtualRow.index}
                  virtualRow={virtualRow}
                  columns={columns}
                  isSelected={tor.id === selectedId}
                  isChecked={selectedIds.has(tor.id)}
                  onSelect={onSelect}
                  onRowClick={handleRowClick}
                  onToggleSelect={onToggleSelect}
                  onContextMenu={handleContextMenu}
                  historyByHash={historyByHash}
                  historyByTitle={historyByTitle}
                  arrConnections={arrConnections}
                  measureElement={rowVirtualizer.measureElement}
                />
              );
            })}
            {paddingBottom > 0 && (
              <tr>
                <td
                  colSpan={totalCols}
                  style={{
                    height: `${paddingBottom}px`,
                    padding: 0,
                    border: 0,
                  }}
                />
              </tr>
            )}
          </tbody>
        </table>
      </div>

      {/* Right-Click Context Menu */}
      {contextMenu && (
        <TorrentContextMenu
          x={contextMenu.x}
          y={contextMenu.y}
          torrent={contextMenu.torrent}
          selectedTorrents={contextMenu.selectedTorrents}
          visibleColumns={visibleColumns}
          allColumns={ALL_COLUMNS}
          onClose={closeContextMenu}
          onToggleColumn={toggleColumn}
          onStart={(id) => { if (onResume) { onResume(id); } else { startSeeding.mutate(id); } }}
          onStop={(id) => { if (onPause) { onPause(id); } else { stopSeeding.mutate(id); } }}
          onUpdate={(tor) => { updateTorrent.mutate(tor); }}
          onAnnounce={announceOne}
          onRecheck={(id) => { recheckTorrent.mutate(id); }}
          onDelete={(payload) => { if (onDelete) { onDelete(payload); } else { deleteTorrent.mutate(payload); } }
          }
          onMoveQueue={(payload) => { moveTorrentQueue.mutate(payload); }}
          onBatchStart={(ids) => { ids.forEach((id) => { if (onResume) { onResume(id); } else { startSeeding.mutate(id); } },
            ); }
          }
          onBatchStop={(ids) => { ids.forEach((id) => { if (onPause) { onPause(id); } else { stopSeeding.mutate(id); } },
            ); }
          }
          onBatchAnnounce={announceMany}
          onBatchRecheck={(ids) => { ids.forEach((id) => { recheckTorrent.mutate(id); }); }
          }
          onBatchDelete={(payload) => {
            if (onDelete && payload.ids.length > 0) {
              onDelete({
                id: payload.ids[0],
                deleteFiles: payload.deleteFiles,
                ids: payload.ids,
              });
            } else {
              payload.ids.forEach((id) => { deleteTorrent.mutate({ id, deleteFiles: payload.deleteFiles }); },
              );
            }
          }}
          onBatchUpdate={(torrents) => { torrents.forEach((tor) => { updateTorrent.mutate(tor); }); }
          }
          onBatchMoveQueue={(payload) => { moveTorrentQueueBatch.mutate({
              ids: payload.ids,
              position: payload.position,
            }); }
          }
          onSearchIndexers={onSearchIndexers}
          onNavigateTab={onNavigateTab}
        />
      )}
    </div>
  );
};

export default TorrentTable;
