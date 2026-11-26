import {
  useEffect,
  useRef,
  createContext,
  useContext,
  useMemo,
  type ReactNode,
} from "react";
import type { HubConnection } from "@microsoft/signalr";
import { HubConnectionState } from "@microsoft/signalr";
import { useQueryClient, type QueryClient } from "@tanstack/react-query";
import type { Torrent } from "../api/types";
import {
  useSignalR,
  getSignalRConnection,
  signalRManager,
  reconnectSignalR,
  subscribeToTorrent,
  unsubscribeFromTorrent,
  subscribeToChannel,
  unsubscribeFromChannel,
  type ConnectionStatus,
} from "../api/signalr";
import { useToast } from "../context/ToastContext";
import { useTorrentStore, type PieceMapUpdatePayload } from "../stores/useTorrentStore";

export {
  subscribeToTorrent,
  unsubscribeFromTorrent,
  subscribeToChannel,
  unsubscribeFromChannel,
};

export interface SignalRContextValue {
  connection: HubConnection;
  status: ConnectionStatus;
  connected: boolean;
  isReconnecting: boolean;
  reconnect: () => Promise<void>;
  subscribeToTorrent: (id: number) => Promise<void>;
  unsubscribeFromTorrent: (id: number) => Promise<void>;
  subscribeToChannel: (name: string) => Promise<void>;
  unsubscribeFromChannel: (name: string) => Promise<void>;
}

export const SignalRContext = createContext<SignalRContextValue | null>(null);

export function useSignalRContext(): SignalRContextValue {
  const context = useContext(SignalRContext);
  if (context) {
    return context;
  }
  const conn = getSignalRConnection();
  return {
    connection: conn,
    status:
      conn.state === HubConnectionState.Connected
        ? "connected"
        : "disconnected",
    connected: conn.state === HubConnectionState.Connected,
    isReconnecting: conn.state === HubConnectionState.Reconnecting,
    reconnect: reconnectSignalR,
    subscribeToTorrent,
    unsubscribeFromTorrent,
    subscribeToChannel,
    unsubscribeFromChannel,
  };
}

export const EVENT_INVALIDATION_MAP: Record<string, string[][]> = {
  TorrentAdded: [["torrents"], ["trackerboost"]],
  TorrentUpdated: [["torrents"], ["trackerboost"]],
  TorrentDeleted: [["torrents"], ["trackerboost"]],
  TorrentRecheckProgress: [["torrents"]],
  SeedingStatsUpdated: [["seeding", "stats"]],
  HealthCheckCompleted: [["health"]],
  CommandStarted: [
    ["system", "status"],
    ["system", "commands"],
  ],
  CommandCompleted: [
    ["system", "status"],
    ["system", "commands"],
  ],
  TaskStarted: [
    ["system", "tasks"],
    ["system", "status"],
  ],
  TaskCompleted: [
    ["system", "tasks"],
    ["system", "status"],
  ],
  AutomationExecuted: [["automation", "scripts"], ["automation"]],
  AutomationTriggerEvaluated: [["automation", "scripts"], ["automation"]],
  TrackerUpdated: [["torrents"], ["trackerboost"]],
  TrackerAnnounced: [["torrents"], ["trackerboost"]],
  TrackerAnnounceEvent: [["torrents"], ["trackerboost"]],
  speedscheduleAdded: [["speedschedule"], ["speedschedule", "active"]],
  speedscheduleUpdated: [["speedschedule"], ["speedschedule", "active"]],
  speedscheduleDeleted: [["speedschedule"], ["speedschedule", "active"]],
  SpeedScheduleAdded: [["speedschedule"], ["speedschedule", "active"]],
  SpeedScheduleUpdated: [["speedschedule"], ["speedschedule", "active"]],
  SpeedScheduleDeleted: [["speedschedule"], ["speedschedule", "active"]],
  subsystemSwitched: [["subsystems"], ["torrentengine"]],
};

export function readPosterUpdate(data: unknown): { torrentId: number; posterUrl: string } | null {
  if (!data || typeof data !== "object") {
    return null;
  }

  const body = data as Record<string, unknown>;
  const nested =
    body.body && typeof body.body === "object"
      ? (body.body as Record<string, unknown>)
      : body;
  const torrentId =
    typeof nested.torrentId === "number"
      ? nested.torrentId
      : typeof nested.TorrentId === "number"
        ? nested.TorrentId
        : undefined;
  const posterUrl =
    typeof nested.posterUrl === "string"
      ? nested.posterUrl
      : typeof nested.PosterUrl === "string"
        ? nested.PosterUrl
        : undefined;
  if (!torrentId || !posterUrl) {
    return null;
  }

  return { torrentId, posterUrl };
}

