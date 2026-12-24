import { describe, it, afterEach } from "node:test";
import assert from "node:assert/strict";
import {
  updateTorrentCategory,
  getPackageExportUrl,
  buildMagnetLink,
  getEffectiveTorrents,
  getQueueControlState,
} from "./TorrentContextMenu";
import { copyToClipboard } from "../utils/clipboard";
import type { Torrent } from "../api/types";

function createMockTorrent(overrides: Partial<Torrent> = {}): Torrent {
  return {
    id: 1,
    name: "Sample Torrent",
    infoHash: "0123456789abcdef0123456789abcdef01234567",
    totalSize: 1000000,
    pieceCount: 100,
    pieceLength: 10000,
    comment: null,
    createdBy: null,
    creationDate: null,
    isPrivate: false,
    status: "seeding",
    uploaded: 500,
    downloaded: 1000,
    ratio: 0.5,
    progress: 100,
    seeders: 5,
    leechers: 2,
    trackerUrl: "http://tracker.example.com/announce",
    sourcePath: null,
    dateAdded: "2026-01-01T00:00:00Z",
    lastActive: null,
    priority: 1,
    uploadLimit: 0,
    downloadLimit: 0,
    initialSeeding: false,
    forceStart: false,
    label: "tag1, tag2",
    sequentialDownload: false,
    announceInterval: 1800,
    nextUpdate: 1800,
    sessionUploaded: 0,
    sessionDownloaded: 0,
    smallTorrentLimit: 0,
    threshold: 0,
    uploadSpeed: 0,
    downloadSpeed: 0,
    active: true,
    availability: 1,
    eta: 0,
    sortOrder: 0,
    forceCompleted: false,
    category: "initial-category",
    ...overrides,
  };
}

void describe("TorrentContextMenu (#1008)", () => {
  void describe("multi-selection and queue controls", () => {
    void it("uses all selected torrents for batch context-menu actions", () => {
      const clicked = createMockTorrent({ id: 1 });
      const selected = [
        clicked,
        createMockTorrent({ id: 2 }),
        createMockTorrent({ id: 3 }),
      ];

      assert.deepStrictEqual(
        getEffectiveTorrents(clicked, selected).map((torrent) => torrent.id),
        [1, 2, 3],
      );
    });

    void it("falls back to the clicked torrent for a single selection", () => {
      const clicked = createMockTorrent({ id: 7 });
      const selected = [createMockTorrent({ id: 8 })];

      assert.deepStrictEqual(
        getEffectiveTorrents(clicked, selected).map((torrent) => torrent.id),
        [7],
      );
    });

    void it("disables queue controls and exposes the manual-order tooltip", () => {
      assert.deepStrictEqual(
        getQueueControlState("Automatic", "Enable manual ordering", "Move Up"),
        { disabled: true, title: "Enable manual ordering" },
      );
      assert.deepStrictEqual(
        getQueueControlState(undefined, "Enable manual ordering", "Move Up"),
        { disabled: true, title: "Enable manual ordering" },
      );
    });

    void it("enables queue controls for manual ordering", () => {
      assert.deepStrictEqual(
        getQueueControlState("MANUAL", "Enable manual ordering", "Move Up"),
        { disabled: false, title: "Move Up" },
      );
    });
  });

  void describe("updateTorrentCategory", () => {
    void it("updates category while preserving existing label / tags", () => {
      const torrent = createMockTorrent({
        category: "old-category",
        label: "important-tag, high-priority",
      });

      const updated = updateTorrentCategory(torrent, "movies");

      assert.strictEqual(updated.category, "movies");
      assert.strictEqual(updated.label, "important-tag, high-priority");
      assert.strictEqual(updated.id, torrent.id);
      assert.strictEqual(updated.name, torrent.name);
    });

    void it("trims whitespace from category without clobbering label", () => {
      const torrent = createMockTorrent({
        label: "preserve-me",
      });

      const updated = updateTorrentCategory(torrent, "   tv-series   ");

      assert.strictEqual(updated.category, "tv-series");
      assert.strictEqual(updated.label, "preserve-me");
    });

    void it("clearing category preserves existing tags", () => {
      const torrent = createMockTorrent({
        category: "movies",
        label: "tagA, tagB",
      });

      const updated = updateTorrentCategory(torrent, "");

      assert.strictEqual(updated.category, "");
      assert.strictEqual(updated.label, "tagA, tagB");
    });
  });

  void describe("getPackageExportUrl", () => {
    const originalWindow = globalThis.window;

    afterEach(() => {
      globalThis.window = originalWindow;
    });

    void it("generates correct export URL without urlBase", () => {
      (globalThis as unknown as { window: unknown }).window = {
        Leecharr: { urlBase: "" },
      };
      const url = getPackageExportUrl([1, 2, 3]);
      assert.strictEqual(url, "/api/v1/packages/export?torrentIds=1,2,3");
    });

    void it("prefixes export URL with getUrlBase() when running on reverse proxy subpath", () => {
      (globalThis as unknown as { window: unknown }).window = {
        Leecharr: { urlBase: "/leecharr" },
      };
      const url = getPackageExportUrl([42]);
      assert.strictEqual(url, "/leecharr/api/v1/packages/export?torrentIds=42");
    });

    void it("handles trailing slashes in urlBase correctly", () => {
      (globalThis as unknown as { window: unknown }).window = {
        Leecharr: { urlBase: "/subpath/" },
      };
      const url = getPackageExportUrl([10, 20]);
      assert.strictEqual(
        url,
        "/subpath/api/v1/packages/export?torrentIds=10,20",
      );
    });
  });

  void describe("buildMagnetLink", () => {
    void it("creates standard 40-char v1 magnet link", () => {
      const torrent = createMockTorrent({
        name: "Test Linux ISO",
        infoHash: "da39a3ee5e6b4b0d3255bfef95601890afd80709",
        trackerUrl: "udp://tracker.openbittorrent.com:80",
      });
      const magnet = buildMagnetLink(torrent);
      assert.ok(
        magnet.startsWith(
          "magnet:?xt=urn:btih:da39a3ee5e6b4b0d3255bfef95601890afd80709",
        ),
      );
      assert.ok(magnet.includes("dn=Test%20Linux%20ISO"));
      assert.ok(
        magnet.includes("tr=udp%3A%2F%2Ftracker.openbittorrent.com%3A80"),
      );
    });
  });

  void describe("copyToClipboard safe fallback", () => {
    void it("does not throw when navigator.clipboard is undefined (HTTP LAN context)", async () => {
      const originalDescriptor = Object.getOwnPropertyDescriptor(globalThis, "navigator");
      try {
        // Simulate non-secure HTTP context where navigator.clipboard is undefined
        Object.defineProperty(globalThis, "navigator", {
          value: {},
          configurable: true,
          writable: true,
        });
        // Should safely return without throwing unhandled TypeError
        const result = await copyToClipboard("test-content");
        assert.strictEqual(typeof result, "boolean");
      } finally {
        if (originalDescriptor) {
          Object.defineProperty(globalThis, "navigator", originalDescriptor);
        } else {
          delete (globalThis as unknown as { navigator?: unknown }).navigator;
        }
      }
    });
  });
});
