// Ensure localStorage and window exist in Node test environment before importing modules that touch them
if (typeof globalThis.localStorage === "undefined") {
  const store = new Map<string, string>();
  (globalThis as unknown as { localStorage: unknown }).localStorage = {
    getItem: (key: string) => store.get(key) ?? null,
    setItem: (key: string, val: string) => store.set(key, val),
    removeItem: (key: string) => store.delete(key),
    clear: () => { store.clear(); },
  };
}

if (typeof globalThis.window === "undefined") {
  (globalThis as unknown as { window: unknown }).window = {
    location: {
      origin: "http://localhost:3000",
      pathname: "/",
      protocol: "http:",
      host: "localhost:3000",
    },
  };
}

import { describe, it } from "node:test";
import assert from "node:assert/strict";
import {
  EVENT_INVALIDATION_MAP,
  RECONNECT_QUERY_KEYS,
  isHandledByNamedEvent,
  readPosterUpdate,
  patchTorrentPoster,
} from "./SignalRProvider";
import { QueryClient } from "@tanstack/react-query";
import { signalRManager, type StateSnapshot } from "../api/signalr";
import * as signalR from "@microsoft/signalr";

void describe("SignalRProvider Event Invalidation and Handling (#1022)", () => {
  void it("does not map speedPulse in EVENT_INVALIDATION_MAP to prevent 1-second query invalidation storm", () => {
    // speedPulse is high-frequency ephemeral telemetry updated directly in useTorrentStore
    // It should NEVER trigger REST query invalidations against /api/v1/seeding/stats
    assert.equal(
      "speedPulse" in EVENT_INVALIDATION_MAP,
      false,
      "speedPulse should not be present in EVENT_INVALIDATION_MAP"
    );
    assert.equal(
      "speed_update" in EVENT_INVALIDATION_MAP,
      false,
      "speed_update should not be present in EVENT_INVALIDATION_MAP"
    );
  });

  void it("reads a poster update from a media enriched payload", () => {
    assert.deepEqual(readPosterUpdate({ torrentId: 7, posterUrl: "/api/v1/media/artwork/7/poster" }), {
      torrentId: 7,
      posterUrl: "/api/v1/media/artwork/7/poster",
    });
    assert.deepEqual(readPosterUpdate({ body: { torrentId: 8, posterUrl: "/poster" } }), {
      torrentId: 8,
      posterUrl: "/poster",
    });
    assert.equal(readPosterUpdate({ torrentId: 9 }), null);
  });

  void it("maps SeedingStatsUpdated to invalidating seeding stats", () => {
    // Persistent seeding stats changes should still invalidate seeding stats queries
    assert.deepEqual(EVENT_INVALIDATION_MAP.SeedingStatsUpdated, [
      ["seeding", "stats"],
    ]);
  });

  void it("contains necessary entity invalidation mappings", () => {
    assert.deepEqual(EVENT_INVALIDATION_MAP.TorrentAdded, [
      ["torrents"],
      ["trackerboost"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.TorrentUpdated, [
      ["torrents"],
      ["trackerboost"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.TorrentDeleted, [
      ["torrents"],
      ["trackerboost"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.TorrentRecheckProgress, [
      ["torrents"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.HealthCheckCompleted, [["health"]]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.TrackerUpdated, [
      ["torrents"],
      ["trackerboost"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.TrackerAnnounced, [
      ["torrents"],
      ["trackerboost"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.TrackerAnnounceEvent, [
      ["torrents"],
      ["trackerboost"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.speedscheduleAdded, [
      ["speedschedule"],
      ["speedschedule", "active"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.speedscheduleUpdated, [
      ["speedschedule"],
      ["speedschedule", "active"],
    ]);
    assert.deepEqual(EVENT_INVALIDATION_MAP.speedscheduleDeleted, [
      ["speedschedule"],
      ["speedschedule", "active"],
    ]);
  });

  void it("RECONNECT_QUERY_KEYS includes seeding stats and torrents for reconnect resync", () => {
    const hasSeedingStats = RECONNECT_QUERY_KEYS.some(
      (key) => key.length === 2 && key[0] === "seeding" && key[1] === "stats"
    );
    const hasTorrents = RECONNECT_QUERY_KEYS.some(
      (key) => key.length === 1 && key[0] === "torrents"
    );
    assert.equal(hasSeedingStats, true);
    assert.equal(hasTorrents, true);
  });

  void it("isHandledByNamedEvent correctly classifies events", () => {
    assert.equal(isHandledByNamedEvent("speedPulse"), true);
    assert.equal(isHandledByNamedEvent("speed_update"), true);
    assert.equal(isHandledByNamedEvent("TorrentAdded"), true);
    assert.equal(isHandledByNamedEvent("SeedingStatsUpdated"), true);
    assert.equal(isHandledByNamedEvent("HealthCheckCompleted"), true);
    assert.equal(isHandledByNamedEvent("CommandStarted"), true);
    assert.equal(isHandledByNamedEvent("TaskCompleted"), true);
    assert.equal(isHandledByNamedEvent("TrackerAnnounced"), true);
    assert.equal(isHandledByNamedEvent("tracker"), false);
    assert.equal(isHandledByNamedEvent("seeding"), false);
    assert.equal(isHandledByNamedEvent("speedschedule"), false);
    assert.equal(isHandledByNamedEvent("schedule"), false);
    assert.equal(isHandledByNamedEvent("unknownCustomEvent"), false);
    assert.equal(isHandledByNamedEvent(""), false);
    assert.equal(isHandledByNamedEvent(undefined), false);
  });
});

void describe("SignalRProvider and signalRManager Reconnection Cache Synchronization (#1023)", () => {
  void it("registers onReconnected handler with signalRManager and unsubscribes properly", () => {
    let _callCount = 0;
    const unsub = signalRManager.onReconnected(() => {
      _callCount++;
    });

    assert.equal(typeof unsub, "function");
    unsub();
  });

  void it("invalidates all RECONNECT_QUERY_KEYS on reconnection", () => {
    const invalidatedKeys: Array<unknown> = [];
    const mockQueryClient = {
      invalidateQueries: ({ queryKey }: { queryKey: readonly unknown[] }) => {
        invalidatedKeys.push(queryKey);
      },
    };

    const handleReconnected = () => {
      for (const key of RECONNECT_QUERY_KEYS) {
        mockQueryClient.invalidateQueries({ queryKey: key });
      }
    };

    const unsub = signalRManager.onReconnected(handleReconnected);

    // Simulate reconnected event dispatch via private notifyReconnected
    (
      signalRManager as unknown as {
        notifyReconnected: (id?: string) => void;
      }
    ).notifyReconnected("conn-1");

    assert.equal(invalidatedKeys.length, RECONNECT_QUERY_KEYS.length);
    for (const key of RECONNECT_QUERY_KEYS) {
      assert.ok(
        invalidatedKeys.includes(key),
        `Expected ${JSON.stringify(key)} to be invalidated`
      );
    }

    unsub();
  });

  void it("startWithRetry requests stateSnapshot and triggers onReconnected on reconnection even when coldStartRetryCount is 0", async () => {
    let snapshotRequested = false;
    let reconnectedConnectionId: string | undefined;

    const mockConn = {
      state: signalR.HubConnectionState.Disconnected,
      connectionId: "test-conn-456",
      start: async () => {
        mockConn.state = signalR.HubConnectionState.Connected;
      },
      invoke: async (method: string) => {
        if (method === "RequestStateSnapshot") {
          snapshotRequested = true;
          return null;
        }
        return null;
      },
      on: () => {},
      off: () => {},
      onreconnected: () => {},
      onreconnecting: () => {},
      onclose: () => {},
    };

    const originalConn = (
      signalRManager as unknown as { connection: unknown }
    ).connection;
    (signalRManager as unknown as { connection: unknown }).connection =
      mockConn;
    (signalRManager as unknown as { isStarting: boolean }).isStarting = false;
    (signalRManager as unknown as { isStopped: boolean }).isStopped = false;
    (
      signalRManager as unknown as { coldStartRetryCount: number }
    ).coldStartRetryCount = 0;

    const unsub = signalRManager.onReconnected((id) => {
      reconnectedConnectionId = id;
    });

    try {
      await signalRManager.startWithRetry();

      assert.equal(
        snapshotRequested,
        true,
        "requestStateSnapshot should be called on reconnection"
      );
      assert.equal(
        reconnectedConnectionId,
        "test-conn-456",
        "notifyReconnected should be called on reconnection even with coldStartRetryCount = 0"
      );
    } finally {
      unsub();
      (signalRManager as unknown as { connection: unknown }).connection =
        originalConn;
    }
  });
});

void describe("patchTorrentPoster cached lists", () => {
  void it("preserves the cached list when no torrent needs an update", () => {
    const client = new QueryClient();
    try {
      const original = [null, "unknown", { id: 1, posterUrl: "/old" }, { id: 2, posterUrl: "/new" }];
      client.setQueryData(["torrents"], original);
      client.setQueryData(["torrents", "empty"], []);
      client.setQueryData(["torrents", "same"], [{ id: 2, posterUrl: "/new" }]);
      const empty = client.getQueryData(["torrents", "empty"]);
      const same = client.getQueryData(["torrents", "same"]);

      patchTorrentPoster(client, { torrentId: 99, posterUrl: "/new" });
      assert.equal(client.getQueryData(["torrents"]), original);

      patchTorrentPoster(client, { torrentId: 2, posterUrl: "/new" });
      assert.equal(client.getQueryData(["torrents", "empty"]), empty);
      assert.equal(client.getQueryData(["torrents", "same"]), same);
    } finally {
      client.clear();
    }
  });

  void it("updates matching torrents without changing the original list", () => {
    const client = new QueryClient();
    try {
      const unchanged = { id: 1, posterUrl: "/one" };
      const target = { id: 2, posterUrl: "/old", name: "Example" };
      const original = [null, unchanged, target];
      client.setQueryData(["torrents"], original);

      patchTorrentPoster(client, { torrentId: 2, posterUrl: "/new" });

      const updated = client.getQueryData<unknown[]>(["torrents"]);
      assert.notEqual(updated, original);
      assert.deepEqual(updated, [null, unchanged, { id: 2, posterUrl: "/new", name: "Example" }]);
      assert.ok(updated);
      assert.equal(updated[1], unchanged);
      assert.equal(target.posterUrl, "/old");
    } finally {
      client.clear();
    }
  });
});

void describe("signalRManager stateSnapshot events", () => {
  void it("forwards initial, reconnect, and empty snapshots to subscribers", async () => {
    const prototype = signalR.HubConnection.prototype;
    const originalOn = Object.getOwnPropertyDescriptor(prototype, "on");
    const originalConnection: unknown = Reflect.get(signalRManager, "connection");
    const handlers = new Map<string, (payload: unknown) => void>();
    const received: StateSnapshot[] = [];
    const unsubscribe = signalRManager.onStateSnapshot((snapshot) => {
      received.push(snapshot);
    });

    try {
      Reflect.set(signalRManager, "connection", null);
      Object.defineProperty(prototype, "on", {
        configurable: true,
        writable: true,
        value: function (this: signalR.HubConnection, name: string, handler: (payload: unknown) => void) {
          handlers.set(name, handler);
        },
      });
      const originalBase = Object.getOwnPropertyDescriptor(window, "Leecharr");
      let connection: signalR.HubConnection;
      try {
        Object.defineProperty(window, "Leecharr", {
          configurable: true,
          writable: true,
          value: { urlBase: "http://localhost:3000" },
        });
        connection = signalRManager.ensureConnection();
      } finally {
        if (originalBase) Object.defineProperty(window, "Leecharr", originalBase);
        else Reflect.deleteProperty(window, "Leecharr");
      }
      Object.defineProperty(prototype, "on", originalOn ?? {
        configurable: true,
        writable: true,
        value: () => {},
      });

      const invokeResponses: Array<StateSnapshot | null> = [];
      Object.defineProperty(connection, "state", {
        configurable: true,
        get: () => signalR.HubConnectionState.Connected,
      });
      Object.defineProperty(connection, "invoke", {
        configurable: true,
        value: (method: string) => {
          if (method === "RequestStateSnapshot") {
            return Promise.resolve(invokeResponses.shift() ?? null);
          }
          return Promise.resolve(null);
        },
      });

      const handler = handlers.get("stateSnapshot");
      assert.ok(handler, "stateSnapshot handler must be registered");

      const initial: StateSnapshot = {
        torrents: [{
          id: 1,
          name: "Example",
          status: "Downloading",
          progress: 0.5,
          downloadSpeed: 100,
          uploadSpeed: 20,
          eta: 30,
          size: 1000,
          totalSize: 1000,
          active: true,
        }],
        downloadSpeed: 100,
        uploadSpeed: 20,
        activeCount: 1,
        totalCount: 1,
        timestampUtc: "2026-01-01T00:00:00Z",
      };
      const empty: StateSnapshot = {
        torrents: [],
        downloadSpeed: 0,
        uploadSpeed: 0,
        activeCount: 0,
        totalCount: 0,
        timestampUtc: "2026-01-01T00:01:00Z",
      };

      handler(initial);
      handler(empty);
      assert.deepEqual(received, [initial, empty]);

      invokeResponses.push(initial);
      assert.equal(await signalRManager.requestStateSnapshot(), initial);
      assert.deepEqual(received, [initial, empty, initial]);

      invokeResponses.push(null);
      assert.equal(await signalRManager.requestStateSnapshot(), null);
      assert.deepEqual(received, [initial, empty, initial]);

      unsubscribe();
      handler(initial);
      assert.equal(received.length, 3);
    } finally {
      if (originalOn) Object.defineProperty(prototype, "on", originalOn);
      else Reflect.deleteProperty(prototype, "on");
      unsubscribe();
      Reflect.set(signalRManager, "connection", originalConnection);
    }
  });
});
