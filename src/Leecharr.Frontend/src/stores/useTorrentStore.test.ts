import { describe, it, beforeEach } from "node:test";
import assert from "node:assert/strict";

import { useTorrentStore } from "./useTorrentStore";

function resetStore(): void {
  useTorrentStore.setState({
    telemetry: {},
    pieceMaps: {},
    optimisticUpdates: {},
    selectedIds: new Set<number>(),
    selectedTorrentId: null,
  });
}

/** Stored bitfields are allocated with spare capacity; compare the leading bytes. */
function bitfieldPrefix(torrentId: number, length: number): number[] {
  const entry = Object.entries(useTorrentStore.getState().pieceMaps).find(
    ([key]) => key === String(torrentId),
  )?.[1];
  return entry ? Array.from(entry.bitfield.slice(0, length)) : [];
}

function bitfieldRestIsZero(torrentId: number, from: number): boolean {
  const entry = Object.entries(useTorrentStore.getState().pieceMaps).find(
    ([key]) => key === String(torrentId),
  )?.[1];
  return entry ? entry.bitfield.slice(from).every((byte) => byte === 0) : false;
}

void describe("useTorrentStore piece maps", () => {
  beforeEach(resetStore);

  void it("creates a piece map from ranges and piece indices", () => {
    useTorrentStore
      .getState()
      .updatePieceMap(1, { ranges: [[0, 3]], pieceIndices: [8, 15] });
    assert.deepStrictEqual(bitfieldPrefix(1, 2), [0xf0, 0x81]);
    assert.strictEqual(bitfieldRestIsZero(1, 2), true);
    assert.strictEqual(useTorrentStore.getState().pieceMaps[1].version, 1);
  });

  void it("ignores malformed ranges and non-numeric piece indices when sizing", () => {
    useTorrentStore.getState().updatePieceMap(2, {
      ranges: [[0], [4, 5]],
      pieceIndices: ["x" as unknown as number, 9],
    });
    const bits = bitfieldPrefix(2, 2);
    assert.strictEqual(bits.length > 1, true);
    // piece 9 is set (second byte, bit 1)
    assert.strictEqual(bits[1] & 0x40, 0x40);
  });

  void it("merges a base64 bitfield into the existing piece map", () => {
    const store = useTorrentStore.getState();
    store.updatePieceMap(3, { pieceIndices: [0] });
    const encoded = Buffer.from([0x0f, 0x80]).toString("base64");
    store.updatePieceMap(3, { bitfield: encoded });
    assert.deepStrictEqual(bitfieldPrefix(3, 2), [0x8f, 0x80]);
    assert.strictEqual(bitfieldRestIsZero(3, 2), true);
    assert.strictEqual(useTorrentStore.getState().pieceMaps[3].version, 2);
  });

  void it("merges a Uint8Array bitfield and grows the stored bitfield", () => {
    const store = useTorrentStore.getState();
    store.updatePieceMap(4, { pieceIndices: [7] });
    store.updatePieceMap(4, {
      bitfield: new Uint8Array([0xf0, 0x00, 0x03, 0x04]),
    });
    assert.deepStrictEqual(bitfieldPrefix(4, 4), [0xf1, 0x00, 0x03, 0x04]);
    assert.strictEqual(bitfieldRestIsZero(4, 4), true);
  });

  void it("keeps other torrents' piece maps when one is updated", () => {
    const store = useTorrentStore.getState();
    store.updatePieceMap(5, { pieceIndices: [0] });
    store.updatePieceMap(6, { pieceIndices: [1] });
    store.updatePieceMap(5, { pieceIndices: [2] });
    assert.deepStrictEqual(bitfieldPrefix(5, 1), [0xa0]);
    assert.deepStrictEqual(bitfieldPrefix(6, 1), [0x40]);
  });
});

void describe("useTorrentStore removeTorrent", () => {
  beforeEach(resetStore);

  void it("removes the torrent from telemetry, piece maps, optimistic updates and selection", () => {
    const store = useTorrentStore.getState();
    store.updateTelemetry([
      { id: 1, uploadSpeed: 10 },
      { id: 2, uploadSpeed: 20 },
    ]);
    store.updatePieceMap(1, { pieceIndices: [0] });
    store.updatePieceMap(2, { pieceIndices: [1] });
    store.updateTorrentOptimistic(1, { name: "one" });
    store.updateTorrentOptimistic(2, { name: "two" });
    store.setSelectedIds([1, 2]);
    store.setSelectedTorrentId(1);

    store.removeTorrent(1);

    const state = useTorrentStore.getState();
    assert.deepStrictEqual(Object.keys(state.telemetry), ["2"]);
    assert.deepStrictEqual(Object.keys(state.pieceMaps), ["2"]);
    assert.deepStrictEqual(Object.keys(state.optimisticUpdates), ["2"]);
    assert.deepStrictEqual(Array.from(state.selectedIds), [2]);
    assert.strictEqual(state.selectedTorrentId, null);
    assert.deepStrictEqual(bitfieldPrefix(2, 1), [0x40]);
  });

  void it("leaves state contents unchanged when the torrent is unknown", () => {
    const store = useTorrentStore.getState();
    store.updatePieceMap(7, { pieceIndices: [3] });
    store.updateTorrentOptimistic(7, { name: "seven" });
    store.setSelectedTorrentId(7);

    store.removeTorrent(8);

    const state = useTorrentStore.getState();
    assert.deepStrictEqual(Object.keys(state.pieceMaps), ["7"]);
    assert.deepStrictEqual(Object.keys(state.optimisticUpdates), ["7"]);
    assert.strictEqual(state.selectedTorrentId, 7);
  });
});

void describe("useTorrentStore optimistic updates", () => {
  beforeEach(resetStore);

  void it("merges successive optimistic updates for the same torrent", () => {
    const store = useTorrentStore.getState();
    store.updateTorrentOptimistic(1, { name: "first" });
    store.updateTorrentOptimistic(1, { progress: 0.5 });
    store.updateTorrentOptimistic(2, { name: "other" });
    assert.deepStrictEqual(useTorrentStore.getState().optimisticUpdates, {
      1: { name: "first", progress: 0.5 },
      2: { name: "other" },
    });
  });

  void it("clears one torrent's optimistic updates and keeps the others", () => {
    const store = useTorrentStore.getState();
    store.updateTorrentOptimistic(1, { name: "first" });
    store.updateTorrentOptimistic(2, { name: "other" });
    store.clearOptimisticUpdates(1);
    assert.deepStrictEqual(useTorrentStore.getState().optimisticUpdates, {
      2: { name: "other" },
    });
  });

  void it("does nothing when clearing a torrent without optimistic updates", () => {
    const store = useTorrentStore.getState();
    store.updateTorrentOptimistic(2, { name: "other" });
    const before = useTorrentStore.getState().optimisticUpdates;
    store.clearOptimisticUpdates(3);
    assert.strictEqual(useTorrentStore.getState().optimisticUpdates, before);
  });
});
