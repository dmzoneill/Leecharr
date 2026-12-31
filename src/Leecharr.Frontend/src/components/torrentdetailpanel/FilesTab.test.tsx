import Module from "node:module";
import { describe, it, before, after } from "node:test";
import assert from "node:assert/strict";

// Component imports pull in CSS files, which the test runner cannot load.
// Treat them as empty modules.
(
  Module as unknown as {
    _extensions: Record<string, (m: { exports: unknown }) => void>;
  }
)._extensions[".css"] = (m) => {
  m.exports = {};
};

type Listener = (event: MiniEvent) => void;

class MiniEventTarget {
  listeners = new Map<string, Listener[]>();

  addEventListener(type: string, listener: Listener) {
    const existing = this.listeners.get(type);
    if (existing) {
      existing.push(listener);
    } else {
      this.listeners.set(type, [listener]);
    }
  }

  removeEventListener(type: string, listener: Listener) {
    const existing = this.listeners.get(type);
    if (existing) {
      this.listeners.set(
        type,
        existing.filter((l) => l !== listener),
      );
    }
  }
}

export class MiniEvent {
  bubbles: boolean;
  cancelable: boolean;
  defaultPrevented = false;
  target: unknown = null;
  currentTarget: unknown = null;
  key = "";
  timeStamp = Date.now();

  constructor(
    public type: string,
    init: { bubbles?: boolean; cancelable?: boolean; key?: string } = {},
  ) {
    this.bubbles = Boolean(init.bubbles);
    this.cancelable = Boolean(init.cancelable);
    if (init.key !== undefined) {
      this.key = init.key;
    }
  }

  preventDefault() {
    this.defaultPrevented = true;
  }

  stopPropagation() {
    this.bubbles = false;
  }
}

class MiniNode extends MiniEventTarget {
  nodeType = 1;
  childNodes: MiniNode[] = [];
  parentNode: MiniNode | null = null;
  ownerDocument: MiniDocument | null = null;

  constructor(public nodeName: string) {
    super();
  }

  get firstChild(): MiniNode | null {
    return this.childNodes.slice(0, 1).shift() ?? null;
  }

  get lastChild(): MiniNode | null {
    const last = this.childNodes.length - 1;
    return last >= 0 ? (this.childNodes.slice(last).shift() ?? null) : null;
  }

  sibling(offset: number): MiniNode | null {
    const parent = this.parentNode;
    if (!parent) {
      return null;
    }
    const index = parent.childNodes.indexOf(this);
    const siblingIndex = index + offset;
    return siblingIndex >= 0
      ? (parent.childNodes.slice(siblingIndex, siblingIndex + 1).shift() ??
          null)
      : null;
  }

  get nextSibling(): MiniNode | null {
    return this.sibling(1);
  }

  get previousSibling(): MiniNode | null {
    return this.sibling(-1);
  }

  appendChild(child: MiniNode) {
    return this.insertBefore(child, null);
  }

  insertBefore(child: MiniNode, ref: MiniNode | null) {
    if (child.nodeType === 11) {
      for (const kid of [...child.childNodes]) {
        this.insertBefore(kid, ref);
      }
      return child;
    }
    if (child.parentNode) {
      child.parentNode.removeChild(child);
    }
    const index = ref ? this.childNodes.indexOf(ref) : -1;
    if (index < 0) {
      this.childNodes.push(child);
    } else {
      this.childNodes.splice(index, 0, child);
    }
    child.parentNode = this;
    return child;
  }

  removeChild(child: MiniNode) {
    const index = this.childNodes.indexOf(child);
    if (index >= 0) {
      this.childNodes.splice(index, 1);
    }
    child.parentNode = null;
    return child;
  }

  replaceChildren(...kids: MiniNode[]) {
    for (const child of [...this.childNodes]) {
      this.removeChild(child);
    }
    for (const kid of kids) {
      this.appendChild(kid);
    }
  }

  remove() {
    if (this.parentNode) {
      this.parentNode.removeChild(this);
    }
  }

  get textContent(): string {
    return this.childNodes.map((c) => c.textContent).join("");
  }

  set textContent(value: string) {
    this.childNodes = [];
    if (value !== "") {
      this.appendChild(
        (this.ownerDocument as MiniDocument).createTextNode(value),
      );
    }
  }

