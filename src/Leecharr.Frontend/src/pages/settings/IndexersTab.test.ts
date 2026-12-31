import SharedReact from "react";
import { renderToStaticMarkup as renderSharedSettings } from "react-dom/server";
import * as SharedSettings from "./shared";
import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { parseIndexerIds, normalizeIndexerPayload } from "./IndexersTab";

void describe("IndexersTab - parseIndexerIds (#997)", () => {
  void it("parses single integer id", () => {
    assert.deepStrictEqual(parseIndexerIds("1"), [1]);
  });

  void it("parses comma-separated ids with spaces", () => {
    assert.deepStrictEqual(parseIndexerIds("1, 2, 3"), [1, 2, 3]);
  });

  void it("parses comma-separated ids without spaces", () => {
    assert.deepStrictEqual(parseIndexerIds("1,2,3"), [1, 2, 3]);
  });

  void it("handles trailing comma while typing without dropping valid ids", () => {
    assert.deepStrictEqual(parseIndexerIds("1,"), [1]);
    assert.deepStrictEqual(parseIndexerIds("1, 2,"), [1, 2]);
  });

  void it("handles leading and trailing whitespace", () => {
    assert.deepStrictEqual(parseIndexerIds("   1 ,  2 , 3   "), [1, 2, 3]);
  });

  void it("filters out invalid tokens, zeros, and negative numbers", () => {
    assert.deepStrictEqual(parseIndexerIds("0, -1, foo, 42, bar, 99"), [42, 99]);
  });

  void it("returns empty array for empty or whitespace-only input", () => {
    assert.deepStrictEqual(parseIndexerIds(""), []);
    assert.deepStrictEqual(parseIndexerIds("   "), []);
    assert.deepStrictEqual(parseIndexerIds(",,,"), []);
  });
});

void describe("IndexersTab - normalizeIndexerPayload (#988)", () => {
  void it("normalizes Prowlarr indexer payload and removes api path suffix", () => {
    const payload = normalizeIndexerPayload({
      name: "My Prowlarr",
      url: "http://localhost:9696/api/v1/",
      indexerType: "Prowlarr",
    });
    assert.strictEqual(payload.url, "http://localhost:9696");
    assert.strictEqual(payload.name, "My Prowlarr");
    assert.strictEqual(payload.implementation, "ProwlarrIndexer");
  });

  void it("sets default Prowlarr name and implementation if omitted", () => {
    const payload = normalizeIndexerPayload({
      url: "http://localhost:9696",
      indexerType: "Prowlarr",
    });
    assert.strictEqual(payload.name, "Prowlarr");
    assert.strictEqual(payload.implementation, "ProwlarrIndexer");
  });
});

void describe("Shared settings inputs with missing values", () => {
  const onChange = () => {};

  void it("renders text values and displays an empty input for undefined text", () => {
    for (const value of [undefined, "", "example"]) {
      const markup = renderSharedSettings(
        SharedReact.createElement(SharedSettings.TextInput, { label: "Name", value, onChange }),
      );
      const input = markup.split("<input")[1].split(">")[0];
      const renderedValue = input.split('value="')[1].split('"')[0];
      assert.equal(renderedValue, value === undefined ? "" : value);
    }
  });

  void it("renders select values and selects the empty option for missing values", () => {
    const options = [{ value: "a", label: "A" }, { value: "", label: "Empty" }];
    for (const value of [null, undefined, "", "a"]) {
      const markup = renderSharedSettings(
        SharedReact.createElement(SharedSettings.SelectInput, { label: "Choice", value, options, onChange }),
      );
      const expected = value === "a" ? "a" : "";
      const selected = markup.split("<option ").filter((option) => option.includes("selected"));
      assert.equal(selected.length, 1);
      assert.equal(selected[0].split('value="')[1].split('"')[0], expected);
    }
  });
});
