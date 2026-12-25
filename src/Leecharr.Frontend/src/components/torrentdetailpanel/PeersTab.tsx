import { useRef, useState, useCallback } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import { useQueryClient } from "@tanstack/react-query";
import { useTranslation } from "../../i18n";
import { usePeers, useDisconnectPeer, useBanPeer } from "../../api/hooks";
import { formatBytes, formatSpeed } from "../../utils/formatters";
import { ownValue } from "../../utils/recordUtils";
import { PanelLoading, PanelEmpty } from "./shared";
import CountryFlag from "../CountryFlag";
import PeerClientBadge from "../PeerClientBadge";
import type { Torrent } from "../../api/types";
import { useToast } from "../../context/ToastContext";
import { apiClient } from "../../api/client";

const PEER_FLAG_MAP: Record<string, { label: string; desc: string }> = {
  D: {
    label: "Downloading",
    desc: "Currently downloading from peer (interested and unchoked)",
  },
  d: {
    label: "Download Choked",
    desc: "Client interested in peer, but peer is choking client",
  },
  U: {
    label: "Uploading",
    desc: "Currently uploading to peer (peer interested and unchoked)",
  },
  u: {
    label: "Upload Choked",
    desc: "Peer interested in client, but client is choking peer",
  },
  C: { label: "Client Choking", desc: "Client is currently choking peer" },
  c: { label: "Peer Choking", desc: "Peer is currently choking client" },
  I: {
    label: "Client Interested",
    desc: "Client is interested in peer's pieces",
  },
  i: {
    label: "Peer Interested",
    desc: "Peer is interested in client's pieces",
  },
  K: {
    label: "Peer Unchoked",
    desc: "Peer unchoked client, but client is not interested",
  },
  k: {
    label: "Client Unchoked",
    desc: "Client unchoked peer, but peer is not interested",
  },
  O: { label: "Optimistic", desc: "Optimistic unchoke slot active" },
  o: { label: "Optimistic", desc: "Optimistic unchoke slot active" },
  S: { label: "Snubbed", desc: "Peer is snubbed (no data received in > 60s)" },
  s: { label: "Snubbed", desc: "Peer is snubbed (no data received in > 60s)" },
  E: { label: "Encrypted", desc: "Connection is fully encrypted (MSE/PE RC4)" },
  e: {
    label: "Encrypted Handshake",
    desc: "Connection established with encrypted handshake",
  },
  P: { label: "uTP", desc: "Micro Transport Protocol (UDP transport)" },
  p: { label: "uTP", desc: "Micro Transport Protocol (UDP transport)" },
  H: { label: "DHT", desc: "Peer discovered via Mainline DHT (BEP 5)" },
  h: { label: "DHT", desc: "Peer discovered via Mainline DHT (BEP 5)" },
  X: { label: "PEX", desc: "Peer discovered via Peer Exchange (BEP 11)" },
  x: { label: "PEX", desc: "Peer discovered via Peer Exchange (BEP 11)" },
  L: {
    label: "Local",
    desc: "Peer discovered via Local Service Discovery (LSD)",
  },
  l: {
    label: "Local",
    desc: "Peer discovered via Local Service Discovery (LSD)",
  },
};

function formatPeerFlagsTooltip(flags?: string): string {
  if (!flags || !flags.trim()) return "No active flags";
  const lines = flags.split("").flatMap((ch) => {
    const flag = ownValue(PEER_FLAG_MAP, ch);
    return flag ? [`${ch}: ${flag.label} (${flag.desc})`] : [];
  });
  return lines.length > 0 ? lines.join("\n") : `Flags: ${flags}`;
}