  contains(node: MiniNode | null): boolean {
    let current = node;
    while (current) {
      if (current === this) {
        return true;
      }
      current = current.parentNode;
    }
    return false;
  }
}

class MiniText extends MiniNode {
  nodeType = 3;

  constructor(public nodeValue: string) {
    super("#text");
  }

  get textContent() {
    return this.nodeValue;
  }

  set textContent(value: string) {
    this.nodeValue = value;
  }
}

class MiniComment extends MiniNode {
  nodeType = 8;

  constructor() {
    super("#comment");
  }

  get textContent() {
    return "";
  }

  set textContent(_value: string) {}
}

export class MiniDomElement extends MiniNode {
  attributes = new Map<string, string>();
  style: Record<string, string> = {};
  namespaceURI = "http://www.w3.org/1999/xhtml";
  tagName: string;
  value = "";
  scrollTop = 0;
  scrollLeft = 0;

  constructor(tag: string) {
    super(tag.toUpperCase());
    this.tagName = tag.toUpperCase();
  }

  setAttribute(name: string, value: unknown) {
    this.attributes.set(name, String(value));
  }

  removeAttribute(name: string) {
    this.attributes.delete(name);
  }

  getAttribute(name: string) {
    return this.attributes.get(name) ?? null;
  }

  hasAttribute(name: string) {
    return this.attributes.has(name);
  }

  get children() {
    return this.childNodes.filter((c) => c.nodeType === 1);
  }

  get options() {
    return this.querySelectorAll("option");
  }

  get offsetHeight() {
    return 600;
  }

  get offsetWidth() {
    return 800;
  }

  get clientHeight() {
    return 600;
  }

  get clientWidth() {
    return 800;
  }

  get scrollHeight() {
    return 600;
  }

  get scrollWidth() {
    return 800;
  }

  focus() {
    (this.ownerDocument as MiniDocument).activeElement = this;
  }

  blur() {}

  scrollTo() {}

  scrollIntoView() {}

  getBoundingClientRect() {
    return {
      top: 0,
      left: 0,
      right: 800,
      bottom: 600,
      width: 800,
      height: 600,
      x: 0,
      y: 0,
    };
  }

  get classList() {
    const list = () =>
      (this.attributes.get("class") ?? "").split(" ").filter(Boolean);
    const write = (names: string[]) => {
      this.attributes.set("class", names.join(" "));
    };
    return {
      contains: (name: string) => list().includes(name),
      add: (...names: string[]) => {
        write([...new Set([...list(), ...names])]);
      },
      remove: (...names: string[]) => {
        write(list().filter((n) => !names.includes(n)));
      },
      toggle: (name: string) => {
        const names = list();
        if (names.includes(name)) {
          write(names.filter((n) => n !== name));
          return false;
        }
        write([...names, name]);
        return true;
      },
    };
  }

  querySelectorAll(selector: string): MiniDomElement[] {
    const out: MiniDomElement[] = [];
    const walk = (node: MiniNode) => {
      for (const child of node.childNodes) {
        if (
          child.nodeType === 1 &&
          matches(child as MiniDomElement, selector)
        ) {
          out.push(child as MiniDomElement);
        }
        walk(child);
      }
    };
    walk(this);
    return out;
  }

  querySelector(selector: string) {
    const found = this.querySelectorAll(selector);
    return found.slice(0, 1).shift() ?? null;
  }

  dispatchEvent(event: MiniEvent) {
    event.target = event.target ?? this;
    const path: MiniNode[] = [this];
    let current: MiniNode | null = this.parentNode;
    while (current) {
      path.push(current);
      current = current.parentNode;
    }
    for (const node of path) {
      event.currentTarget = node;
      for (const listener of [...(node.listeners.get(event.type) ?? [])]) {
        listener.call(node, event);
      }
      if (!event.bubbles) {
        break;
      }
    }
    return !event.defaultPrevented;
  }

  click() {
    this.dispatchEvent(new MiniEvent("click", { bubbles: true }));
  }
}

// React checks `instanceof` against these constructors.
class MiniHtmlElement extends MiniDomElement {}
class MiniDomElementCtor extends MiniDomElement {}

