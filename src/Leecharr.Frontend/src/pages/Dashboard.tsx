import React, { useState, useEffect, useRef, useMemo } from "react";
import { Torrent, SpeedLimits } from "../api/types";
import {
  useArrConnections,
  useIndexers,
  useSchedulerConfig,
  useActiveSpeedLimits,
  useSeedingStats,
} from "../api/hooks";
import { useAggregatedTorrentMetrics } from "../stores/useTorrentStore";
import { extractTrackerDomain } from "../utils/formatters";
import { calculateAchievements } from "../utils/milestones";
import { useTranslation } from "../i18n";
import HealthAlerts from "../components/HealthAlerts";
import { ownValue } from "../utils/recordUtils";

interface DashboardProps {
  torrents: Torrent[];
  onNavigateTorrents: () => void;
  onNavigateSettings?: (section: string) => void;
}

export function calculateCompletedLibrarySize(
  torrents: Torrent[] = [],
): number {
  return (torrents || [])
    .filter(
      (t) =>
        t.status.toLowerCase() === "seeding" ||
        t.status.toLowerCase() === "completed" ||
        Boolean(t.dateCompleted) ||
        (t.progress) >= 1,
    )
    .reduce((acc, t) => acc + (t.totalSize || 0), 0);
}

export function calculateTotalLibrarySize(torrents: Torrent[] = []): number {
  const completedBytes = calculateCompletedLibrarySize(torrents);
  if (completedBytes > 0) return completedBytes;
  return (torrents || []).reduce((acc, t) => acc + (t.totalSize || 0), 0);
}

export function getActiveSpeedScheduleMode(
  activeLimits?: Partial<SpeedLimits> | null,
  schedulerEnabled?: boolean,
  t: (key: string, defaultValue?: string) => string = (_k, def) => def ?? _k,
): string {
  if (activeLimits?.isPaused) {
    return t("dashboard.paused", "Paused");
  }
  if (activeLimits?.isThrottled) {
    return t("dashboard.modeThrottled", "Mode Throttled");
  }
  if (schedulerEnabled) {
    return t("dashboard.modeScheduled", "Mode Scheduled");
  }
  return t("dashboard.modeNormal", "Mode Normal");
}

export function formatSpeedScheduleLimit(
  isPaused: boolean | undefined,
  limitKbps: number | undefined | null,
  t: (key: string, defaultValue?: string) => string = (_k, def) => def ?? _k,
): string {
  if (isPaused) {
    return t("dashboard.paused", "Paused");
  }
  if (limitKbps && limitKbps > 0) {
    return `${limitKbps} KB/s`;
  }
  return t("dashboard.unlimited", "Unlimited");
}

