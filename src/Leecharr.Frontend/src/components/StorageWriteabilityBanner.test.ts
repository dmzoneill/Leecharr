import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { isStorageWriteabilityIssue } from "./StorageWriteabilityBanner";

void describe("StorageWriteabilityBanner", () => {
  void it("recognizes a download storage error", () => {
    assert.strictEqual(
      isStorageWriteabilityIssue({
        source: "DownloadStoragePermissions",
        type: "Error",
        message: "Download storage is not writable: '/downloads'",
      }),
      true,
    );
  });

  void it("recognizes numeric warning and error health values", () => {
    assert.strictEqual(
      isStorageWriteabilityIssue({
        source: "downloadstoragepermissions",
        type: 2,
        message: "Permission denied",
      }),
      true,
    );
    assert.strictEqual(
      isStorageWriteabilityIssue({
        source: "DownloadStoragePermissions",
        type: 3,
        message: "Permission denied",
      }),
      true,
    );
  });

  void it("ignores healthy, unrelated, and empty checks", () => {
    assert.strictEqual(
      isStorageWriteabilityIssue({
        source: "DownloadStoragePermissions",
        type: "Ok",
        message: "Writable",
      }),
      false,
    );
    assert.strictEqual(
      isStorageWriteabilityIssue({
        source: "Database",
        type: "Error",
        message: "Database unavailable",
      }),
      false,
    );
    assert.strictEqual(
      isStorageWriteabilityIssue({
        source: "DownloadStoragePermissions",
        type: "Error",
        message: "   ",
      }),
      false,
    );
  });
});