// Supports the simple selectors the tests use: "*", a tag name, class names
// (".name") and attribute selectors ('[name="value"]'), combined without spaces.
function parseSelector(part: string) {
  const classes: string[] = [];
  const attrs: { name: string; value: string | null }[] = [];
  let tag = "";
  let i = 0;
  while (i < part.length) {
    const ch = part.charAt(i);
    if (ch === ".") {
      const end = nextMarker(part, i + 1);
      classes.push(part.slice(i + 1, end));
      i = end;
    } else if (ch === "[") {
      const end = part.indexOf("]", i);
      const body = part.slice(i + 1, end < 0 ? part.length : end);
      const eq = body.indexOf("=");
      if (eq < 0) {
        attrs.push({ name: body.trim(), value: null });
      } else {
        const raw = body.slice(eq + 1).trim();
        const quoted =
          raw.length >= 2 &&
          (raw.startsWith('"') || raw.startsWith("'")) &&
          raw.charAt(raw.length - 1) === raw.charAt(0);
        attrs.push({
          name: body.slice(0, eq).trim(),
          value: quoted ? raw.slice(1, -1) : raw,
        });
      }
      i = end < 0 ? part.length : end + 1;
    } else {
      const end = nextMarker(part, i);
      tag = part.slice(i, end);
      i = end;
    }
  }
  return { tag, classes, attrs };
}

function nextMarker(part: string, from: number) {
  let i = from;
  while (i < part.length && part.charAt(i) !== "." && part.charAt(i) !== "[") {
    i++;
  }
  return i;
}

function matchesPart(element: MiniDomElement, part: string): boolean {
  const { tag, classes, attrs } = parseSelector(part);
  if (tag && tag !== "*" && element.tagName !== tag.toUpperCase()) {
    return false;
  }
  if (!classes.every((c) => element.classList.contains(c))) {
    return false;
  }
  return attrs.every((a) =>
    a.value === null
      ? element.hasAttribute(a.name)
      : element.getAttribute(a.name) === a.value,
  );
}

function matches(element: MiniDomElement, selector: string): boolean {
  return selector
    .split(",")
    .map((s) => s.trim())
    .some((part) => matchesPart(element, part));
}

class MiniDocument extends MiniEventTarget {
  nodeType = 9;
  activeElement: MiniDomElement | null = null;
  documentElement: MiniDomElement;
  head: MiniDomElement;
  body: MiniDomElement;
  defaultView: unknown;

  constructor() {
    super();
    this.documentElement = this.createElement("html");
    this.head = this.createElement("head");
    this.body = this.createElement("body");
    this.documentElement.appendChild(this.head);
    this.documentElement.appendChild(this.body);
  }

  createElement(tag: string) {
    const element = new MiniDomElement(tag);
    element.ownerDocument = this;
    return element;
  }

  createElementNS(_ns: string, tag: string) {
    return this.createElement(tag);
  }

  createTextNode(value: string) {
    const text = new MiniText(value);
    text.ownerDocument = this;
    return text;
  }

  createComment(_value: string) {
    const comment = new MiniComment();
    comment.ownerDocument = this;
    return comment;
  }

  createDocumentFragment() {
    const fragment = new MiniNode("#document-fragment");
    fragment.nodeType = 11;
    fragment.ownerDocument = this;
    return fragment;
  }

  getElementById(id: string) {
    return (
      this.documentElement
        .querySelectorAll("*")
        .find((e) => e.getAttribute("id") === id) ?? null
    );
  }
}

