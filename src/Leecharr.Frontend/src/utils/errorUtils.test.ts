import assert from "node:assert/strict";
import { describe, it } from "node:test";

import { getErrorMessage, sanitizeLogMessage } from "./errorUtils";

void describe("sanitizeLogMessage", () => {
  void it("replaces carriage returns, newlines, and tabs with spaces", () => {
    assert.strictEqual(
      sanitizeLogMessage("Logout error\r\nFAKE LOG: admin login\tstatus=ok"),
      "Logout error FAKE LOG: admin login status=ok",
    );
  });

  void it("preserves ordinary single-line messages", () => {
    assert.strictEqual(
      sanitizeLogMessage("Network timeout"),
      "Network timeout",
    );
  });

  void it("sanitizes extracted error messages", () => {
    const err = new Error("Bad response\nInjected line");
    assert.strictEqual(
      sanitizeLogMessage(getErrorMessage(err)),
      "Bad response Injected line",
    );
  });
});
