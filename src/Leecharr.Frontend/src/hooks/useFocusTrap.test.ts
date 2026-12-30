import { describe, it } from "node:test";
import assert from "node:assert/strict";
import Module, { createRequire } from "node:module";
import type { useFocusTrap as UseFocusTrap } from "./useFocusTrap";

const req = createRequire(import.meta.url);

type Scenario =
  | "no modals"
  | "current modal is topmost"
  | "another modal is topmost"
  | "topmost modal contains current container"
  | "active element is in another modal";

class FakeElement {
  children: FakeElement[] = [];
  modal: FakeElement | null = null;
  offsetParent = null;

  contains(other: unknown): boolean {
    return other === this || this.children.some((c) => c.contains(other));
  }
  closest(): FakeElement | null {
    return this.modal;
  }
  querySelectorAll(): FakeElement[] {
    return this.children;
  }
  hasAttribute(): boolean {
    return false;
  }
  getAttribute(): null {
    return null;
  }
  focus(): void {
    // Focus restoration is not exercised by these keyboard tests.
  }
}

export function runFocusScenario(scenario: Scenario, key: string) {
  const react = req("react");
  const moduleApi = Module as unknown as {
    _load: (request: string, parent: unknown, isMain: boolean) => unknown;
  };
  const originalLoad = moduleApi._load;
  const hookPath = req.resolve("./useFocusTrap");
  const effects: Array<() => void | (() => void)> = [];
  const g = globalThis as unknown as Record<string, unknown>;
  const saved = {
    window: g.window,
    document: g.document,
    HTMLElement: g.HTMLElement,
  };

  const container = new FakeElement();
  const myModal = new FakeElement();
  const otherModal = new FakeElement();
  container.modal = myModal;
  myModal.children.push(container);

  let modals: FakeElement[] = [myModal];
  const active = new FakeElement();
  if (scenario === "no modals") modals = [];
  if (scenario === "another modal is topmost") modals = [myModal, otherModal];
  if (scenario === "topmost modal contains current container") {
    otherModal.children.push(myModal);
    modals = [myModal, otherModal];
  }
  if (scenario === "active element is in another modal") {
    active.modal = otherModal;
    modals = [myModal, otherModal];
  }

  const win = new EventTarget();
  const cleanups: Array<() => void> = [];
  let closed = 0;
  const events: string[] = [];

  try {
    g.window = win;
    g.document = {
      activeElement: active,
      body: new FakeElement(),
      querySelectorAll: () => modals,
    };
    g.HTMLElement = FakeElement;

    moduleApi._load = function (request, parent, isMain) {
      const loaded = originalLoad.call(this, request, parent, isMain);
      if (request === "react") {
        return {
          ...react,
          useRef: (value: unknown) => ({ current: value }),
          useEffect: (effect: () => void | (() => void)) => {
            effects.push(effect);
          },
        };
      }
      return loaded;
    };
    delete req.cache[hookPath];
    const hooks = req(hookPath) as { useFocusTrap: typeof UseFocusTrap };
    const ref = hooks.useFocusTrap<HTMLElement>({
      isOpen: true,
      onClose: () => {
        closed++;
      },
    });
    (ref as { current: HTMLElement | null }).current =
      container as unknown as HTMLElement;
    for (const effect of effects) {
      const cleanup = effect();
      if (typeof cleanup === "function") cleanups.push(cleanup);
    }

    const event = new Event("keydown", { cancelable: true });
    Object.defineProperty(event, "key", { value: key });
    Object.defineProperty(event, "shiftKey", { value: false });
    event.stopPropagation = () => {
      events.push("stopPropagation");
    };
    event.stopImmediatePropagation = () => {
      events.push("stopImmediatePropagation");
    };
    win.dispatchEvent(event);
    return {
      closed,
      prevented: event.defaultPrevented,
      events,
    };
  } finally {
    for (const cleanup of cleanups) cleanup();
    moduleApi._load = originalLoad;
    delete req.cache[hookPath];
    for (const [name, value] of Object.entries(saved)) {
      if (value === undefined) delete g[name];
      else g[name] = value;
    }
  }
}

void describe("useFocusTrap / topmost modal", () => {
  const scenarios: Scenario[] = [
    "no modals",
    "current modal is topmost",
    "another modal is topmost",
    "topmost modal contains current container",
    "active element is in another modal",
  ];

  for (const scenario of scenarios) {
    for (const key of ["Escape", "Esc", "Tab"]) {
      void it("handles " + key + " when " + scenario, () => {
        const result = runFocusScenario(scenario, key);
        const blocked =
          scenario === "another modal is topmost" ||
          scenario === "active element is in another modal";
        if (key === "Tab") {
          assert.equal(result.closed, 0);
          assert.equal(result.prevented, !blocked);
        } else {
          assert.equal(result.closed, blocked ? 0 : 1);
          assert.deepEqual(
            result.events,
            blocked ? [] : ["stopPropagation", "stopImmediatePropagation"],
          );
        }
      });
    }
  }
});
