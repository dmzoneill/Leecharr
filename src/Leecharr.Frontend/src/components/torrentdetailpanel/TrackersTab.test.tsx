import Module from "node:module";
import { describe, it, before, after } from "node:test";
import assert from "node:assert/strict";

(
  Module as unknown as {
    _extensions: Record<string, (m: { exports: unknown }) => void>;
  }
)._extensions[".css"] = (m) => {
  m.exports = {};
};

type Listener = (event: MiniEvent) => void;

class MiniEventTarget {
  listeners: Record<string, Listener[]> = {};

  addEventListener(type: string, listener: Listener) {
    (this.listeners[type] ||= []).push(listener);
  }

  removeEventListener(type: string, listener: Listener) {
    this.listeners[type] = (this.listeners[type] || []).filter(
      (l) => l !== listener,
    );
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
    if (init.key !== undefined) this.key = init.key;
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

  get firstChild() {
    return this.childNodes[0] ?? null;
  }

  get lastChild() {
    return this.childNodes[this.childNodes.length - 1] ?? null;
  }

  get nextSibling(): MiniNode | null {
    const parent = this.parentNode;
    if (!parent) return null;
    return parent.childNodes[parent.childNodes.indexOf(this) + 1] ?? null;
  }

  get previousSibling(): MiniNode | null {
    const parent = this.parentNode;
    if (!parent) return null;
    return parent.childNodes[parent.childNodes.indexOf(this) - 1] ?? null;
  }

  appendChild(child: MiniNode) {
    return this.insertBefore(child, null);
  }

  insertBefore(child: MiniNode, ref: MiniNode | null) {
    if (child.nodeType === 11) {
      for (const kid of [...child.childNodes]) this.insertBefore(kid, ref);
      return child;
    }
    if (child.parentNode) child.parentNode.removeChild(child);
    const index = ref ? this.childNodes.indexOf(ref) : -1;
    if (index < 0) this.childNodes.push(child);
    else this.childNodes.splice(index, 0, child);
    child.parentNode = this;
    return child;
  }

  removeChild(child: MiniNode) {
    const index = this.childNodes.indexOf(child);
    if (index >= 0) this.childNodes.splice(index, 1);
    child.parentNode = null;
    return child;
  }

  replaceChildren(...kids: MiniNode[]) {
    for (const child of [...this.childNodes]) this.removeChild(child);
    for (const kid of kids) this.appendChild(kid);
  }

  remove() {
    if (this.parentNode) this.parentNode.removeChild(this);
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
      if (current === this) return true;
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

export class MiniElement extends MiniNode {
  attributes: Record<string, string> = {};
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
    this.attributes[name] = String(value);
  }

  removeAttribute(name: string) {
    delete this.attributes[name];
  }

  getAttribute(name: string) {
    return name in this.attributes ? this.attributes[name] : null;
  }

  hasAttribute(name: string) {
    return name in this.attributes;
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
      (this.attributes.class || "").split(/\s+/).filter(Boolean);
    const write = (names: string[]) => {
      this.attributes.class = names.join(" ");
    };
    return {
      add: (...names: string[]) => write([...new Set([...list(), ...names])]),
      remove: (...names: string[]) =>
        write(list().filter((n) => !names.includes(n))),
      contains: (name: string) =>
        (this.attributes.class || "").split(/\s+/).includes(name),
    };
  }

  querySelectorAll(selector: string): MiniElement[] {
    const out: MiniElement[] = [];
    const walk = (node: MiniNode) => {
      for (const child of node.childNodes) {
        if (child.nodeType === 1 && matches(child as MiniElement, selector)) {
          out.push(child as MiniElement);
        }
        walk(child);
      }
    };
    walk(this);
    return out;
  }

  querySelector(selector: string) {
    return this.querySelectorAll(selector)[0] ?? null;
  }

  dispatchEvent(event: MiniEvent) {
    event.target = event.target ?? this;
    const path: MiniNode[] = [];
    let current: MiniNode | null = this.parentNode;
    path.push(this);
    while (current) {
      path.push(current);
      current = current.parentNode;
    }
    for (const node of path) {
      event.currentTarget = node;
      for (const listener of [...(node.listeners[event.type] || [])]) {
        listener.call(node, event);
      }
      if (!event.bubbles) break;
    }
    return !event.defaultPrevented;
  }

  click() {
    this.dispatchEvent(new MiniEvent("click", { bubbles: true }));
  }
}

function matches(element: MiniElement, selector: string): boolean {
  return selector
    .split(",")
    .map((s) => s.trim())
    .some((part) => {
      const parsed = part.match(/^([a-z0-9]*)((?:\.[\w-]+|\[[^\]]+\])*)$/i);
      if (!parsed) return false;
      if (parsed[1] && element.tagName !== parsed[1].toUpperCase())
        return false;
      const rest = parsed[2];
      const classes = [...rest.matchAll(/\.([\w-]+)/g)].map((m) => m[1]);
      if (!classes.every((c) => element.classList.contains(c))) return false;
      const attrs = [
        ...rest.matchAll(/\[([^\]=]+)(?:=["']?([^\]"']*)["']?)?\]/g),
      ];
      return attrs.every((a) =>
        a[2] === undefined
          ? element.hasAttribute(a[1])
          : element.getAttribute(a[1]) === a[2],
      );
    });
}