export function installMiniDom() {
  const doc = new MiniDocument();
  const win = new MiniEventTarget() as MiniEventTarget &
    Record<string, unknown>;
  doc.defaultView = win;
  const timers = { setTimeout, clearTimeout, setInterval, clearInterval };
  Object.assign(win, timers, {
    document: doc,
    Node: MiniNode,
    Element: MiniDomElementCtor,
    HTMLElement: MiniHtmlElement,
    HTMLIFrameElement: class {},
    SVGElement: class {},
    Event: MiniEvent,
    MouseEvent: MiniEvent,
    KeyboardEvent: MiniEvent,
    getComputedStyle: () => ({ getPropertyValue: () => "" }),
    navigator: { userAgent: "mini-dom" },
    location: { href: "http://localhost/", search: "", pathname: "/" },
    requestAnimationFrame: (cb: (t: number) => void) =>
      setTimeout(() => {
        cb(Date.now());
      }, 0),
    cancelAnimationFrame: (id: number) => {
      clearTimeout(id);
    },
    matchMedia: () => ({
      matches: false,
      addEventListener() {},
      removeEventListener() {},
      addListener() {},
      removeListener() {},
    }),
    innerWidth: 1200,
    innerHeight: 900,
    devicePixelRatio: 1,
  });

  const g = globalThis as Record<string, unknown>;
  const globals: Record<string, unknown> = {
    window: win,
    document: doc,
    navigator: win.navigator,
    HTMLElement: MiniHtmlElement,
    Element: MiniDomElementCtor,
    Node: MiniNode,
    getComputedStyle: win.getComputedStyle,
    requestAnimationFrame: win.requestAnimationFrame,
    cancelAnimationFrame: win.cancelAnimationFrame,
    matchMedia: win.matchMedia,
    ResizeObserver: class {
      observe() {}
      unobserve() {}
      disconnect() {}
    },
    IS_REACT_ACT_ENVIRONMENT: true,
  };
  for (const [key, value] of Object.entries(globals)) {
    Object.defineProperty(g, key, {
      value,
      configurable: true,
      writable: true,
    });
  }
  return { doc, win };
}

import React from "react";
(globalThis as unknown as { React: typeof React }).React = React;
import * as RQ from "@tanstack/react-query";
import { ToastProvider } from "../../context/ToastContext";

type FilesTabComponent = typeof import("./FilesTab").FilesTab;
let FilesTab: FilesTabComponent;

const files = [
  {
    id: 1,
    torrentId: 7,
    path: "Season 1/Episode 1.mkv",
    size: 100,
    pieceOffset: 0,
    pieceCount: 1,
    priority: 3,
  },
  {
    id: 2,
    torrentId: 7,
    path: "Season 1/Episode 2.mkv",
    size: 100,
    pieceOffset: 1,
    pieceCount: 1,
    priority: 3,
  },
  {
    id: 3,
    torrentId: 7,
    path: "Season 2/Episode 3.mkv",
    size: 100,
    pieceOffset: 2,
    pieceCount: 1,
    priority: 3,
  },
  {
    id: 4,
    torrentId: 7,
    path: "Season 2/Extras/Bonus.mkv",
    size: 100,
    pieceOffset: 3,
    pieceCount: 1,
    priority: 3,
  },
  {
    id: 5,
    torrentId: 7,
    path: "readme.txt",
    size: 10,
    pieceOffset: 4,
    pieceCount: 1,
    priority: 3,
  },
];

const reportedErrors: string[] = [];

async function tick(ms = 50) {
  await React.act(async () => {
    await new Promise((resolve) => setTimeout(resolve, ms));
  });
}

async function renderFilesTab(doc: ReturnType<typeof installMiniDom>["doc"]) {
  const { createRoot } = await import("react-dom/client");
  const container = doc.createElement("div");
  doc.body.appendChild(container);
  const queryClient = new RQ.QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  const root = createRoot(container as unknown as Element);
  await React.act(async () => {
    root.render(
      <RQ.QueryClientProvider client={queryClient}>
        <ToastProvider>
          <FilesTab torrentId={7} />
        </ToastProvider>
      </RQ.QueryClientProvider>,
    );
  });
  await tick(200);
  return { container, root, queryClient };
}

function rows(container: MiniDomElement) {
  return container.querySelectorAll("tr.torrent-table-row");
}

function focusedRow(container: MiniDomElement) {
  return rows(container).findIndex(
    (row) => row.style.outline && !row.style.outline.startsWith("none"),
  );
}

function buttonByText(container: MiniDomElement, text: string) {
  const button = container
    .querySelectorAll("button")
    .find((b) => b.textContent.trim() === text);
  assert.ok(button, `button "${text}" should exist`);
  return button;
}

async function pressKey(container: MiniDomElement, key: string) {
  const table = container.querySelector('div[role="button"][tabindex="0"]');
  assert.ok(table, "file table should exist");
  const win = window as unknown as {
    KeyboardEvent: new (type: string, init: object) => MiniEvent;
  };
  await React.act(async () => {
    table.dispatchEvent(
      new win.KeyboardEvent("keydown", {
        key,
        bubbles: true,
        cancelable: true,
      }),
    );
  });
  await tick();
}