export const Dashboard: React.FC<DashboardProps> = ({
  torrents,
  onNavigateTorrents,
  onNavigateSettings,
}) => {
  const { t } = useTranslation();
  const [speedHistory, setSpeedHistory] = useState<
    { dl: number; ul: number; time: number }[]
  >([]);

  const { data: arrConnections } = useArrConnections();
  const { data: indexers } = useIndexers();
  const { data: schedulerConfig } = useSchedulerConfig();
  const { data: activeLimits } = useActiveSpeedLimits();
  const { data: seedingStats } = useSeedingStats();

  const achievements = calculateAchievements(torrents, seedingStats);
  const totalLibrarySize = calculateTotalLibrarySize(torrents);

  const {
    totalDlSpeed,
    totalUlSpeed,
    downloadingCount,
    seedingCount,
    pausedCount,
    avgRatio,
    totalDownloaded,
  } = useAggregatedTorrentMetrics(torrents, seedingStats);

  const [timeframe, setTimeframe] = useState<
    "60s" | "5m" | "15m" | "1h" | "24h"
  >("60s");

  const speedsRef = useRef({ dl: totalDlSpeed, ul: totalUlSpeed });
  speedsRef.current = { dl: totalDlSpeed, ul: totalUlSpeed };

  // Track live speed history for graph (retaining up to 24h of history)
  useEffect(() => {
    const interval = setInterval(() => {
      const now = Date.now();
      setSpeedHistory((prev) => {
        const next = [
          ...prev,
          {
            dl: speedsRef.current.dl,
            ul: speedsRef.current.ul,
            time: now,
          },
        ];
        const cutoff = now - 24 * 60 * 60 * 1000;
        return next.filter((p) => p.time >= cutoff);
      });
    }, 1500);
    return () => { clearInterval(interval); };
  }, []);

  const formatSize = (bytes: number) => {
    if (!bytes) return "0 B";
    const tb = bytes / (1024 * 1024 * 1024 * 1024);
    if (tb >= 1) return `${tb.toFixed(1)} TB`;
    const gb = bytes / (1024 * 1024 * 1024);
    if (gb >= 1) return `${gb.toFixed(1)} GB`;
    return `${(bytes / (1024 * 1024)).toFixed(0)} MB`;
  };

  const formatSpeed = (bytesPerSec: number) => {
    if (!bytesPerSec) return "0 B/s";
    const mb = bytesPerSec / (1024 * 1024);
    if (mb >= 1) return `${mb.toFixed(1)} MB/s`;
    return `${(bytesPerSec / 1024).toFixed(0)} KB/s`;
  };

  const timeframeDurationMs = useMemo(() => {
    switch (timeframe) {
      case "5m":
        return 5 * 60 * 1000;
      case "15m":
        return 15 * 60 * 1000;
      case "1h":
        return 60 * 60 * 1000;
      case "24h":
        return 24 * 60 * 60 * 1000;
      case "60s":
      default:
        return 60 * 1000;
    }
  }, [timeframe]);

  const filteredHistory = useMemo(() => {
    const now = Date.now();
    const startTime = now - timeframeDurationMs;
    const points = speedHistory.filter((h) => h.time >= startTime);
    if (points.length >= 2) return points;
    return speedHistory.slice(-40);
  }, [speedHistory, timeframeDurationMs]);

  // Generate SVG path for speed chart with dynamic scaling (no 1MB baseline clamp)
  const maxRecordedSpeed = Math.max(
    0,
    ...filteredHistory.map((h) => Math.max(h.dl, h.ul)),
  );
  const maxSpeed = maxRecordedSpeed > 0 ? maxRecordedSpeed * 1.15 : 1024;
  const chartWidth = 900;
  const chartHeight = 120;

  const getSvgPoints = (key: "dl" | "ul") => {
    if (filteredHistory.length < 2) return "";
    return filteredHistory
      .map((h, i) => {
        const x = (i / (filteredHistory.length - 1)) * chartWidth;
        const y =
          chartHeight -
          ((ownValue(h, key) ?? 0) / maxSpeed) * (chartHeight - 20) -
          10;
        return `${i === 0 ? "M" : "L"} ${x} ${y}`;
      })
      .join(" ");
  };

  // Check connection status for each Arr service
  const getArrStatus = (serviceName: string) => {
    const list = arrConnections || [];
    const conn = list.find((c) => {
      const nameMatch = c.name
        .toLowerCase()
        .includes(serviceName.toLowerCase());
      const typeMatch =
        c.arrType.toLowerCase().includes(serviceName.toLowerCase()) ||
        c.implementation.toLowerCase().includes(serviceName.toLowerCase());
      return nameMatch || typeMatch;
    });

    if (!conn) {
      // Check Prowlarr in indexers list as well
      if (serviceName.toLowerCase() === "prowlarr") {
        const prowlarrIndexer = (indexers || []).find(
          (i) =>
            i.name.toLowerCase().includes("prowlarr") ||
            i.indexerType.toLowerCase().includes("prowlarr"),
        );
        if (prowlarrIndexer) {
          return prowlarrIndexer.enable
            ? {
                label: t("dashboard.statusConnected"),
                color: "var(--success, #22c55e)",
              }
            : {
                label: t("dashboard.statusDisabled"),
                color: "var(--warning, #eab308)",
              };
        }
      }
      return {
        label: t("dashboard.statusNotConfigured"),
        color: "var(--text-muted, #7e8092)",
      };
    }

    if (!conn.enable) {
      return {
        label: t("dashboard.statusDisabled"),
        color: "var(--warning, #eab308)",
      };
    }

    return {
      label: t("dashboard.statusConnected"),
      color: "var(--success, #22c55e)",
    };
  };

  const ecosystemItems = [
    { name: "Sonarr", icon: "📺", status: getArrStatus("Sonarr") },
    { name: "Radarr", icon: "🎬", status: getArrStatus("Radarr") },
    { name: "Lidarr", icon: "🎵", status: getArrStatus("Lidarr") },
    { name: "Prowlarr", icon: "🔍", status: getArrStatus("Prowlarr") },
    {
      name: "qBittorrent API",
      icon: "🔌",
      status: {
        label: t("dashboard.portApiV2"),
        color: "var(--success, #22c55e)",
      },
    },
    {
      name: "Deluge RPC",
      icon: "⚡",
      status: {
        label: t("dashboard.portJson"),
        color: "var(--success, #22c55e)",
      },
    },
    {
      name: "Transmission RPC",
      icon: "🧲",
      status: {
        label: t("dashboard.portTransmissionRpc"),
        color: "var(--success, #22c55e)",
      },
    },
  ];

  // Dynamic active indexers and trackers
  const activeIndexers = (indexers || []).filter((i) => i.enable);
  const activeTrackerDomains = Array.from(
    new Set(
      torrents
        .map((t) => extractTrackerDomain(t.trackerUrl))
        .filter((d) => d && d !== "Unknown"),
    ),
  ).slice(0, 3);

  return (
    <div
      className="dashboard-page"
      style={{ display: "flex", flexDirection: "column", gap: "1.25rem" }}
    >
      {/* Header Banner */}
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          marginBottom: "0.25rem",
          flexWrap: "wrap",
          gap: "1rem",
        }}
      >
        <div>
          <h1
            style={{
              fontSize: "1.75rem",
              fontWeight: 700,
              margin: 0,
              display: "flex",
              alignItems: "center",
              gap: "0.5rem",
            }}
          >
            <span>⚡</span> {t("dashboard.title", "Dashboard")}
          </h1>
          <p
            style={{
              color: "var(--text-muted, #888)",
              margin: "0.25rem 0 0 0",
              fontSize: "0.9rem",
            }}
          >
            {t(
              "dashboard.subtitle",
              "Real-time overview of torrent engine, network throughput, and storage telemetry",
            )}
          </p>
        </div>

        <div style={{ display: "flex", gap: "0.75rem", alignItems: "center" }}>
          <button
            className="btn btn-secondary"
            onClick={onNavigateTorrents}
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: "0.35rem",
            }}
          >
            <span>📥</span> {t("nav.torrents")} ({torrents.length})
          </button>
        </div>
      </div>

      {/* Setup & System Health Guidance Alerts */}
      <HealthAlerts />

      {/* Hero Achievement / Status Banner */}
      <div
        className="card"
        style={{
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          padding: "1rem 1.5rem",
          backgroundColor: "rgba(255, 209, 102, 0.05)",
          border: "1px solid rgba(255, 209, 102, 0.2)",
          borderRadius: "8px",
        }}
      >
        <div style={{ display: "flex", alignItems: "center", gap: "1rem" }}>
          <div style={{ fontSize: "2rem" }}>🏆</div>
          <div>
            <div
              style={{
                fontWeight: 700,
                color: "var(--accent, #ffd166)",
                fontSize: "1rem",
              }}
            >
              {t("dashboard.levelTitle", {
                level: achievements.overallLevel,
                rankTitle: achievements.rankTitle,
              })}{" "}
              <span
                style={{
                  color: "var(--text-muted, #7e8092)",
                  fontSize: "0.8rem",
                  fontWeight: 500,
                }}
              >
                {t("dashboard.badgesCount", {
                  unlockedCount: achievements.unlockedCount,
                  totalCount: achievements.totalCount,
                })}
              </span>
            </div>
            <div
              style={{
                color: "var(--text-secondary, #c7c5d3)",
                fontSize: "0.85rem",
                marginTop: "2px",
              }}
            >
              {t("dashboard.swarmGuardians", {
                count: achievements.totalSwarmGuardians.length,
                plural:
                  achievements.totalSwarmGuardians.length === 1 ? "" : "s",
              })}
            </div>
          </div>
        </div>
        <button
          className="btn btn-small"
          onClick={onNavigateTorrents}
          style={{
            backgroundColor: "rgba(255, 209, 102, 0.1)",
            color: "var(--accent, #ffd166)",
            border: "1px solid var(--accent, #ffd166)",
            fontWeight: 600,
          }}
        >
          {t("dashboard.queueAndTorrents")}
        </button>
      </div>

      {/* 4 Stat Metric Cards */}
      <div
        style={{
          display: "grid",
          gridTemplateColumns: "repeat(4, 1fr)",
          gap: "1.25rem",
        }}
      >
        <div
          className="card"
          style={{
            padding: "1.25rem",
            textAlign: "center",
            borderRadius: "8px",
          }}
        >
          <div
            style={{
              fontSize: "2rem",
              fontWeight: 700,
              color: "var(--text-primary, #f8f4ed)",
            }}
          >
            {torrents.length}
          </div>
          <div
            style={{
              fontSize: "0.75rem",
              fontWeight: 600,
              color: "var(--text-muted, #7e8092)",
              textTransform: "uppercase",
              letterSpacing: "0.5px",
              marginTop: "4px",
            }}
          >
            {t("dashboard.activeTorrents")}
          </div>
        </div>

        <div
          className="card"
          style={{
            padding: "1.25rem",
            textAlign: "center",
            borderRadius: "8px",
          }}
        >
          <div
            style={{
              fontSize: "2rem",
              fontWeight: 700,
              color: "var(--accent, #ffd166)",
            }}
          >
            {formatSize(totalDownloaded)}
          </div>
          <div
            style={{
              fontSize: "0.75rem",
              fontWeight: 600,
              color: "var(--text-muted, #7e8092)",
              textTransform: "uppercase",
              letterSpacing: "0.5px",
              marginTop: "4px",
            }}
          >
            {t("dashboard.totalDownloaded")}
          </div>
        </div>

        <div
          className="card"
          style={{
            padding: "1.25rem",
            textAlign: "center",
            borderRadius: "8px",
          }}
        >
          <div
            style={{
              fontSize: "2rem",
              fontWeight: 700,
              color: "var(--text-primary, #f8f4ed)",
            }}
          >
            {avgRatio.toFixed(2)}
          </div>
          <div
            style={{
              fontSize: "0.75rem",
              fontWeight: 600,
              color: "var(--text-muted, #7e8092)",
              textTransform: "uppercase",
              letterSpacing: "0.5px",
              marginTop: "4px",
            }}
          >
            {t("dashboard.averageRatio")}
          </div>
        </div>

        <div
          className="card"
          style={{
            padding: "1.25rem",
            textAlign: "center",
            borderRadius: "8px",
          }}
        >
          <div
            style={{
              fontSize: "2rem",
              fontWeight: 700,
              color: "var(--success, #22c55e)",
            }}
          >
            {formatSize(totalLibrarySize)}
          </div>
          <div
            style={{
              fontSize: "0.75rem",
              fontWeight: 600,
              color: "var(--text-muted, #7e8092)",
              textTransform: "uppercase",
              letterSpacing: "0.5px",
              marginTop: "4px",
            }}
          >
            {t("dashboard.totalLibrarySize")}
          </div>
        </div>
      </div>

      {/* Connected Servarr Ecosystem */}
      <div
        className="card"
        style={{ padding: "1rem 1.25rem", borderRadius: "8px" }}
      >
        <div
          style={{
            display: "flex",
            justifyContent: "space-between",
            alignItems: "center",
            marginBottom: "0.75rem",
          }}
        >
          <span
            style={{
              fontSize: "0.9rem",
              fontWeight: 600,
              color: "var(--text-primary, #f8f4ed)",
            }}
          >
            {t("dashboard.connectedEcosystem")}
          </span>
          <span
            role="button"
            tabIndex={0}
            style={{
              fontSize: "0.8rem",
              color: "var(--accent, #ffd166)",
              cursor: "pointer",
            }}
            onClick={() => {
              onNavigateSettings?.("connections");
            }}
            onKeyDown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.preventDefault();
                onNavigateSettings?.("connections");
              }
            }}
          >
            {t("dashboard.manageConnections")}
          </span>
        </div>
        <div style={{ display: "flex", gap: "1rem", flexWrap: "wrap" }}>
          {ecosystemItems.map((item, idx) => (
            <div
              key={idx}
              style={{
                flex: 1,
                minWidth: "130px",
                padding: "0.6rem 0.8rem",
                backgroundColor: "var(--bg-primary, #10111a)",
                border: "1px solid var(--border-light)",
                borderRadius: "6px",
                display: "flex",
                alignItems: "center",
                gap: "8px",
              }}
            >
              <span style={{ fontSize: "1.2rem" }}>{item.icon}</span>
              <div>
                <div
                  style={{
                    fontSize: "0.8rem",
                    fontWeight: 600,
                    color: "var(--text-primary, #f8f4ed)",
                  }}
                >
                  {item.name}
                </div>
                <div
                  style={{
                    fontSize: "0.7rem",
                    color: item.status.color,
                    display: "flex",
                    alignItems: "center",
                    gap: "4px",
                  }}
                >
                  <span
                    style={{
                      width: "6px",
                      height: "6px",
                      borderRadius: "50%",
                      backgroundColor: item.status.color,
                    }}
                  />
                  {item.status.label}
                </div>
              </div>
            </div>
          ))}
        </div>
      </div>

      {/* Middle 3-Column Info Row */}
      <div
        style={{
          display: "grid",
          gridTemplateColumns: "1fr 1fr 1fr",
          gap: "1.25rem",
        }}
      >
        {/* Status Distribution */}
        <div
          className="card"
          style={{
            padding: "1.25rem",
            borderRadius: "8px",
            display: "flex",
            alignItems: "center",
            gap: "1.5rem",
          }}
        >
          <div
            style={{
              width: "80px",
              height: "80px",
              borderRadius: "50%",
              border: "6px solid var(--accent, #ffd166)",
              display: "flex",
              alignItems: "center",
              justifyContent: "center",
              fontSize: "1.5rem",
              fontWeight: 700,
              color: "var(--text-primary, #f8f4ed)",
              flexShrink: 0,
            }}
          >
            {torrents.length}
          </div>
          <div>
            <div
              style={{
                fontSize: "0.85rem",
                color: "var(--accent, #ffd166)",
                fontWeight: 600,
                marginBottom: "4px",
              }}
            >
              {t("dashboard.downloadingCount", {
                count: downloadingCount,
              })}
            </div>
            <div
              style={{
                fontSize: "0.85rem",
                color: "var(--success, #22c55e)",
                fontWeight: 600,
                marginBottom: "4px",
              }}
            >
              {t("dashboard.seedingCount", {
                count: seedingCount,
              })}
            </div>
            <div
              style={{
                fontSize: "0.85rem",
                color: "var(--text-muted, #7e8092)",
                fontWeight: 600,
              }}
            >
              {t("dashboard.pausedCount", {
                count: pausedCount,
              })}
            </div>
          </div>
        </div>

        {/* Speed Schedule Limits */}
        <div
          className="card"
          style={{ padding: "1.25rem", borderRadius: "8px" }}
        >
          <div
            style={{
              fontSize: "0.85rem",
              fontWeight: 600,
              color: "var(--text-primary, #f8f4ed)",
              marginBottom: "0.75rem",
            }}
          >
            {t("dashboard.speedSchedule")}
          </div>
          <div
            style={{
              display: "flex",
              justifyContent: "space-between",
              fontSize: "0.8rem",
              padding: "4px 0",
              borderBottom: "1px solid var(--border-light)",
            }}
          >
            <span style={{ color: "var(--text-muted, #7e8092)" }}>
              {t("dashboard.activeMode")}
            </span>
            <span
              className="badge"
              style={{
                backgroundColor: "var(--bg-primary, #10111a)",
                color: "var(--text-secondary, #c7c5d3)",
              }}
            >
              {getActiveSpeedScheduleMode(
                activeLimits,
                schedulerConfig?.schedulerEnabled,
                t,
              )}
            </span>
          </div>
          <div
            style={{
              display: "flex",
              justifyContent: "space-between",
              fontSize: "0.8rem",
              padding: "4px 0",
              borderBottom: "1px solid var(--border-light)",
            }}
          >
            <span style={{ color: "var(--text-muted, #7e8092)" }}>
              {t("dashboard.uploadLimit")}
            </span>
            <span
              style={{ color: "var(--text-primary, #f8f4ed)", fontWeight: 600 }}
            >
              {formatSpeedScheduleLimit(
                Boolean(activeLimits?.isPaused || activeLimits?.isUploadPaused),
                activeLimits?.maxUploadSpeedKbps,
                t,
              )}
            </span>
          </div>
          <div
            style={{
              display: "flex",
              justifyContent: "space-between",
              fontSize: "0.8rem",
              padding: "4px 0",
            }}
          >
            <span style={{ color: "var(--text-muted, #7e8092)" }}>
              {t("dashboard.downloadLimit")}
            </span>
            <span
              style={{ color: "var(--text-primary, #f8f4ed)", fontWeight: 600 }}
            >
              {formatSpeedScheduleLimit(
                Boolean(
                  activeLimits?.isPaused || activeLimits?.isDownloadPaused,
                ),
                activeLimits?.maxDownloadSpeedKbps,
                t,
              )}
            </span>
          </div>
        </div>

        {/* Active Indexers & Trackers */}
        <div
          className="card"
          style={{ padding: "1.25rem", borderRadius: "8px" }}
        >
          <div
            style={{
              fontSize: "0.85rem",
              fontWeight: 600,
              color: "var(--text-primary, #f8f4ed)",
              marginBottom: "0.75rem",
            }}
          >
            {t("dashboard.activeIndexersTrackers")}
          </div>
          {activeIndexers.length > 0 ? (
            activeIndexers.slice(0, 2).map((idx) => (
              <div
                key={idx.id}
                style={{
                  display: "flex",
                  justifyContent: "space-between",
                  fontSize: "0.8rem",
                  padding: "4px 0",
                  borderBottom: "1px solid var(--border-light)",
                }}
              >
                <span style={{ color: "var(--text-secondary, #c7c5d3)" }}>
                  {idx.name} ({idx.indexerType}) ↗
                </span>
                <span
                  style={{ color: "var(--success, #22c55e)", fontWeight: 600 }}
                >
                  {t("dashboard.statusActive")}
                </span>
              </div>
            ))
          ) : (
            <div
              style={{
                display: "flex",
                justifyContent: "space-between",
                fontSize: "0.8rem",
                padding: "4px 0",
                borderBottom: "1px solid var(--border-light)",
              }}
            >
              <span style={{ color: "var(--text-muted, #7e8092)" }}>
                {t("dashboard.noIndexersConfigured")}
              </span>
              <span
                role="button"
                tabIndex={0}
                style={{
                  color: "var(--accent, #ffd166)",
                  cursor: "pointer",
                  fontWeight: 600,
                }}
                onClick={() => {
                  onNavigateSettings?.("indexers");
                }}
                onKeyDown={(e) => {
                  if (e.key === "Enter" || e.key === " ") {
                    e.preventDefault();
                    onNavigateSettings?.("indexers");
                  }
                }}
              >
                {t("dashboard.add")}
              </span>
            </div>
          )}

          {activeTrackerDomains.length > 0 ? (
            activeTrackerDomains.map((domain, i) => (
              <div
                key={i}
                style={{
                  display: "flex",
                  justifyContent: "space-between",
                  fontSize: "0.8rem",
                  padding: "4px 0",
                  borderBottom:
                    i < activeTrackerDomains.length - 1
                      ? "1px solid rgba(255,255,255,0.05)"
                      : "none",
                }}
              >
                <span style={{ color: "var(--text-secondary, #c7c5d3)" }}>
                  {domain} ↗
                </span>
                <span
                  style={{ color: "var(--accent, #ffd166)", fontWeight: 600 }}
                >
                  {t("dashboard.statusConnected")}
                </span>
              </div>
            ))
          ) : (
            <div
              style={{
                display: "flex",
                justifyContent: "space-between",
                fontSize: "0.8rem",
                padding: "4px 0",
              }}
            >
              <span style={{ color: "var(--text-secondary, #c7c5d3)" }}>
                {t("dashboard.dhtSwarm")}
              </span>
              <span
                style={{ color: "var(--accent, #ffd166)", fontWeight: 600 }}
              >
                {t("dashboard.swarmReady")}
              </span>
            </div>
          )}
        </div>
      </div>

      {/* Transfer Speed Live Graph */}
      <div className="card" style={{ padding: "1.25rem", borderRadius: "8px" }}>
        <div
          style={{
            display: "flex",
            justifyContent: "space-between",
            alignItems: "center",
            marginBottom: "0.75rem",
          }}
        >
          <div style={{ display: "flex", alignItems: "center", gap: "8px" }}>
            <span
              style={{
                fontSize: "0.9rem",
                fontWeight: 600,
                color: "var(--text-primary, #f8f4ed)",
              }}
            >
              {t("dashboard.transferSpeed")}
            </span>
            <span
              className="badge"
              style={{
                backgroundColor: "rgba(16, 185, 129, 0.15)",
                color: "var(--success, #22c55e)",
                fontSize: "0.65rem",
              }}
            >
              {t("dashboard.live1s")}
            </span>
          </div>
          <div
            style={{
              display: "flex",
              alignItems: "center",
              gap: "12px",
              flexWrap: "wrap",
            }}
          >
            <div className="view-toggle" style={{ margin: 0 }}>
              {(["60s", "5m", "15m", "1h", "24h"] as const).map((tf) => (
                <button
                  key={tf}
                  type="button"
                  className={`view-toggle-btn ${timeframe === tf ? "active" : ""}`}
                  onClick={() => { setTimeframe(tf); }}
                  style={{ padding: "0.15rem 0.4rem", fontSize: "0.7rem" }}
                >
                  {tf}
                </button>
              ))}
            </div>
            <div style={{ display: "flex", gap: "16px", fontSize: "0.8rem" }}>
              <span
                style={{ color: "var(--accent, #ffd166)", fontWeight: 600 }}
              >
                {t("dashboard.downloadSpeed", {
                  speed: formatSpeed(totalDlSpeed),
                })}
              </span>
              <span
                style={{ color: "var(--success, #22c55e)", fontWeight: 600 }}
              >
                {t("dashboard.uploadSpeed", {
                  speed: formatSpeed(totalUlSpeed),
                })}
              </span>
            </div>
          </div>
        </div>

        <div
          style={{
            height: "120px",
            backgroundColor: "rgba(0,0,0,0.3)",
            borderRadius: "6px",
            overflow: "hidden",
            border: "1px solid var(--border-light)",
          }}
        >
          <svg
            width="100%"
            height="100%"
            viewBox={`0 0 ${chartWidth} ${chartHeight}`}
            preserveAspectRatio="none"
          >
            {/* Grid lines */}
            <line
              x1="0"
              y1="30"
              x2={chartWidth}
              y2="30"
              stroke="rgba(255,255,255,0.05)"
              strokeDasharray="4 4"
            />
            <line
              x1="0"
              y1="60"
              x2={chartWidth}
              y2="60"
              stroke="rgba(255,255,255,0.05)"
              strokeDasharray="4 4"
            />
            <line
              x1="0"
              y1="90"
              x2={chartWidth}
              y2="90"
              stroke="rgba(255,255,255,0.05)"
              strokeDasharray="4 4"
            />

            {/* Download Speed Line (Amber) */}
            <path
              d={getSvgPoints("dl")}
              fill="none"
              stroke="#ffd166"
              strokeWidth="2.5"
              strokeLinecap="round"
            />

            {/* Upload Speed Line (Green) */}
            <path
              d={getSvgPoints("ul")}
              fill="none"
              stroke="#10b981"
              strokeWidth="2.5"
              strokeLinecap="round"
            />
          </svg>
        </div>
      </div>
    </div>
  );
};

export default Dashboard;
