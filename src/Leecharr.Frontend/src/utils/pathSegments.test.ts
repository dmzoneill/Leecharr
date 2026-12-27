import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { getPathSegments } from "./pathSegments";

void describe("getPathSegments", () => {
  void it("returns an empty array for empty, undefined, or whitespace paths", () => {
    assert.deepEqual(getPathSegments(""), []);
    assert.deepEqual(getPathSegments(undefined as unknown as string), []);
    assert.deepEqual(getPathSegments("/"), []);
  });

  void describe("Unix paths", () => {
    void it("parses single folder path", () => {
      const segments = getPathSegments("/downloads");
      assert.deepEqual(segments, [
        { label: "downloads", fullPath: "/downloads" },
      ]);
    });

    void it("parses multi-level Unix paths cumulatively", () => {
      const segments = getPathSegments("/downloads/media/movies");
      assert.deepEqual(segments, [
        { label: "downloads", fullPath: "/downloads" },
        { label: "media", fullPath: "/downloads/media" },
        { label: "movies", fullPath: "/downloads/media/movies" },
      ]);
    });

    void it("handles trailing and consecutive slashes", () => {
      const segments = getPathSegments("//downloads///media//");
      assert.deepEqual(segments, [
        { label: "downloads", fullPath: "/downloads" },
        { label: "media", fullPath: "/downloads/media" },
      ]);
    });
  });

  void describe("Windows paths", () => {
    void it("parses Windows drive root", () => {
      assert.deepEqual(getPathSegments("C:\\"), [
        { label: "C:", fullPath: "C:/" },
      ]);
      assert.deepEqual(getPathSegments("C:"), [
        { label: "C:", fullPath: "C:/" },
      ]);
      assert.deepEqual(getPathSegments("D:/"), [
        { label: "D:", fullPath: "D:/" },
      ]);
    });

    void it("parses backslash-separated Windows paths cleanly", () => {
      const segments = getPathSegments("C:\\Downloads\\Media");
      assert.deepEqual(segments, [
        { label: "C:", fullPath: "C:/" },
        { label: "Downloads", fullPath: "C:/Downloads" },
        { label: "Media", fullPath: "C:/Downloads/Media" },
      ]);
    });

    void it("parses deep Windows paths without prepending leading slash", () => {
      const segments = getPathSegments("E:\\Torrents\\Complete\\TV\\Season 1");
      assert.deepEqual(segments, [
        { label: "E:", fullPath: "E:/" },
        { label: "Torrents", fullPath: "E:/Torrents" },
        { label: "Complete", fullPath: "E:/Torrents/Complete" },
        { label: "TV", fullPath: "E:/Torrents/Complete/TV" },
        { label: "Season 1", fullPath: "E:/Torrents/Complete/TV/Season 1" },
      ]);
    });

    void it("handles mixed forward and backward slashes on Windows", () => {
      const segments = getPathSegments("C:\\Downloads/Media\\Sub");
      assert.deepEqual(segments, [
        { label: "C:", fullPath: "C:/" },
        { label: "Downloads", fullPath: "C:/Downloads" },
        { label: "Media", fullPath: "C:/Downloads/Media" },
        { label: "Sub", fullPath: "C:/Downloads/Media/Sub" },
      ]);
    });

    void it("handles Windows paths with trailing backslashes", () => {
      const segments = getPathSegments("F:\\Data\\Backup\\");
      assert.deepEqual(segments, [
        { label: "F:", fullPath: "F:/" },
        { label: "Data", fullPath: "F:/Data" },
        { label: "Backup", fullPath: "F:/Data/Backup" },
      ]);
    });
  });
});

import { sanitizeErrorMessage } from "./analytics";

void describe("sanitizeErrorMessage path redaction", () => {
  const B = String.fromCharCode(92);

  void it("returns Unknown error for empty or non-string input", () => {
    assert.equal(sanitizeErrorMessage(""), "Unknown error");
    assert.equal(
      sanitizeErrorMessage(null as unknown as string),
      "Unknown error",
    );
    assert.equal(
      sanitizeErrorMessage(undefined as unknown as string),
      "Unknown error",
    );
  });

  void it("redacts unix paths with two or more segments", () => {
    assert.equal(
      sanitizeErrorMessage("failed /home/user/file.txt here"),
      "failed [PATH] here",
    );
    assert.equal(sanitizeErrorMessage("/a/b"), "[PATH]");
    assert.equal(sanitizeErrorMessage("a/b/c"), "a[PATH]");
    assert.equal(
      sanitizeErrorMessage("/usr/local/bin/app failed"),
      "[PATH] failed",
    );
  });

  void it("leaves a single unix segment and empty slash runs unchanged", () => {
    assert.equal(sanitizeErrorMessage("/a"), "/a");
    assert.equal(sanitizeErrorMessage("//a/b"), "/[PATH]");
    assert.equal(sanitizeErrorMessage("/a//b/c"), "/a/[PATH]");
    assert.equal(sanitizeErrorMessage("/a/b/"), "[PATH]/");
    assert.equal(sanitizeErrorMessage("/./-"), "[PATH]");
  });

  void it("redacts repeated windows drive prefixes", () => {
    assert.equal(sanitizeErrorMessage("C:" + B + "aD:" + B + "b"), "[PATH]");
    assert.equal(
      sanitizeErrorMessage("C:" + B + "Users" + B + "bob"),
      "C:" + B + "Users" + B + "bob",
    );
    assert.equal(sanitizeErrorMessage("C:" + B + "a"), "C:" + B + "a");
    assert.equal(sanitizeErrorMessage("C:" + B), "C:" + B);
  });

  void it("keeps the greedy windows split when a later drive letter is a path char", () => {
    assert.equal(
      sanitizeErrorMessage("A:" + B + "aB:" + B + "bC:" + B + "c"),
      "[PATH]:" + B + "c",
    );
    assert.equal(sanitizeErrorMessage("C:" + B + "aD:" + B + "b"), "[PATH]");
    assert.equal(sanitizeErrorMessage("xC:" + B + "aD:" + B + "b"), "x[PATH]");
  });

  void it("still redacts urls, file urls, hashes, and secrets", () => {
    assert.equal(
      sanitizeErrorMessage("see https://example.com/a/b/c now"),
      "see [URL] now",
    );
    assert.equal(sanitizeErrorMessage("file:///home/me/secret.txt"), "[PATH]");
    assert.equal(sanitizeErrorMessage("hash " + "a".repeat(32)), "hash [HASH]");
    assert.equal(
      sanitizeErrorMessage("token=secret-value"),
      "token=[REDACTED]",
    );
  });

  void it("truncates long messages to 150 characters", () => {
    const long = "x".repeat(200);
    assert.equal(sanitizeErrorMessage(long).length, 150);
  });

  void it("does not treat a lone windows drive prefix as a path run", () => {
    assert.equal(
      sanitizeErrorMessage("see C:" + B + "abc end"),
      "see C:" + B + "abc end",
    );
    assert.equal(
      sanitizeErrorMessage("C:" + B + "aD:" + B + "bE:" + B + "c"),
      "[PATH]:" + B + "c",
    );
  });
});