void describe("FilesTab keyboard focus after the file list shrinks", () => {
  let doc: ReturnType<typeof installMiniDom>["doc"];
  const originalFetch = globalThis.fetch;
  const originalReportError = (globalThis as { reportError?: unknown })
    .reportError;

  before(async () => {
    ({ FilesTab } = await import("./FilesTab"));
    ({ doc } = installMiniDom());
    globalThis.fetch = (async (input: RequestInfo | URL) => {
      const url = String(input);
      const body = url.includes("/files") ? files : [];
      return new Response(JSON.stringify(body), {
        status: 200,
        headers: { "content-type": "application/json" },
      });
    }) as typeof fetch;
    // React reports errors thrown inside event handlers through reportError.
    (globalThis as { reportError?: (e: Error) => void }).reportError = (e) => {
      reportedErrors.push(e.message);
    };
  });

  after(() => {
    globalThis.fetch = originalFetch;
    (globalThis as { reportError?: unknown }).reportError = originalReportError;
  });

  async function focusLateRowThenCollapse() {
    reportedErrors.length = 0;
    const rendered = await renderFilesTab(doc);
    const { container } = rendered;
    assert.equal(rows(container).length, 8);
    await React.act(async () => {
      rows(container)[6].click();
    });
    await tick();
    assert.equal(focusedRow(container), 6);
    await React.act(async () => {
      buttonByText(container, "Collapse All").click();
    });
    await tick();
    assert.equal(rows(container).length, 3);
    return rendered;
  }

  async function cleanup(rendered: Awaited<ReturnType<typeof renderFilesTab>>) {
    await React.act(async () => {
      rendered.root.unmount();
    });
    rendered.queryClient.clear();
    rendered.container.remove();
  }

  void it("moves keyboard focus to the last visible row when folders collapse", async () => {
    const rendered = await focusLateRowThenCollapse();
    assert.equal(focusedRow(rendered.container), 2);
    await cleanup(rendered);
  });

  for (const key of ["ArrowRight", "ArrowLeft"]) {
    void it(`handles ${key} without an error after the focused row disappears`, async () => {
      const rendered = await focusLateRowThenCollapse();
      await pressKey(rendered.container, key);
      assert.deepEqual(reportedErrors, []);
      assert.equal(rows(rendered.container).length, 3);
      assert.equal(focusedRow(rendered.container), 2);
      await cleanup(rendered);
    });
  }

  void it("still expands and collapses folders with the arrow keys", async () => {
    reportedErrors.length = 0;
    const rendered = await renderFilesTab(doc);
    const { container } = rendered;
    await React.act(async () => {
      buttonByText(container, "Collapse All").click();
    });
    await tick();
    assert.equal(rows(container).length, 3);
    await pressKey(container, "ArrowRight");
    assert.equal(rows(container).length, 5);
    await pressKey(container, "ArrowDown");
    await pressKey(container, "ArrowDown");
    assert.equal(focusedRow(container), 2);
    await pressKey(container, "ArrowLeft");
    assert.equal(focusedRow(container), 0);
    assert.deepEqual(reportedErrors, []);
    await cleanup(rendered);
  });

  void it("ignores navigation keys from editable controls but not from checkboxes", async () => {
    reportedErrors.length = 0;
    const rendered = await renderFilesTab(doc);
    const { container } = rendered;
    await React.act(async () => {
      buttonByText(container, "Collapse All").click();
    });
    await tick();
    assert.equal(rows(container).length, 3);
    const table = container.querySelector('div[role="button"][tabindex="0"]');
    assert.ok(table, "file table should exist");
    const cases = [
      { tag: "input", type: "text", rows: 3 },
      { tag: "textarea", type: "", rows: 3 },
      { tag: "select", type: "", rows: 3 },
      { tag: "input", type: "checkbox", rows: 5 },
    ];
    for (const c of cases) {
      const control = doc.createElement(c.tag);
      Object.defineProperty(control, "type", { value: c.type });
      table.appendChild(control);
      const event = new MiniEvent("keydown", {
        key: "ArrowRight",
        bubbles: true,
        cancelable: true,
      });
      await React.act(async () => {
        control.dispatchEvent(event);
      });
      await tick();
      assert.equal(rows(container).length, c.rows, c.tag + " " + c.type);
      table.removeChild(control);
    }
    assert.deepEqual(reportedErrors, []);
    await cleanup(rendered);
  });
});

