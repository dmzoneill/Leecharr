import { describe, it } from "node:test";
import assert from "node:assert/strict";
import React from "react";
import { useFocusTrap } from "./useFocusTrap";

type Scenario =
  | "no modals"
  | "current modal is topmost"
  | "another modal is topmost"
  | "topmost modal contains current container"
  | "active element is in another modal";

class MockHtmlElement {}

class FakeElement extends MockHtmlElement {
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

interface TestGlobals {
  window?: unknown;
  document?: unknown;
  HTMLElement?: unknown;
}

const internals = (
  React as unknown as {
    __CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE: {
      H: unknown;
    };
  }
).__CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE;

function useScenario(scenario: Scenario, key: string) {
  const effects: Array<() => unknown> = [];
  const g = globalThis as unknown as TestGlobals;
  const savedWindow = g.window;
  const savedDocument = g.document;
  const savedDescriptor = Object.getOwnPropertyDescriptor(g, "HTMLElement");
  const originalDispatcher = internals.H;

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
    Object.assign(g, {
      window: win,
      document: {
        activeElement: active,
        body: new FakeElement(),
        querySelectorAll: () => modals,
      },
      HTMLElement: MockHtmlElement,
    });
    internals.H = {
      useRef: (value: unknown) => ({ current: value }),
      useEffect: (effect: () => unknown) => {
        effects.push(effect);
      },
    };
    const ref = useFocusTrap<HTMLElement>({
      isOpen: true,
      onClose: () => {
        closed++;
      },
    });
    Object.assign(ref, { current: container });
    for (const effect of effects) {
      const cleanup = effect();
      if (typeof cleanup === "function") {
        cleanups.push(() => {
          cleanup();
        });
      }
    }

    const event = new Event("keydown", { cancelable: true });
    Object.defineProperties(event, {
      key: { value: key },
      shiftKey: { value: false },
    });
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
    internals.H = originalDispatcher;
    if (savedWindow === undefined) delete g.window;
    else g.window = savedWindow;
    if (savedDocument === undefined) delete g.document;
    else g.document = savedDocument;
    if (savedDescriptor) Object.defineProperty(g, "HTMLElement", savedDescriptor);
    else delete g.HTMLElement;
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
        const result = useScenario(scenario, key);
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
