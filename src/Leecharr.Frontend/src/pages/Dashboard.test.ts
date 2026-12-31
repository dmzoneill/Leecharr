import { describe, it } from "node:test";
import assert from "node:assert/strict";
import React from "react";
import DatabaseExplorer from "./DatabaseExplorer";
import type { DatabaseQueryResult, Torrent } from "../api/types";
import {
  calculateCompletedLibrarySize,
  calculateTotalLibrarySize,
  getActiveSpeedScheduleMode,
  formatSpeedScheduleLimit,
} from "./Dashboard";

function createMockTorrent(overrides: Partial<Torrent> = {}): Torrent {
  return {
    id: 1,
    name: "Test Torrent",
    infoHash: "0123456789abcdef0123456789abcdef01234567",
    totalSize: 1024 * 1024 * 1024,
    pieceCount: 1024,
    pieceLength: 1024 * 1024,
    comment: null,
    createdBy: null,
    creationDate: null,
    isPrivate: false,
    status: "Downloading",
    uploaded: 0,
    downloaded: 0,
    ratio: 0,
    progress: 0,
    seeders: 0,
    leechers: 0,
    trackerUrl: null,
    sourcePath: null,
    dateAdded: "2026-01-01T00:00:00Z",
    lastActive: null,
    priority: 0,
    uploadLimit: 0,
    downloadLimit: 0,
    forceStart: false,
    initialSeeding: false,
    label: null,
    sequentialDownload: false,
    announceInterval: 1800,
    nextUpdate: 1800,
    sessionUploaded: 0,
    sessionDownloaded: 0,
    smallTorrentLimit: 0,
    threshold: 0,
    uploadSpeed: 0,
    downloadSpeed: 0,
    active: true,
    availability: 1,
    eta: 0,
    sortOrder: 0,
    forceCompleted: false,
    ...overrides,
  };
}

void describe("Dashboard Library Size Calculations (#994)", () => {
  void it("returns 0 for empty torrent list", () => {
    assert.strictEqual(calculateCompletedLibrarySize([]), 0);
    assert.strictEqual(calculateTotalLibrarySize([]), 0);
  });

  void it("calculates completed library size for seeding and completed torrents", () => {
    const torrents: Torrent[] = [
      createMockTorrent({
        id: 1,
        totalSize: 500_000_000,
        status: "Seeding",
        progress: 1.0,
      }),
      createMockTorrent({
        id: 2,
        totalSize: 300_000_000,
        status: "Completed",
        progress: 1.0,
      }),
      createMockTorrent({
        id: 3,
        totalSize: 200_000_000,
        status: "Downloading",
        progress: 0.4,
      }),
    ];

    assert.strictEqual(calculateCompletedLibrarySize(torrents), 800_000_000);
    assert.strictEqual(calculateTotalLibrarySize(torrents), 800_000_000);
  });

  void it("falls back to totalSize of library if no torrents are completed yet", () => {
    const torrents: Torrent[] = [
      createMockTorrent({
        id: 1,
        totalSize: 500_000_000,
        status: "Downloading",
        progress: 0.1,
      }),
      createMockTorrent({
        id: 2,
        totalSize: 300_000_000,
        status: "Downloading",
        progress: 0.2,
      }),
    ];

    assert.strictEqual(calculateCompletedLibrarySize(torrents), 0);
    assert.strictEqual(calculateTotalLibrarySize(torrents), 800_000_000);
  });

  void it("recognizes completed torrents by dateCompleted or progress >= 1", () => {
    const torrents: Torrent[] = [
      createMockTorrent({
        id: 1,
        totalSize: 400_000_000,
        status: "Paused",
        progress: 1.0,
      }),
      createMockTorrent({
        id: 2,
        totalSize: 600_000_000,
        status: "Stopped",
        progress: 0.0,
        dateCompleted: "2026-01-02T00:00:00Z",
      }),
    ];

    assert.strictEqual(calculateCompletedLibrarySize(torrents), 1_000_000_000);
    assert.strictEqual(calculateTotalLibrarySize(torrents), 1_000_000_000);
  });
});