export function patchTorrentPoster(queryClient: QueryClient, data: unknown): void {
  const update = readPosterUpdate(data);
  if (!update) {
    return;
  }

  queryClient.setQueriesData({ queryKey: ["torrents"] }, (old: unknown) => {
    if (Array.isArray(old)) {
      let changed = false;
      const next = old.map((item) => {
        if (!item || typeof item !== "object") {
          return item;
        }

        const torrent = item as Torrent;
        if (torrent.id !== update.torrentId || torrent.posterUrl === update.posterUrl) {
          return item;
        }

        changed = true;
        return { ...torrent, posterUrl: update.posterUrl };
      });
      return changed ? next : old;
    }

    if (old && typeof old === "object" && (old as Torrent).id === update.torrentId) {
      const torrent = old as Torrent;
      if (torrent.posterUrl === update.posterUrl) {
        return old;
      }

      return { ...torrent, posterUrl: update.posterUrl };
    }

    return old;
  });
}

export const RECONNECT_QUERY_KEYS: string[][] = [
  ["torrents"],
  ["trackerboost"],
  ["seeding", "stats"],
  ["seeding", "history"],
  ["categories"],
  ["tags"],
  ["speedschedule"],
  ["speedschedule", "active"],
  ["health"],
  ["system", "status"],
  ["system", "commands"],
  ["system", "tasks"],
  ["diskspace"],
  ["automation"],
  ["automation", "scripts"],
];

/**
 * Determines whether a SignalR message name is handled by dedicated named event handlers
 * to avoid duplicate query invalidation storms from generic receiveMessage dispatch.
 */
export function isHandledByNamedEvent(name?: string): boolean {
  if (!name) return false;
  const lower = name.toLowerCase();
  if (
    lower.includes("torrent") ||
    lower.includes("health") ||
    lower.includes("command") ||
    lower.includes("system") ||
    lower.includes("task") ||
    lower.includes("automation") ||
    lower === "speedpulse" ||
    lower === "speed_update" ||
    lower === "speedupdate" ||
    lower === "statesnapshot" ||
    lower === "piecemapupdated" ||
    lower === "piece_map_updated"
  ) {
    return true;
  }
  return Object.keys(EVENT_INVALIDATION_MAP).some(
    (key) => key.toLowerCase() === lower
  );
}