class MiniDocument extends MiniEventTarget {
  nodeType = 9;
  activeElement: MiniElement | null = null;
  documentElement: MiniElement;
  head: MiniElement;
  body: MiniElement;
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
    const element = new MiniElement(tag);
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
    Element: MiniElement,
    HTMLElement: MiniElement,
    HTMLIFrameElement: class {},
    SVGElement: class {},
    Event: MiniEvent,
    MouseEvent: MiniEvent,
    KeyboardEvent: MiniEvent,
    getComputedStyle: () => ({ getPropertyValue: () => "" }),
    navigator: { userAgent: "mini-dom" },
    location: { href: "http://localhost/", search: "", pathname: "/" },
    requestAnimationFrame: (cb: (t: number) => void) =>
      setTimeout(() => cb(Date.now()), 0),
    cancelAnimationFrame: (id: number) => clearTimeout(id),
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
    HTMLElement: MiniElement,
    Element: MiniElement,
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
    try {
      g[key] = value;
    } catch {
      Object.defineProperty(g, key, { value, configurable: true });
    }
  }
  return { doc, win };
}

import React from "react";
(globalThis as unknown as { React: typeof React }).React = React;
import * as RQ from "@tanstack/react-query";
import { ToastProvider } from "../../context/ToastContext";

type TrackersTabComponent = typeof import("./TrackersTab").TrackersTab;
let TrackersTab: TrackersTabComponent;

const reportedErrors: string[] = [];
let postMode: "empty" | "json" | "text" = "empty";
const posts: string[] = [];

async function tick(ms = 50) {
  await React.act(async () => {
    await new Promise((resolve) => setTimeout(resolve, ms));
  });
}

function buttons(container: MiniElement) {
  return container.querySelectorAll("button");
}

async function click(element: MiniElement) {
  await React.act(async () => {
    element.click();
  });
  await tick(100);
}

void describe("TrackersTab add tracker failure message", () => {
  let doc: ReturnType<typeof installMiniDom>["doc"];
  const originalFetch = globalThis.fetch;
  const originalReportError = (globalThis as { reportError?: unknown })
    .reportError;

  before(async () => {
    ({ TrackersTab } = await import("./TrackersTab"));
    ({ doc } = installMiniDom());
    globalThis.fetch = (async (
      input: RequestInfo | URL,
      init?: RequestInit,
    ) => {
      const url = String(input);
      const method = (init?.method || "GET").toUpperCase();
      if (method !== "GET") {
        posts.push(`${method} ${url}`);
        if (postMode === "empty") {
          return new Response(null, {
            status: 500,
            statusText: "Internal Server Error",
          });
        }
        if (postMode === "json") {
          return new Response(JSON.stringify({ message: "Tracker rejected" }), {
            status: 400,
            headers: { "content-type": "application/json" },
          });
        }
        return new Response("tracker limit reached", { status: 400 });
      }
      const body = url.includes("/trackerboost/trackers")
        ? [
            {
              url: "udp://tracker.example:1337/announce",
              host: "tracker.example",
            },
          ]
        : [];
      return new Response(JSON.stringify(body), {
        status: 200,
        headers: { "content-type": "application/json" },
      });
    }) as typeof fetch;
    const record = (reason: unknown) => {
      reportedErrors.push(
        reason instanceof Error ? reason.message : String(reason),
      );
    };
    (globalThis as { reportError?: (e: unknown) => void }).reportError = record;
    process.on("unhandledRejection", record);
  });

  after(() => {
    globalThis.fetch = originalFetch;
    (globalThis as { reportError?: unknown }).reportError = originalReportError;
  });

  async function addSelectedTracker(mode: typeof postMode) {
    postMode = mode;
    posts.length = 0;
    reportedErrors.length = 0;
    const { createRoot } = await import("react-dom/client");
    const container = doc.createElement("div");
    doc.body.appendChild(container);
    const queryClient = new RQ.QueryClient({
      defaultOptions: {
        queries: { retry: false },
        mutations: { retry: false },
      },
    });
    const root = createRoot(container as unknown as Element);
    await React.act(async () => {
      root.render(
        <RQ.QueryClientProvider client={queryClient}>
          <ToastProvider>
            <TrackersTab torrentId={7} torrent={{ id: 7 }} />
          </ToastProvider>
        </RQ.QueryClientProvider>,
      );
    });
    await tick(200);
    const picker = buttons(container).find((b) => b.textContent.includes("🎯"));
    assert.ok(picker, "tracker picker button should exist");
    await click(picker);
    const selectFiltered = buttons(container).find((b) =>
      /Select Filtered/.test(b.textContent),
    );
    assert.ok(selectFiltered, "select filtered button should exist");
    await click(selectFiltered);
    const addButtons = buttons(container).filter(
      (b) => /Add/.test(b.textContent) && /Announce/i.test(b.textContent),
    );
    assert.ok(addButtons.length > 0, "add and announce button should exist");
    await click(addButtons[addButtons.length - 1]);
    await tick(300);
    return { container, root, queryClient };
  }

  async function cleanup(
    rendered: Awaited<ReturnType<typeof addSelectedTracker>>,
  ) {
    await React.act(async () => {
      rendered.root.unmount();
    });
    rendered.queryClient.clear();
    rendered.container.remove();
  }

  void it("reports the failure when the error response has an empty body", async () => {
    const rendered = await addSelectedTracker("empty");
    assert.equal(posts.length, 1);
    await tick(50);
    assert.deepEqual(reportedErrors, []);
    await cleanup(rendered);
  });

  void it("still uses the message from a JSON error body", async () => {
    const rendered = await addSelectedTracker("json");
    assert.equal(posts.length, 1);
    assert.deepEqual(reportedErrors, []);
    await cleanup(rendered);
  });

  void it("still uses a plain text error body", async () => {
    const rendered = await addSelectedTracker("text");
    assert.equal(posts.length, 1);
    assert.deepEqual(reportedErrors, []);
    await cleanup(rendered);
  });
});