void describe("Dashboard Speed Schedule Status Card (#992)", () => {
  void it("displays 'Paused' on active mode badge when isPaused is true", () => {
    assert.strictEqual(
      getActiveSpeedScheduleMode({ isPaused: true, isThrottled: true }),
      "Paused",
    );
    assert.strictEqual(
      getActiveSpeedScheduleMode({ isPaused: true, isThrottled: false }),
      "Paused",
    );
  });

  void it("displays 'Mode Throttled' when throttled and not paused", () => {
    assert.strictEqual(
      getActiveSpeedScheduleMode({ isPaused: false, isThrottled: true }),
      "Mode Throttled",
    );
  });

  void it("displays 'Mode Scheduled' when scheduler is enabled and not throttled/paused", () => {
    assert.strictEqual(
      getActiveSpeedScheduleMode({ isPaused: false, isThrottled: false }, true),
      "Mode Scheduled",
    );
  });

  void it("displays 'Mode Normal' when no active schedule/throttle/pause", () => {
    assert.strictEqual(
      getActiveSpeedScheduleMode(
        { isPaused: false, isThrottled: false },
        false,
      ),
      "Mode Normal",
    );
    assert.strictEqual(getActiveSpeedScheduleMode(null, false), "Mode Normal");
  });

  void it("formats speed limits as 'Paused' when direction is paused", () => {
    assert.strictEqual(formatSpeedScheduleLimit(true, 0), "Paused");
    assert.strictEqual(formatSpeedScheduleLimit(true, 1024), "Paused");
  });

  void it("formats speed limits with speed when direction is active and limit > 0", () => {
    assert.strictEqual(formatSpeedScheduleLimit(false, 2048), "2048 KB/s");
  });

  void it("formats speed limits as 'Unlimited' when direction is not paused and limit is 0 or null", () => {
    assert.strictEqual(formatSpeedScheduleLimit(false, 0), "Unlimited");
    assert.strictEqual(formatSpeedScheduleLimit(false, null), "Unlimited");
    assert.strictEqual(formatSpeedScheduleLimit(false, undefined), "Unlimited");
  });
});

interface ExplorerProps {
  children?: unknown;
  onClick?: () => void;
}

interface ExplorerElement {
  type: unknown;
  props: ExplorerProps;
}

function isExplorerElement(value: unknown): value is ExplorerElement {
  return React.isValidElement<ExplorerProps>(value);
}

function collectExplorerElements(node: unknown, found: ExplorerElement[] = []): ExplorerElement[] {
  if (Array.isArray(node)) {
    for (const child of node) collectExplorerElements(child, found);
  } else if (isExplorerElement(node)) {
    found.push(node);
    collectExplorerElements(node.props.children, found);
  }
  return found;
}

function explorerText(node: unknown): string {
  if (typeof node === "string" || typeof node === "number") return String(node);
  if (Array.isArray(node)) return node.map(explorerText).join("");
  if (isExplorerElement(node)) return explorerText(node.props.children);
  return "";
}

function reactInternals(): object {
  const value: unknown = Reflect.get(
    React,
    "__CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE",
  );
  assert.ok(typeof value === "object" && value !== null);
  return value;
}

class ExplorerHarness {
  private hooks = new Map<number, { value: unknown }>();
  private cursor = 0;
  private tree: unknown = null;

  private slot(initial: unknown) {
    const index = this.cursor++;
    let slot = this.hooks.get(index);
    if (!slot) {
      slot = { value: typeof initial === "function" ? Reflect.apply(initial, undefined, []) : initial };
      this.hooks.set(index, slot);
    }
    return slot;
  }

  render() {
    this.cursor = 0;
    const internals = reactInternals();
    const previous: unknown = Reflect.get(internals, "H");
    Reflect.set(internals, "H", {
      useState: (initial: unknown) => {
        const slot = this.slot(initial);
        return [
          slot.value,
          (next: unknown) => {
            slot.value = typeof next === "function" ? Reflect.apply(next, undefined, [slot.value]) : next;
          },
        ];
      },
      useRef: (initial: unknown) => this.slot(() => ({ current: initial })).value,
      useEffect: () => {},
      useDebugValue: () => {},
      useMemo: (factory: () => unknown) => factory(),
      useCallback: (callback: unknown) => callback,
      useSyncExternalStore: (_subscribe: unknown, getSnapshot: () => unknown) => getSnapshot(),
    });
    try {
      this.tree = DatabaseExplorer();
    } finally {
      Reflect.set(internals, "H", previous);
    }
  }

