import { describe, it } from "node:test";
import assert from "node:assert/strict";
import {
  shouldAcceptToast,
  toastDedupeKey,
  TOAST_DEDUP_WINDOW_MS,
} from "./toastDedupe";

void describe("shouldAcceptToast", () => {
  void it("accepts the first identical message and drops repeats inside the window", () => {
    const recent = new Map<string, number>();
    const now = 5_000;
    assert.equal(
      shouldAcceptToast(recent, "Torrent removed", "info", now),
      true,
    );
    assert.equal(
      shouldAcceptToast(recent, "Torrent removed", "info", now + 1),
      false,
    );
    assert.equal(
      shouldAcceptToast(
        recent,
        "Torrent removed",
        "info",
        now + TOAST_DEDUP_WINDOW_MS - 1,
      ),
      false,
    );
    assert.equal(
      shouldAcceptToast(
        recent,
        "Torrent removed",
        "info",
        now + TOAST_DEDUP_WINDOW_MS,
      ),
      true,
    );
  });

  void it("does not collapse different messages or types", () => {
    const recent = new Map<string, number>();
    const now = 8_000;
    assert.equal(
      shouldAcceptToast(recent, "Torrent removed", "info", now),
      true,
    );
    assert.equal(
      shouldAcceptToast(recent, "Torrent added", "info", now),
      true,
    );
    assert.equal(
      shouldAcceptToast(recent, "Torrent removed", "error", now),
      true,
    );
    assert.equal(
      toastDedupeKey("Torrent removed", "info"),
      "info:Torrent removed",
    );
  });
});
