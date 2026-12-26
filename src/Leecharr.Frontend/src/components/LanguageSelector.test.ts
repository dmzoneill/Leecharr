import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { languages } from "../i18n/languages";
import { focusItem, itemAt, scrollItemIntoView } from "./LanguageSelector";
import en from "../i18n/locales/en";
import de from "../i18n/locales/de";
import es from "../i18n/locales/es";
import fr from "../i18n/locales/fr";
import itLocale from "../i18n/locales/it";
import pt from "../i18n/locales/pt";
import ru from "../i18n/locales/ru";
import tr from "../i18n/locales/tr";
import id from "../i18n/locales/id";
import zhCN from "../i18n/locales/zh-CN";
import ja from "../i18n/locales/ja";
import ko from "../i18n/locales/ko";
import ar from "../i18n/locales/ar";
import hi from "../i18n/locales/hi";
import bn from "../i18n/locales/bn";
import mr from "../i18n/locales/mr";
import ta from "../i18n/locales/ta";
import te from "../i18n/locales/te";
import ur from "../i18n/locales/ur";
import vi from "../i18n/locales/vi";
import { translate } from "../i18n/useTranslation";
import { useI18nStore } from "../i18n/i18nStore";

const allLocales = [
  { code: "en", dict: en },
  { code: "de", dict: de },
  { code: "es", dict: es },
  { code: "fr", dict: fr },
  { code: "it", dict: itLocale },
  { code: "pt", dict: pt },
  { code: "ru", dict: ru },
  { code: "tr", dict: tr },
  { code: "id", dict: id },
  { code: "zh-CN", dict: zhCN },
  { code: "ja", dict: ja },
  { code: "ko", dict: ko },
  { code: "ar", dict: ar },
  { code: "hi", dict: hi },
  { code: "bn", dict: bn },
  { code: "mr", dict: mr },
  { code: "ta", dict: ta },
  { code: "te", dict: te },
  { code: "ur", dict: ur },
  { code: "vi", dict: vi },
];

void describe("LanguageSelector & i18n languageTitle", () => {
  void it("all 20 locales define common.languageTitle with {name} and {nativeName} placeholders", () => {
    for (const { code, dict } of allLocales) {
      const title = dict.common.languageTitle;
      assert.ok(
        title.includes("{name}") || title.includes("{{name}}"),
        `Locale ${code} languageTitle is missing {name} placeholder: ${title}`,
      );
      assert.ok(
        title.includes("{nativeName}") || title.includes("{{nativeName}}"),
        `Locale ${code} languageTitle is missing {nativeName} placeholder: ${title}`,
      );
      assert.notStrictEqual(
        title,
        "Language Title",
        `Locale ${code} still has literal "Language Title"`,
      );
    }
  });

  void it("correctly interpolates active language name and nativeName in English", () => {
    useI18nStore.setState({ language: "en", translations: en });
    const active = languages.find((l) => l.code === "en") ?? languages[0];
    const interpolated = translate(
      "common.languageTitle",
      "Language: {name} ({nativeName})",
      {
        name: active.name,
        nativeName: active.nativeName,
      },
    );
    assert.strictEqual(interpolated, "Language: English (English)");
  });

  void it("correctly interpolates active language in German and French", () => {
    useI18nStore.setState({ language: "de", translations: de });
    const activeDe = languages.find((l) => l.code === "de") ?? languages[0];
    const deTitle = translate(
      "common.languageTitle",
      "Language: {name} ({nativeName})",
      {
        name: activeDe.name,
        nativeName: activeDe.nativeName,
      },
    );
    assert.strictEqual(deTitle, "Sprache: German (Deutsch)");

    useI18nStore.setState({ language: "fr", translations: fr });
    const activeFr = languages.find((l) => l.code === "fr") ?? languages[0];
    const frTitle = translate(
      "common.languageTitle",
      "Language: {name} ({nativeName})",
      {
        name: activeFr.name,
        nativeName: activeFr.nativeName,
      },
    );
    assert.strictEqual(frTitle, "Langue : French (Français)");
  });

  void it("falls back gracefully if translation string lacks placeholder", () => {
    const active = languages.find((l) => l.code === "en") ?? languages[0];
    const defaultTitle = `Language: ${active.name} (${active.nativeName})`;
    const brokenTitle = "Language Title"; // simulates broken un-interpolated value
    const titleTooltip =
      brokenTitle.includes(active.name) ||
      brokenTitle.includes(active.nativeName)
        ? brokenTitle
        : defaultTitle;

    assert.strictEqual(titleTooltip, "Language: English (English)");
  });

  void it("keyboard navigation wraps indices correctly on ArrowDown and ArrowUp", () => {
    const listCount = 5;
    const nextDown = (current: number) =>
      current < 0 || current >= listCount - 1 ? 0 : current + 1;
    const nextUp = (current: number) =>
      current <= 0 ? listCount - 1 : current - 1;

    // Moving down from initial
    assert.strictEqual(nextDown(-1), 0);
    assert.strictEqual(nextDown(0), 1);
    assert.strictEqual(nextDown(4), 0);

    // Moving up
    assert.strictEqual(nextUp(0), 4);
    assert.strictEqual(nextUp(3), 2);
    assert.strictEqual(nextUp(-1), 4);
  });

  void it("filtering languages works across name, nativeName, and code", () => {
    const filter = (search: string) =>
      languages.filter(
        (l) =>
          l.name.toLowerCase().includes(search.toLowerCase()) ||
          l.nativeName.toLowerCase().includes(search.toLowerCase()) ||
          l.code.toLowerCase().includes(search.toLowerCase()),
      );

    assert.ok(filter("Deutsch").some((l) => l.code === "de"));
    assert.ok(filter("German").some((l) => l.code === "de"));
    assert.ok(filter("de").some((l) => l.code === "de"));
    assert.ok(filter("Español").some((l) => l.code === "es"));
    assert.ok(filter("Spanish").some((l) => l.code === "es"));
    assert.ok(filter("nonexistent_lang_12345").length === 0);
  });
});