export default function SignalRProvider({
  children,
}: { children?: ReactNode } = {}) {
  const queryClient = useQueryClient();
  const {
    connection,
    status,
    connected,
    isReconnecting,
    reconnect,
    subscribeToTorrent: subTorrent,
    unsubscribeFromTorrent: unsubTorrent,
    subscribeToChannel: subChannel,
    unsubscribeFromChannel: unsubChannel,
  } = useSignalR(queryClient);
  const { showToast } = useToast();
  const showToastRef = useRef(showToast);
  showToastRef.current = showToast;
  const recentToastsRef = useRef<Map<string, number>>(new Map());

  useEffect(() => {
    const handleTelemetryPayload = (body: unknown) => {
      if (!body) return;
      let updates: Array<{ id: number; [key: string]: unknown }> = [];
      if (Array.isArray(body)) {
        updates = body as Array<{ id: number; [key: string]: unknown }>;
      } else if (typeof body === "object") {
        const obj = body as Record<string, unknown>;
        if (Array.isArray(obj.torrents)) {
          updates = obj.torrents as Array<{
            id: number;
            [key: string]: unknown;
          }>;
        } else if (typeof obj.id === "number") {
          updates = [obj as { id: number; [key: string]: unknown }];
        } else {
          updates = Object.entries(obj).map(([id, data]) => ({
            id: Number(id) || (data as { id?: number }).id || 0,
            ...(typeof data === "object" && data !== null ? data : {}),
          }));
        }
      }
      if (updates.length > 0) {
        useTorrentStore.getState().updateTelemetry(updates);
      }
    };

    const handlePieceMapPayload = (body: unknown) => {
      if (!body || typeof body !== "object") return;
      const b = body as { torrentId?: number; id?: number } & PieceMapUpdatePayload;
      const tid = Number(b.torrentId || b.id);
      if (tid) {
        useTorrentStore.getState().updatePieceMap(tid, b);
      }
    };

    const onSpeedPulse = (data: unknown) => {
      handleTelemetryPayload(data);
    };
    connection.on("speedPulse", onSpeedPulse);
    connection.on("speed_update", onSpeedPulse);

    const onStateSnapshot = (data: unknown) => {
      handleTelemetryPayload(data);
    };
    connection.on("stateSnapshot", onStateSnapshot);

    const onPieceMapUpdated = (data: unknown) => {
      handlePieceMapPayload(data);
    };
    connection.on("pieceMapUpdated", onPieceMapUpdated);
    connection.on("piece_map_updated", onPieceMapUpdated);

    // 1. Generic receiveMessage dispatcher for unmapped events
    const onReceiveMessage = (msg: unknown) => {
      if (!msg || typeof msg !== "object") return;
      const message = msg as {
        name?: string;
        body?: unknown;
        action?: string;
      };
      const name = (message.name ?? "").toLowerCase();

      if (name === "mediaenriched") {
        patchTorrentPoster(queryClient, message.body ?? message);
        return;
      }

      if (
        name === "speedpulse" ||
        name === "speed_update" ||
        name === "statesnapshot"
      ) {
        handleTelemetryPayload(message.body);
        return;
      }
      if (name === "piecemapupdated" || name === "piece_map_updated") {
        handlePieceMapPayload(message.body);
        return;
      }

      if (name.includes("tracker")) {
        void queryClient.invalidateQueries({ queryKey: ["trackerboost"] });
        void queryClient.invalidateQueries({ queryKey: ["torrents"] });
        const bodyObj = message.body as Record<string, unknown> | undefined;
        const torrentId =
          typeof bodyObj?.torrentId === "number"
            ? bodyObj.torrentId
            : typeof bodyObj?.TorrentId === "number"
              ? bodyObj.TorrentId
              : undefined;
        if (torrentId) {
          void queryClient.invalidateQueries({
            queryKey: ["torrents", torrentId, "trackers"],
          });
        }
      } else if (name.includes("category")) {
        void queryClient.invalidateQueries({ queryKey: ["categories"] });
      } else if (name.includes("tag")) {
        void queryClient.invalidateQueries({ queryKey: ["tags"] });
      } else if (name.includes("seeding")) {
        void queryClient.invalidateQueries({ queryKey: ["seeding", "stats"] });
      } else if (name.includes("schedule") || name.includes("speedschedule")) {
        void queryClient.invalidateQueries({ queryKey: ["speedschedule"] });
        void queryClient.invalidateQueries({
          queryKey: ["speedschedule", "active"],
        });
      }

      // Eliminate duplicate invalidations for events already handled by named event listeners
      if (isHandledByNamedEvent(name)) {
        return;
      }
    };

    connection.on("receiveMessage", onReceiveMessage);
    const onMediaEnriched = (data?: unknown) => {
      patchTorrentPoster(queryClient, data);
    };
    connection.on("MediaEnriched", onMediaEnriched);

    // 2. Direct named event handlers
    const handlers: Array<[string, (data?: unknown) => void]> = [];

    for (const [event, queryKeys] of Object.entries(EVENT_INVALIDATION_MAP)) {
      const handler = (data?: unknown) => {
        for (const key of queryKeys) {
          void queryClient.invalidateQueries({ queryKey: key });
        }

        const lowerEvent = event.toLowerCase();

        // Entity-specific invalidations for torrents
        if (lowerEvent.includes("torrent")) {
          const bodyObj = data as Record<string, unknown> | undefined;
          const torrentId =
            typeof bodyObj?.id === "number"
              ? bodyObj.id
              : typeof bodyObj?.torrentId === "number"
                ? bodyObj.torrentId
                : typeof bodyObj?.TorrentId === "number"
                  ? bodyObj.TorrentId
                  : undefined;

          if (torrentId) {
            void queryClient.invalidateQueries({
              queryKey: ["torrents", torrentId],
            });
            void queryClient.invalidateQueries({
              queryKey: ["torrents", torrentId, "trackers"],
            });

            if (lowerEvent.includes("deleted")) {
              useTorrentStore.getState().removeTorrent(torrentId);
            } else if (bodyObj) {
              useTorrentStore
                .getState()
                .updateTelemetry([{ id: torrentId, ...bodyObj }]);
            }
          }
        }

        // Entity-specific invalidations for trackers
        if (lowerEvent.includes("tracker")) {
          const bodyObj = data as Record<string, unknown> | undefined;
          const torrentId =
            typeof bodyObj?.torrentId === "number"
              ? bodyObj.torrentId
              : typeof bodyObj?.TorrentId === "number"
                ? bodyObj.TorrentId
                : undefined;

          if (torrentId) {
            void queryClient.invalidateQueries({
              queryKey: ["torrents", torrentId, "trackers"],
            });
          }
        }

        // Fire toast notifications for key events (deduplicated by entity ID to prevent duplicate toast storms)
        const getTorrentIdFromData = (): number | undefined => {
          const bodyObj = data as Record<string, unknown> | undefined;
          return typeof bodyObj?.id === "number"
            ? bodyObj.id
            : typeof bodyObj?.torrentId === "number"
              ? bodyObj.torrentId
              : typeof bodyObj?.TorrentId === "number"
                ? bodyObj.TorrentId
                : undefined;
        };

        if (lowerEvent === "torrentadded" || lowerEvent === "torrent_added") {
          const torrentId = getTorrentIdFromData();
          const dedupeKey = `torrentadded-${torrentId ?? "all"}`;
          const now = Date.now();
          if (now - (recentToastsRef.current.get(dedupeKey) ?? 0) > 3000) {
            recentToastsRef.current.set(dedupeKey, now);
            const name =
              data && typeof data === "object" && "name" in data
                ? String((data as Record<string, unknown>).name)
                : undefined;
            showToastRef.current(
              name ? `Torrent added: ${name}` : "Torrent added",
              "success",
            );
          }
        } else if (
          lowerEvent === "torrentdeleted" ||
          lowerEvent === "torrent_deleted"
        ) {
          const torrentId = getTorrentIdFromData();
          const dedupeKey = `torrentdeleted-${torrentId ?? "all"}`;
          const now = Date.now();
          if (now - (recentToastsRef.current.get(dedupeKey) ?? 0) > 3000) {
            recentToastsRef.current.set(dedupeKey, now);
            showToastRef.current("Torrent removed", "info");
          }
        } else if (lowerEvent.includes("automationexecuted")) {
          const body = data as Record<string, unknown> | undefined;
          const isSuccess = body?.success !== false && body?.Success !== false;
          showToastRef.current(
            isSuccess
              ? "Automation execution completed"
              : "Automation execution encountered error",
            isSuccess ? "success" : "error",
          );
        }
      };

      handlers.push([event, handler]);
      connection.on(event, handler);
    }

    // 3. Reconnection query cache synchronization
    const handleReconnected = () => {
      for (const key of RECONNECT_QUERY_KEYS) {
        void queryClient.invalidateQueries({ queryKey: key });
      }
    };

    connection.onreconnected(handleReconnected);
    const unsubManagerReconnected = signalRManager.onReconnected(handleReconnected);

    return () => {
      unsubManagerReconnected();
      connection.off("receiveMessage", onReceiveMessage);
      connection.off("MediaEnriched", onMediaEnriched);
      connection.off("speedPulse", onSpeedPulse);
      connection.off("speed_update", onSpeedPulse);
      connection.off("stateSnapshot", onStateSnapshot);
      connection.off("pieceMapUpdated", onPieceMapUpdated);
      connection.off("piece_map_updated", onPieceMapUpdated);
      for (const [event, handler] of handlers) {
        connection.off(event, handler);
      }
      const callbacks = (
        connection as unknown as { _reconnectedCallbacks?: Array<unknown> }
      )._reconnectedCallbacks;
      if (callbacks) {
        const idx = callbacks.indexOf(handleReconnected);
        if (idx !== -1) {
          callbacks.splice(idx, 1);
        }
      }
    };
  }, [connection, queryClient]);

  const dotColor =
    status === "connected"
      ? "var(--signalr-connected, #22c55e)"
      : status === "reconnecting"
        ? "var(--signalr-reconnecting, #f59e0b)"
        : "var(--signalr-disconnected, #ef4444)";

  const title =
    status === "connected"
      ? "Real-time: connected"
      : status === "reconnecting"
        ? "Real-time: reconnecting..."
        : "Real-time: disconnected";

  const contextValue = useMemo<SignalRContextValue>(
    () => ({
      connection,
      status,
      connected,
      isReconnecting,
      reconnect,
      subscribeToTorrent: subTorrent,
      unsubscribeFromTorrent: unsubTorrent,
      subscribeToChannel: subChannel,
      unsubscribeFromChannel: unsubChannel,
    }),
    [
      connection,
      status,
      connected,
      isReconnecting,
      reconnect,
      subTorrent,
      unsubTorrent,
      subChannel,
      unsubChannel,
    ],
  );

  return (
    <SignalRContext.Provider value={contextValue}>
      {children}
      <span
        title={title}
        aria-label={title}
        style={{
          display: "inline-block",
          width: 8,
          height: 8,
          borderRadius: "50%",
          backgroundColor: dotColor,
          position: "fixed",
          bottom: 12,
          right: 12,
          zIndex: 9999,
          transition: "background-color 0.3s ease",
        }}
      />
    </SignalRContext.Provider>
  );
}