export function PeersTab({
  torrent,
  torrentId,
}: {
  torrent?: Torrent;
  torrentId?: number;
}) {
  const { t } = useTranslation();
  const { showToast } = useToast();
  const queryClient = useQueryClient();
  const [isUpdatingGeoIp, setIsUpdatingGeoIp] = useState(false);
  const effectiveId = torrentId ?? torrent?.id ?? 0;
  const { data: peers, isLoading, isError, refetch } = usePeers(effectiveId);
  const disconnectPeerMutation = useDisconnectPeer();
  const banPeerMutation = useBanPeer();
  const [activeAction, setActiveAction] = useState<{
    ip: string;
    action: "disconnect" | "ban";
  } | null>(null);

  const handleDisconnect = useCallback(
    (ip: string) => {
      if (!effectiveId || !ip) return;
      setActiveAction({ ip, action: "disconnect" });
      disconnectPeerMutation.mutate(
        { torrentId: effectiveId, ip },
        {
          onSuccess: (res) => {
            showToast(
              res.message ||
                t("torrents.detail.peerDisconnected", "Peer disconnected"),
              "success",
            );
            void refetch();
          },
          onError: (err) => {
            showToast(err.message || "Failed to disconnect peer", "error");
          },
          onSettled: () => {
            setActiveAction(null);
          },
        },
      );
    },
    [effectiveId, disconnectPeerMutation, showToast, t, refetch],
  );

  const handleBan = useCallback(
    (ip: string) => {
      if (!effectiveId || !ip) return;
      setActiveAction({ ip, action: "ban" });
      banPeerMutation.mutate(
        { torrentId: effectiveId, ip },
        {
          onSuccess: (res) => {
            showToast(
              res?.message ||
                t("torrents.detail.peerBanned", "Peer banned and disconnected"),
              "success",
            );
            void refetch();
          },
          onError: (err) => {
            showToast(err.message || "Failed to ban peer", "error");
          },
          onSettled: () => {
            setActiveAction(null);
          },
        },
      );
    },
    [effectiveId, banPeerMutation, showToast, t, refetch],
  );
  const tableContainerRef = useRef<HTMLDivElement>(null);

  const handleRefreshGeoIp = useCallback(async () => {
    setIsUpdatingGeoIp(true);
    try {
      await apiClient.post("/system/task/GeoIpUpdate/execute", {});
      showToast(t("automation.commands.GeoIpUpdate"), "success");
      await queryClient.invalidateQueries({
        queryKey: ["torrents", effectiveId, "peers"],
      });
      await queryClient.invalidateQueries({ queryKey: ["peerlog"] });
      void refetch();
    } catch (err: unknown) {
      const msg =
        err instanceof Error ? err.message : "Failed to trigger GeoIP update";
      showToast(msg, "error");
    } finally {
      setIsUpdatingGeoIp(false);
    }
  }, [effectiveId, queryClient, refetch, showToast, t]);

  const peerList = peers || [];

  const rowVirtualizer = useVirtualizer({
    count: peerList.length,
    getScrollElement: () => tableContainerRef.current,
    estimateSize: () => 38,
    overscan: 10,
  });

  const virtualRows = rowVirtualizer.getVirtualItems();
  const totalHeight = rowVirtualizer.getTotalSize();
  const paddingTop = virtualRows.length > 0 ? virtualRows[0].start : 0;
  const paddingBottom =
    virtualRows.length > 0
      ? totalHeight - virtualRows[virtualRows.length - 1].end
      : 0;

  if (isLoading)
    return <PanelLoading>{t("torrents.detail.loadingPeers")}</PanelLoading>;
  if (isError)
    return <PanelEmpty>{t("torrents.detail.failedToLoadPeers")}</PanelEmpty>;
  if (!peers || peers.length === 0)
    return (
      <div
        style={{
          display: "flex",
          flexDirection: "column",
          height: "100%",
          minHeight: 0,
        }}
      >
        <div
          style={{
            display: "flex",
            justifyContent: "flex-end",
            alignItems: "center",
            padding: "0.4rem 0.6rem",
            borderBottom:
              "1px solid var(--border-light, rgba(255, 255, 255, 0.08))",
          }}
        >
          <button
            className="btn btn-small btn-secondary"
            onClick={(...args: Parameters<typeof handleRefreshGeoIp>) => { void handleRefreshGeoIp(...args); }}
            disabled={isUpdatingGeoIp}
            style={{
              fontSize: "0.75rem",
              padding: "0.25rem 0.6rem",
              display: "inline-flex",
              alignItems: "center",
              gap: "0.35rem",
            }}
            title={t("automation.commands.GeoIpUpdate")}
          >
            <i className={`fas fa-sync-alt ${isUpdatingGeoIp ? "fa-spin" : ""}`} />
            <span>
              {isUpdatingGeoIp
                ? t("common.loading")
                : t("automation.commands.GeoIpUpdate")}
            </span>
          </button>
        </div>
        <PanelEmpty>{t("torrents.detail.noPeers")}</PanelEmpty>
      </div>
    );

  return (
    <div
      style={{
        display: "flex",
        flexDirection: "column",
        height: "100%",
        minHeight: 0,
      }}
    >
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          padding: "0.4rem 0.6rem",
          borderBottom:
            "1px solid var(--border-light, rgba(255, 255, 255, 0.08))",
          flexShrink: 0,
        }}
      >
        <span style={{ fontSize: "0.78rem", color: "var(--text-muted)" }}>
          {peerList.length} {t("common.peers", "Peers")}
        </span>
        <button
          className="btn btn-small btn-secondary"
          onClick={(...args: Parameters<typeof handleRefreshGeoIp>) => { void handleRefreshGeoIp(...args); }}
          disabled={isUpdatingGeoIp}
          style={{
            fontSize: "0.75rem",
            padding: "0.25rem 0.6rem",
            display: "inline-flex",
            alignItems: "center",
            gap: "0.35rem",
          }}
          title={t("automation.commands.GeoIpUpdate")}
        >
          <i className={`fas fa-sync-alt ${isUpdatingGeoIp ? "fa-spin" : ""}`} />
          <span>
            {isUpdatingGeoIp
              ? t("common.loading")
              : t("automation.commands.GeoIpUpdate")}
          </span>
        </button>
      </div>
      {torrent?.isPrivate && (
        <div
          style={{
            padding: "0.4rem 0.6rem",
            marginBottom: "0.5rem",
            borderRadius: "4px",
            fontSize: "0.72rem",
            backgroundColor: "rgba(239, 68, 68, 0.12)",
            border: "1px solid rgba(239, 68, 68, 0.3)",
            color: "#fca5a5",
            display: "flex",
            alignItems: "center",
            gap: "6px",
            flexShrink: 0,
          }}
        >
          <i className="fas fa-lock" />
          <span>{t("torrents.detail.peersPrivateBanner")}</span>
        </div>
      )}
      <div
        ref={tableContainerRef}
        className="detail-panel-table-wrap"
        style={{ flex: 1, overflow: "auto", minHeight: 0 }}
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
                backgroundColor: "var(--bg-primary, #10111A)",
                zIndex: 2,
              }}
            >
              <th className="torrent-table-th">
                {t("torrents.detail.colAddress")}
              </th>
              <th className="torrent-table-th">
                {t("torrents.detail.colClient")}
              </th>
              <th className="torrent-table-th">
                {t("torrents.detail.colProgress")}
              </th>
              <th className="torrent-table-th">
                {t("torrents.detail.colUpSpeed")}
              </th>
              <th className="torrent-table-th">
                {t("torrents.detail.colDownSpeed")}
              </th>
              <th className="torrent-table-th">
                {t("torrents.detail.colUploaded")}
              </th>
              <th className="torrent-table-th">
                {t("torrents.detail.colDownloaded")}
              </th>
              <th className="torrent-table-th">
                {t("torrents.detail.colFlags")}
              </th>
              <th
                className="torrent-table-th"
                style={{ textAlign: "right", minWidth: "150px" }}
              >
                {t("common.actions", "Actions")}
              </th>
            </tr>
          </thead>
          <tbody>
            {paddingTop > 0 && (
              <tr>
                <td
                  colSpan={9}
                  style={{ height: `${paddingTop}px`, padding: 0, border: 0 }}
                />
              </tr>
            )}
            {virtualRows.map((virtualRow) => {
              const p = peerList[virtualRow.index];
              return (
                <tr
                  key={`${p.ip}:${p.port || p.id}`}
                  className="torrent-table-row"
                >
                  <td className="mono" style={{ whiteSpace: "nowrap" }}>
                    <div
                      style={{
                        display: "inline-flex",
                        alignItems: "center",
                        gap: "0.4rem",
                      }}
                    >
                      <CountryFlag
                        ip={p.ip}
                        countryCode={p.countryCode}
                        countryName={p.countryName}
                      />
                      <span>
                        {p.ip}:{p.port}
                      </span>
                    </div>
                  </td>
                  <td>
                    <PeerClientBadge client={p.client} flags={p.flags} />
                  </td>
                  <td>
                    <div
                      style={{
                        display: "flex",
                        alignItems: "center",
                        gap: "0.4rem",
                      }}
                    >
                      <div
                        style={{
                          width: "45px",
                          height: "6px",
                          backgroundColor: "rgba(255,255,255,0.1)",
                          borderRadius: "3px",
                          overflow: "hidden",
                        }}
                      >
                        <div
                          style={{
                            width: `${Math.min(100, Math.max(0, p.progress * 100))}%`,
                            height: "100%",
                            backgroundColor: "var(--success, #27ae60)",
                          }}
                        />
                      </div>
                      <span style={{ fontSize: "0.78rem" }}>
                        {(p.progress * 100).toFixed(1)}%
                      </span>
                    </div>
                  </td>
                  <td>{formatSpeed(p.uploadSpeed)}</td>
                  <td>{formatSpeed(p.downloadSpeed)}</td>
                  <td>{formatBytes(p.uploaded)}</td>
                  <td>{formatBytes(p.downloaded)}</td>
                  <td className="mono" style={{ fontSize: "0.75rem" }}>
                    {p.flags ? (
                      <span
                        title={formatPeerFlagsTooltip(p.flags)}
                        style={{
                          cursor: "help",
                          borderBottom: "1px dotted var(--text-muted)",
                          padding: "0.1rem 0.3rem",
                          borderRadius: "3px",
                          backgroundColor: "rgba(255, 255, 255, 0.04)",
                        }}
                      >
                        {p.flags}
                      </span>
                    ) : (
                      <span style={{ color: "var(--text-muted)" }}>-</span>
                    )}
                  </td>
                  <td style={{ textAlign: "right", whiteSpace: "nowrap" }}>
                    <div
                      style={{
                        display: "inline-flex",
                        alignItems: "center",
                        justifyContent: "flex-end",
                        gap: "0.35rem",
                      }}
                    >
                      <button
                        className="btn btn-small btn-secondary"
                        style={{
                          padding: "0.2rem 0.5rem",
                          fontSize: "0.72rem",
                          display: "inline-flex",
                          alignItems: "center",
                          gap: "0.3rem",
                        }}
                        onClick={() => { handleDisconnect(p.ip); }}
                        disabled={
                          !effectiveId ||
                          (activeAction?.ip === p.ip &&
                            activeAction.action === "disconnect")
                        }
                        title={t(
                          "torrents.detail.disconnectPeer",
                          "Disconnect Peer",
                        )}
                      >
                        <i
                          className={`fas ${
                            activeAction?.ip === p.ip &&
                            activeAction.action === "disconnect"
                              ? "fa-spinner fa-spin"
                              : "fa-unlink"
                          }`}
                        />
                        <span>{t("common.disconnect", "Disconnect")}</span>
                      </button>
                      <button
                        className="btn btn-small btn-danger"
                        style={{
                          padding: "0.2rem 0.5rem",
                          fontSize: "0.72rem",
                          display: "inline-flex",
                          alignItems: "center",
                          gap: "0.3rem",
                        }}
                        onClick={() => { handleBan(p.ip); }}
                        disabled={
                          !effectiveId ||
                          (activeAction?.ip === p.ip &&
                            activeAction.action === "ban")
                        }
                        title={t("torrents.detail.banPeer", "Ban Peer")}
                      >
                        <i
                          className={`fas ${
                            activeAction?.ip === p.ip &&
                            activeAction.action === "ban"
                              ? "fa-spinner fa-spin"
                              : "fa-ban"
                          }`}
                        />
                        <span>{t("common.ban", "Ban")}</span>
                      </button>
                    </div>
                  </td>
                </tr>
              );
            })}
            {paddingBottom > 0 && (
              <tr>
                <td
                  colSpan={9}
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
    </div>
  );
}
