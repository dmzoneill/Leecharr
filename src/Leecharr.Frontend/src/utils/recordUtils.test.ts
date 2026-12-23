import { describe, it } from "node:test";
import assert from "node:assert/strict";

import { ownValue, withoutKey } from "./recordUtils";

void describe("ownValue", () => {
  void it("returns own values by numeric or string key", () => {
    const record: Record<number, { version: number }> = { 7: { version: 2 } };
    assert.deepStrictEqual(ownValue(record, 7), { version: 2 });
    assert.deepStrictEqual(ownValue(record, "7"), { version: 2 });
  });

  void it("returns undefined for missing keys", () => {
    const record: Record<number, number> = { 1: 10 };
    assert.strictEqual(ownValue(record, 2), undefined);
  });

  void it("ignores inherited prototype properties", () => {
    const record: Record<string, number> = {};
    assert.strictEqual(ownValue(record, "constructor"), undefined);
    assert.strictEqual(ownValue(record, "toString"), undefined);
  });
});

void describe("withoutKey", () => {
  void it("removes the matching entry and keeps the rest", () => {
    const record: Record<number, string> = { 1: "a", 2: "b", 3: "c" };
    assert.deepStrictEqual(withoutKey(record, 2), { 1: "a", 3: "c" });
  });

  void it("does not mutate the source record", () => {
    const record: Record<number, string> = { 1: "a", 2: "b" };
    withoutKey(record, 1);
    assert.deepStrictEqual(record, { 1: "a", 2: "b" });
  });

  void it("returns a copy when the key is absent", () => {
    const record: Record<number, string> = { 4: "d" };
    const result = withoutKey(record, 9);
    assert.deepStrictEqual(result, { 4: "d" });
    assert.notStrictEqual(result, record);
  });
});
