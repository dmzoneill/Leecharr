import { describe, it } from "node:test";
import assert from "node:assert/strict";
import {
  computeRangeSelection,
  computeTorrentListClickSelection,
} from "./torrentListSelection";

const torrentIds = [10, 20, 30, 40, 50];

void describe("computeRangeSelection", () => {
  void it("selects the inclusive forward range", () => {
    assert.deepEqual(computeRangeSelection(torrentIds, 1, 3), [20, 30, 40]);
  });

  void it("selects the inclusive backward range", () => {
    assert.deepEqual(computeRangeSelection(torrentIds, 4, 2), [30, 40, 50]);
  });
});

void describe("computeTorrentListClickSelection", () => {
  void it("plain click replaces the selection with the clicked torrent", () => {
    const result = computeTorrentListClickSelection({
      torrentIds,
      clickedIndex: 2,
      selectedIds: new Set([10, 50]),
      anchorIndex: 0,
      shiftKey: false,
      ctrlKey: false,
      metaKey: false,
    });
    assert.deepEqual(result.selectedIds, [30]);
    assert.equal(result.anchorIndex, 2);
  });

  void it("Ctrl click toggles without dropping the rest of the selection", () => {
    const result = computeTorrentListClickSelection({
      torrentIds,
      clickedIndex: 4,
      selectedIds: new Set([10]),
      anchorIndex: 0,
      shiftKey: false,
      ctrlKey: true,
      metaKey: false,
    });
    assert.deepEqual(result.selectedIds, [10, 50]);
    assert.equal(result.anchorIndex, 4);
  });

  void it("Shift click selects every torrent between the anchor and the clicked row", () => {
    const afterFirst = computeTorrentListClickSelection({
      torrentIds,
      clickedIndex: 0,
      selectedIds: new Set(),
      anchorIndex: null,
      shiftKey: false,
      ctrlKey: false,
      metaKey: false,
    });
    const afterRange = computeTorrentListClickSelection({
      torrentIds,
      clickedIndex: 4,
      selectedIds: new Set(afterFirst.selectedIds),
      anchorIndex: afterFirst.anchorIndex,
      shiftKey: true,
      ctrlKey: false,
      metaKey: false,
    });
    assert.deepEqual(afterRange.selectedIds, [10, 20, 30, 40, 50]);
  });

  void it("Shift-click selects the full range even if Ctrl is also held", () => {
    const afterFirst = computeTorrentListClickSelection({
      torrentIds,
      clickedIndex: 0,
      selectedIds: new Set(),
      anchorIndex: null,
      shiftKey: false,
      ctrlKey: false,
      metaKey: false,
    });
    assert.deepEqual(afterFirst.selectedIds, [10]);

    const afterRange = computeTorrentListClickSelection({
      torrentIds,
      clickedIndex: 4,
      selectedIds: new Set(afterFirst.selectedIds),
      anchorIndex: afterFirst.anchorIndex,
      shiftKey: true,
      ctrlKey: true,
      metaKey: false,
    });
    assert.deepEqual(afterRange.selectedIds, [10, 20, 30, 40, 50]);
    assert.equal(afterRange.anchorIndex, 0);
  });

  void it("Shift-click replaces a disjoint selection with the anchored range", () => {
    const result = computeTorrentListClickSelection({
      torrentIds,
      clickedIndex: 3,
      selectedIds: new Set([10, 50]),
      anchorIndex: 1,
      shiftKey: true,
      ctrlKey: false,
      metaKey: false,
    });
    assert.deepEqual(result.selectedIds, [20, 30, 40]);
    assert.equal(result.anchorIndex, 1);
  });
});
