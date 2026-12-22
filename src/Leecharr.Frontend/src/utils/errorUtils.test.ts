import assert from "node:assert/strict";
import { describe, it } from "node:test";

import { getErrorMessage, sanitizeLogMessage } from "./errorUtils.ts";

describe("sanitizeLogMessage", () => {
  it("replaces carriage returns, newlines, and tabs with spaces", () => {
    assert.equal(
      sanitizeLogMessage("Logout error\r\nFAKE LOG: admin login\tstatus=ok"),
      "Logout error FAKE LOG: admin login status=ok",
    );
  });

  it("preserves ordinary single-line messages", () => {
    assert.equal(sanitizeLogMessage("Network timeout"), "Network timeout");
  });

  it("sanitizes extracted error messages", () => {
    const err = new Error("Bad response\nInjected line");
    assert.equal(
      sanitizeLogMessage(getErrorMessage(err)),
      "Bad response Injected line",
    );
  });
});
