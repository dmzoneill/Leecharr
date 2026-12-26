import { describe, it } from "node:test";
import assert from "node:assert/strict";
import {
  getTorrentPriority,
  getTorrentPriorityBackground,
  getTorrentPriorityIndicator,
} from "./torrentPriority";

void describe("torrent priority presentation", () => {
  void it("maps priority values to accessible indicators", () => {
    assert.equal(getTorrentPriority(2), "high");
    assert.equal(getTorrentPriority(1), "normal");
    assert.equal(getTorrentPriority(0), "low");
    assert.equal(getTorrentPriorityIndicator(2), "↑");
    assert.equal(getTorrentPriorityIndicator(1), "");
    assert.equal(getTorrentPriorityIndicator(0), "↓");
  });

  void it("only adds subtle emphasis for non-normal priorities", () => {
    assert.match(getTorrentPriorityBackground(2) ?? "", /rgba/);
    assert.equal(getTorrentPriorityBackground(1), undefined);
    assert.match(getTorrentPriorityBackground(0) ?? "", /rgba/);
  });
});
