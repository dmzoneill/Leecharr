import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { TimeoutError, withTimeout } from "./asyncTimeout";

void describe("withTimeout", () => {
  void it("resolves the underlying promise before the timeout", async () => {
    const result = await withTimeout(Promise.resolve("complete"), 50);
    assert.strictEqual(result, "complete");
  });

  void it("rejects with TimeoutError when the operation exceeds the timeout", async () => {
    await assert.rejects(
      withTimeout(
        new Promise<string>(() => {
          // Intentionally unresolved to exercise the timeout path.
        }),
        5,
        "announce timed out",
      ),
      (error: unknown) =>
        error instanceof TimeoutError && error.message === "announce timed out",
    );
  });

  void it("preserves an underlying rejection", async () => {
    const error = new Error("request failed");
    await assert.rejects(withTimeout(Promise.reject(error), 50), error);
  });
});