type MiniEl = MiniDomElement;

async function renderWithProviders(
  doc: ReturnType<typeof installMiniDom>["doc"],
  node: React.ReactNode,
  seed: (qc: RQ.QueryClient) => void,
) {
  const { createRoot } = await import("react-dom/client");
  const container = doc.createElement("div");
  doc.body.appendChild(container);
  const queryClient = new RQ.QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  seed(queryClient);
  const root = createRoot(container as unknown as Element);
  await React.act(async () => {
    root.render(
      <RQ.QueryClientProvider client={queryClient}>
        <ToastProvider>{node}</ToastProvider>
      </RQ.QueryClientProvider>,
    );
  });
  await tick(250);
  return { container, root, queryClient };
}

async function unmountRendered(
  rendered: Awaited<ReturnType<typeof renderWithProviders>>,
) {
  await React.act(async () => {
    rendered.root.unmount();
  });
  rendered.queryClient.clear();
  rendered.container.remove();
}

let peerRows: unknown[] = [];

void describe("PeersTab flag tooltip", () => {
  let doc: ReturnType<typeof installMiniDom>["doc"];
  const originalFetch = globalThis.fetch;

  before(async () => {
    ({ doc } = installMiniDom());
    globalThis.fetch = (async (input: RequestInfo | URL) => {
      const url = String(input);
      const body = url.includes("/peers") ? peerRows : [];
      return new Response(JSON.stringify(body), {
        status: 200,
        headers: { "content-type": "application/json" },
      });
    }) as typeof fetch;
  });

  after(() => {
    globalThis.fetch = originalFetch;
  });

  const peer = (id: number, flags: string) => ({
    id,
    ip: `10.0.0.${id}`,
    port: 6881,
    client: "Leecharr",
    uploadSpeed: 0,
    downloadSpeed: 0,
    uploaded: 0,
    downloaded: 0,
    progress: 0.5,
    flags,
  });

  async function tooltipFor(flags: string) {
    const { PeersTab } = await import("./PeersTab");
    const rendered = await renderWithProviders(
      doc,
      <PeersTab torrentId={7} />,
      (qc) => {
        peerRows = [peer(1, flags)];
        qc.setQueryData(["torrents", 7, "peers"], peerRows);
      },
    );
    const rootEl = rendered.container as unknown as MiniEl;
    const titles = rootEl
      .querySelectorAll("span")
      .filter((el) => el.hasAttribute("title") && el.style.cursor === "help")
      .map((el) => el.getAttribute("title"));
    await unmountRendered(rendered);
    return titles;
  }

  void it("describes known peer flags", async () => {
    assert.deepEqual(await tooltipFor("DU"), [
      "D: Downloading (Currently downloading from peer (interested and unchoked))\nU: Uploading (Currently uploading to peer (peer interested and unchoked))",
    ]);
  });

  void it("drops unknown characters and keeps the known ones", async () => {
    assert.deepEqual(await tooltipFor("D?Z"), [
      "D: Downloading (Currently downloading from peer (interested and unchoked))",
    ]);
  });

  void it("falls back to the raw flags when no character is known", async () => {
    assert.deepEqual(await tooltipFor("?Z"), ["Flags: ?Z"]);
  });

  void it("looks up each character of an inherited object name separately", async () => {
    // flags.split("") yields single characters, so the lookup key is never
    // the whole word "constructor". Known letters keep their own descriptions.
    assert.deepEqual(await tooltipFor("constructor"), [
      [
        "c: Peer Choking (Peer is currently choking client)",
        "o: Optimistic (Optimistic unchoke slot active)",
        "s: Snubbed (Peer is snubbed (no data received in > 60s))",
        "u: Upload Choked (Peer interested in client, but client is choking peer)",
        "c: Peer Choking (Peer is currently choking client)",
        "o: Optimistic (Optimistic unchoke slot active)",
      ].join("\n"),
    ]);
  });

  void it("reports no active flags for blank flags", async () => {
    const { PeersTab } = await import("./PeersTab");
    const rendered = await renderWithProviders(
      doc,
      <PeersTab torrentId={7} />,
      (qc) => {
        peerRows = [peer(1, "")];
        qc.setQueryData(["torrents", 7, "peers"], peerRows);
      },
    );
    const text = (rendered.container as unknown as MiniEl).textContent;
    assert.ok(text.includes("-"));
    await unmountRendered(rendered);
  });
});