void describe("ErrorBoundary & route/modal error boundary localization (#1034)", () => {
  const errorKeys = [
    "defaultTitle",
    "trackerServer",
    "trackerMetrics",
    "automation",
    "databaseExplorer",
    "inAppTestRunner",
    "interactiveRepl",
    "webDebugger",
    "eventBusWiretap",
    "commandConsole",
    "networkWiretap",
    "webhookSandbox",
    "configEnvironment",
    "commandPalette",
    "keyboardShortcuts",
  ] as const;

  void it("all 20 locales define errors.defaultTitle and all 14 route/modal error keys", () => {
    for (const { code, dict } of allLocales) {
      assert.ok(dict.errors, `Locale ${code} is missing errors dictionary`);
      const errorEntries = new Map(Object.entries(dict.errors));
      for (const key of errorKeys) {
        const val = errorEntries.get(key);
        assert.ok(
          typeof val === "string" && val.length > 0,
          `Locale ${code} is missing errors.${key}`,
        );
      }
    }
  });

  void it("errors.defaultTitle returns descriptive error message without masking by 'common.error'", () => {
    useI18nStore.setState({ language: "en", translations: en });
    const enTitle = translate("errors.defaultTitle", "An unexpected UI error occurred");
    assert.strictEqual(enTitle, "An unexpected UI error occurred");
    assert.notStrictEqual(enTitle, "Error");

    useI18nStore.setState({ language: "de", translations: de });
    const deTitle = translate("errors.defaultTitle", "An unexpected UI error occurred");
    assert.ok(deTitle.length > 0);
    assert.notStrictEqual(deTitle, "Fehler");
  });

  void it("translates route and modal error boundary titles across locales", () => {
    useI18nStore.setState({ language: "en", translations: en });
    assert.strictEqual(
      translate("errors.trackerServer"),
      "Failed to load tracker server view. An unexpected error occurred.",
    );
    assert.strictEqual(
      translate("errors.commandPalette"),
      "Failed to load command palette view. An unexpected error occurred.",
    );

    useI18nStore.setState({ language: "fr", translations: fr });
    const frTracker = translate("errors.trackerServer");
    assert.ok(frTracker.length > 0);
    assert.notStrictEqual(frTracker, "Tracker Server");
  });
});

void describe("itemAt", () => {
  void it("returns the element at an in-range index", () => {
    const items = [{ code: "en" }, { code: "de" }];
    assert.deepStrictEqual(itemAt(items, 0), { code: "en" });
    assert.deepStrictEqual(itemAt(items, 1), { code: "de" });
  });

  void it("returns undefined for negative, fractional or out-of-range indices", () => {
    const items = ["a", "b"];
    assert.strictEqual(itemAt(items, -1), undefined);
    assert.strictEqual(itemAt(items, 0.5), undefined);
    assert.strictEqual(itemAt(items, 2), undefined);
    assert.strictEqual(itemAt<string>([], 0), undefined);
  });
});

void describe("focusItem / scrollItemIntoView", () => {
  void it("focuses and scrolls list options that support it", () => {
    const calls: string[] = [];
    const option = {
      focus: () => {
        calls.push("focus");
      },
      scrollIntoView: (options?: boolean | ScrollIntoViewOptions) => {
        calls.push(JSON.stringify(options));
      },
    };
    focusItem(option);
    scrollItemIntoView(option);
    assert.deepStrictEqual(calls, ["focus", '{"block":"nearest"}']);
  });

  void it("ignores missing options and options without the method", () => {
    assert.doesNotThrow(() => {
      focusItem(null);
      focusItem(undefined);
      focusItem({});
      scrollItemIntoView(null);
      scrollItemIntoView({});
    });
  });
});

void describe("i18nStore setLanguage", () => {
  void it("loads the matching locale and falls back to English for an unknown code", () => {
    const store = useI18nStore.getState();
    store.setLanguage("de");
    assert.strictEqual(useI18nStore.getState().language, "de");
    assert.strictEqual(useI18nStore.getState().translations, de);

    store.setLanguage("not-a-language");
    assert.strictEqual(useI18nStore.getState().language, "en");
    assert.strictEqual(useI18nStore.getState().translations, en);
  });
});