  button(label: string) {
    return collectExplorerElements(this.tree).find(
      (element) => element.type === "button" && explorerText(element).includes(label),
    );
  }

  click(label: string) {
    const button = this.button(label);
    assert.ok(button, "Missing button: " + label);
    button.props.onClick?.();
    this.render();
  }

  text() {
    return explorerText(this.tree);
  }
}

async function withExplorer(run: (explorer: ExplorerHarness, downloads: Blob[]) => Promise<void>) {
  const originals = new Map<string, PropertyDescriptor | undefined>();
  const originalFetch = globalThis.fetch;
  const originalCreate = Object.getOwnPropertyDescriptor(URL, "createObjectURL");
  const downloads: Blob[] = [];
  for (const name of ["document"]) {
    originals.set(name, Object.getOwnPropertyDescriptor(globalThis, name));
  }
  Object.defineProperty(globalThis, "document", {
    configurable: true,
    writable: true,
    value: {
      createElement: () => ({
        href: "",
        setAttribute: () => {},
        click: () => {},
      }),
      body: { appendChild: () => {}, removeChild: () => {} },
    },
  });
  URL.createObjectURL = (blob: Blob | MediaSource) => {
    assert.ok(blob instanceof Blob);
    downloads.push(blob);
    return "blob:query-export";
  };
  try {
    const explorer = new ExplorerHarness();
    explorer.render();
    explorer.click("SQL Console");
    await run(explorer, downloads);
  } finally {
    globalThis.fetch = originalFetch;
    if (originalCreate) {
      Object.defineProperty(URL, "createObjectURL", originalCreate);
    } else {
      Reflect.deleteProperty(URL, "createObjectURL");
    }
    for (const [name, descriptor] of originals) {
      if (descriptor) Object.defineProperty(globalThis, name, descriptor);
      else Reflect.deleteProperty(globalThis, name);
    }
  }
}

async function runExplorerQuery(explorer: ExplorerHarness, response: Response) {
  globalThis.fetch = () => Promise.resolve(response);
  explorer.click("Run Query");
  await new Promise((resolve) => setTimeout(resolve, 0));
  explorer.render();
}

function explorerJson(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "content-type": "application/json" },
  });
}

void describe("DatabaseExplorer CSV export", () => {
  void it("exports columns and rows as escaped CSV", async () => {
    await withExplorer(async (explorer, downloads) => {
      assert.equal(explorer.button("Export CSV"), undefined);
      await runExplorerQuery(
        explorer,
        explorerJson({
          success: true,
          executionTimeMs: 1,
          isQuery: true,
          columns: ["Name", "Count"],
          rows: [["a", 2], ['quoted "value"', null]],
          totalRows: 2,
          rowsAffected: 0,
        } satisfies DatabaseQueryResult),
      );
      explorer.click("Export CSV");
      assert.equal(downloads.length, 1);
      assert.deepEqual(
        (await downloads[0].text()).split("\n"),
        ['"Name","Count"', '"a","2"', '"quoted ""value""",""'],
      );
    });
  });

  void it("does not offer CSV export for write results, errors, or empty responses", async () => {
    await withExplorer(async (explorer, downloads) => {
      const cases = [
        {
          response: explorerJson({
            success: true,
            executionTimeMs: 1,
            isQuery: false,
            columns: [],
            rows: [],
            totalRows: 0,
            rowsAffected: 1,
            message: "Write completed",
          }),
          expected: "Write completed",
        },
        {
          response: explorerJson({
            success: false,
            executionTimeMs: 1,
            isQuery: false,
            columns: [],
            rows: [],
            totalRows: 0,
            rowsAffected: 0,
            errorMessage: "SQL query failed",
          }),
          expected: "SQL query failed",
        },
        {
          response: explorerJson({ message: "Query rejected" }, 400),
          expected: "Query rejected",
        },
      ];
      for (const item of cases) {
        await runExplorerQuery(explorer, item.response);
        assert.equal(explorer.text().includes(item.expected), true);
        assert.equal(explorer.button("Export CSV"), undefined);
      }
      await runExplorerQuery(explorer, new Response(null, { status: 204 }));
      assert.equal(explorer.button("Export CSV"), undefined);
      await runExplorerQuery(explorer, new Response("", { status: 200 }));
      assert.equal(explorer.button("Export CSV"), undefined);
      assert.equal(downloads.length, 0);
    });
  });
});