void describe("SpeedGraph sampled lines", () => {
  let doc: ReturnType<typeof installMiniDom>["doc"];
  const originalFetch = globalThis.fetch;
  let history: unknown[] = [];

  before(async () => {
    ({ doc } = installMiniDom());
    globalThis.fetch = (async (input: RequestInfo | URL) => {
      const url = String(input);
      const body = url.includes("/seeding/history") ? history : [];
      return new Response(JSON.stringify(body), {
        status: 200,
        headers: { "content-type": "application/json" },
      });
    }) as typeof fetch;
  });

  after(() => {
    globalThis.fetch = originalFetch;
  });

  async function renderGraph(points: unknown[]) {
    history = points;
    const { SpeedGraph } = await import("../SpeedGraph");
    const rendered = await renderWithProviders(doc, <SpeedGraph />, () => {});
    const rootEl = rendered.container as unknown as MiniEl;
    const lines = rootEl.querySelectorAll("polyline").map((el) => ({
      stroke: el.getAttribute("stroke"),
      points: el.getAttribute("points"),
    }));
    const areas = rootEl
      .querySelectorAll("path")
      .map((el) => el.getAttribute("d"));
    await unmountRendered(rendered);
    return { lines, areas };
  }

  function historyAroundNow() {
    const now = Date.now();
    const points = [];
    for (let i = 60; i >= 0; i--) {
      points.push({
        timestamp: new Date(now - i * 1000).toISOString(),
        uploadSpeed: (60 - i) * 1000,
        downloadSpeed: (60 - i) * 2000,
      });
    }
    return points;
  }

  function ys(points: string | null) {
    return (points ?? "").split(" ").map((pair) => pair.split(",")[1]);
  }

  void it("draws upload and download lines from recent history", async () => {
    const { lines, areas } = await renderGraph(historyAroundNow());
    assert.equal(lines.length, 2);
    assert.deepEqual(ys(lines[0].points).slice(0, 4), [
      "154.0",
      "153.3",
      "152.6",
      "151.9",
    ]);
    assert.equal(ys(lines[0].points).slice(-1)[0], "111.4");
    assert.deepEqual(ys(lines[1].points).slice(0, 4), [
      "154.0",
      "152.6",
      "151.2",
      "149.7",
    ]);
    assert.equal(ys(lines[1].points).slice(-1)[0], "68.8");
    assert.equal(areas.length, 2);
    assert.ok(areas[0]?.startsWith("M 75.0 154.0"));
    assert.ok(areas[0]?.endsWith("776.0 154.0 Z"));
  });

  void it("picks the nearest history point when samples are sparse", async () => {
    const now = Date.now();
    const { lines } = await renderGraph([
      {
        timestamp: new Date(now - 50000).toISOString(),
        uploadSpeed: 1000,
        downloadSpeed: 4000,
      },
      {
        timestamp: new Date(now - 20000).toISOString(),
        uploadSpeed: 8000,
        downloadSpeed: 2000,
      },
      {
        timestamp: new Date(now - 1000).toISOString(),
        uploadSpeed: 3000,
        downloadSpeed: 9000,
      },
    ]);
    assert.equal(lines.length, 2);
    assert.deepEqual(
      [...new Set(ys(lines[0].points))],
      ["146.9", "97.2", "132.7"],
    );
    assert.deepEqual(
      [...new Set(ys(lines[1].points))],
      ["125.6", "139.8", "90.1"],
    );
  });

  void it("treats a missing speed on a history point as zero", async () => {
    const now = Date.now();
    const points = [];
    for (let i = 60; i >= 0; i--) {
      points.push({
        timestamp: new Date(now - i * 1000).toISOString(),
        uploadSpeed: i % 2 === 0 ? 5000 : undefined,
        downloadSpeed: 1000,
      });
    }
    const { lines } = await renderGraph(points);
    assert.equal(lines.length, 2);
    assert.deepEqual(ys(lines[0].points).slice(0, 8), [
      "83.0",
      "154.0",
      "83.0",
      "154.0",
      "83.0",
      "154.0",
      "83.0",
      "154.0",
    ]);
    assert.deepEqual([...new Set(ys(lines[1].points))], ["139.8"]);
  });
});
