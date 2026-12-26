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
import ToastContainer from "../../components/Toast";

type TrackersTabComponent = typeof import("./TrackersTab").TrackersTab;
let TrackersTab: TrackersTabComponent;

const reportedErrors: string[] = [];
let postMode:
  | "empty"
  | "json"
  | "text"
  | "html"
  | "htmllead"
  | "htmlcomment"
  | "angle"
  | "nulljson"
  | "network" = "empty";
const htmlPage =
  "<!DOCTYPE html><html><head><title>502 Bad Gateway</title></head><body><center><h1>502 Bad Gateway</h1></center><hr><center>nginx</center></body></html>";
const posts: string[] = [];

async function tick(ms = 50) {
  await React.act(async () => {
    await new Promise((resolve) => setTimeout(resolve, ms));
  });
}

function buttons(container: MiniDomElement) {
  return container.querySelectorAll("button");
}

async function click(element: MiniDomElement) {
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
        if (postMode === "network") {
          throw new TypeError("Failed to fetch");
        }
        if (postMode === "html") {
          return new Response(htmlPage, {
            status: 502,
            statusText: "Bad Gateway",
            headers: { "content-type": "text/html" },
          });
        }
        if (postMode === "htmllead") {
          return new Response("\n  " + htmlPage, {
            status: 502,
            statusText: "Bad Gateway",
            headers: { "content-type": "text/html" },
          });
        }
        if (postMode === "htmlcomment") {
          return new Response("<!-- error page -->\n" + htmlPage, {
            status: 502,
            statusText: "Bad Gateway",
            headers: { "content-type": "text/html" },
          });
        }
        if (postMode === "angle") {
          return new Response("ratio < 1.0 is not allowed", { status: 400 });
        }
        if (postMode === "nulljson") {
          return new Response("null", {
            status: 500,
            headers: { "content-type": "application/json" },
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
            <ToastContainer />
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

  function errorToasts(container: MiniDomElement): string[] {
    return container
      .querySelectorAll(".toast-message")
      .map((el) => el.textContent);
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

  void it("shows a readable message when the HTML error page starts with whitespace", async () => {
    const rendered = await addSelectedTracker("htmllead");
    assert.equal(posts.length, 1);
    const messages = errorToasts(rendered.container);
    assert.equal(messages.length, 1, "error toasts: " + JSON.stringify(messages));
    assert.ok(
      !messages[0].includes("<"),
      "raw HTML shown: " + JSON.stringify(messages[0]),
    );
    assert.equal(messages[0], "Failed To Add Tracker");
    await cleanup(rendered);
  });

  void it("shows a readable message when an HTML comment comes before the HTML page", async () => {
    const rendered = await addSelectedTracker("htmlcomment");
    assert.equal(posts.length, 1);
    const messages = errorToasts(rendered.container);
    assert.equal(messages.length, 1, "error toasts: " + JSON.stringify(messages));
    assert.ok(
      !messages[0].includes("<"),
      "raw HTML shown: " + JSON.stringify(messages[0]),
    );
    assert.equal(messages[0], "Failed To Add Tracker");
    await cleanup(rendered);
  });

  void it("still uses a plain text error body", async () => {
    const rendered = await addSelectedTracker("text");
    assert.equal(posts.length, 1);
    assert.deepEqual(reportedErrors, []);
    await cleanup(rendered);
  });

  void it("shows a readable message when the error body is an HTML error page", async () => {
    const rendered = await addSelectedTracker("html");
    assert.equal(posts.length, 1);
    const messages = errorToasts(rendered.container);
    assert.equal(messages.length, 1, "error toasts: " + JSON.stringify(messages));
    assert.ok(
      !messages[0].includes("<"),
      "raw HTML shown: " + JSON.stringify(messages[0]),
    );
    assert.equal(messages[0], "Failed To Add Tracker");
    await cleanup(rendered);
  });

  void it("shows the plain text error body as the message", async () => {
    const rendered = await addSelectedTracker("text");
    assert.deepEqual(errorToasts(rendered.container), ["tracker limit reached"]);
    await cleanup(rendered);
  });

  void it("keeps a plain text error body that contains '<'", async () => {
    const rendered = await addSelectedTracker("angle");
    assert.deepEqual(errorToasts(rendered.container), [
      "ratio < 1.0 is not allowed",
    ]);
    await cleanup(rendered);
  });

  void it("shows the message from a JSON error body", async () => {
    const rendered = await addSelectedTracker("json");
    assert.deepEqual(errorToasts(rendered.container), ["Tracker rejected"]);
    await cleanup(rendered);
  });

  void it("shows the HTTP error when the error response has an empty body", async () => {
    const rendered = await addSelectedTracker("empty");
    assert.deepEqual(errorToasts(rendered.container), [
      "API error: 500 Internal Server Error",
    ]);
    await cleanup(rendered);
  });

  void it("keeps showing 'null' when the error body is JSON null, as before", async () => {
    const rendered = await addSelectedTracker("nulljson");
    assert.deepEqual(errorToasts(rendered.container), ["null"]);
    await cleanup(rendered);
  });

  void it("shows the network error when there is no response", async () => {
    const rendered = await addSelectedTracker("network");
    assert.deepEqual(errorToasts(rendered.container), ["Failed to fetch"]);
    await cleanup(rendered);
  });
});
