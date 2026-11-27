import { describe, it } from "node:test";
import assert from "node:assert/strict";
import {
  uniqueSignalRListenerEvents,
  createRecentKeyGate,
} from "./signalRListeners";

void describe("uniqueSignalRListenerEvents", () => {
  void it("drops camelCase aliases that collide with PascalCase after SignalR lowercasing", () => {
    const unique = uniqueSignalRListenerEvents([
      "TorrentDeleted",
      "torrent_deleted",
      "torrentDeleted",
    ]);
    assert.deepEqual(unique, ["TorrentDeleted", "torrent_deleted"]);
  });

  void it("keeps one listener per case-insensitive name", () => {
    const unique = uniqueSignalRListenerEvents([
      "TorrentAdded",
      "torrent_added",
      "torrentAdded",
      "TorrentDeleted",
      "torrent_deleted",
      "torrentDeleted",
      "speedscheduleAdded",
      "SpeedScheduleAdded",
    ]);
    const lower = unique.map((name) => name.toLowerCase());
    assert.equal(new Set(lower).size, lower.length);
    assert.deepEqual(unique, [
      "TorrentAdded",
      "torrent_added",
      "TorrentDeleted",
      "torrent_deleted",
      "speedscheduleAdded",
    ]);
  });
});

void describe("createRecentKeyGate", () => {
  void it("allows the first torrent-removed toast and suppresses the SignalR alias fanout", () => {
    const allowToast = createRecentKeyGate(1000);
    const now = 1_000_000;
    assert.equal(allowToast("torrent-removed", now), true);
    assert.equal(allowToast("torrent-removed", now + 1), false);
    assert.equal(allowToast("torrent-removed", now + 999), false);
    assert.equal(allowToast("torrent-removed", now + 1000), true);
  });

  void it("collapses many per-torrent deletes into one toast window", () => {
    const allowToast = createRecentKeyGate(1000);
    const now = 2_000_000;
    assert.equal(allowToast("torrent-removed", now), true);
    for (let i = 1; i < 200; i++) {
      assert.equal(allowToast("torrent-removed", now + i), false);
    }
  });
});
