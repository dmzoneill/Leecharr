import { useEffect, useState, useCallback, useRef } from "react";
import { useQueryClient } from "@tanstack/react-query";
import {
  useLocation,
  useNavigate,
  Routes,
  Route,
  Navigate,
} from "react-router";
import { api } from "./api/client";
import { useSignalR } from "./api/signalr";
import SignalRProvider from "./components/SignalRProvider";
import { useGeneralConfig, useTorrents, useDownloadClients } from "./api/hooks";
import { useTorrentStore } from "./stores/useTorrentStore";
import { LeecharrLogo } from "./components/icons/LeecharrLogo";
import { LeecharrText } from "./components/icons/LeecharrText";
import {
  DashboardIcon,
  TorrentIcon,
  SettingsIcon,
  SystemIcon,
  FolderIcon,
  TrackerBoostIcon,
  AutomationIcon,
  DownloadAgentIcon,
  CodeIcon,
} from "./components/icons/NavIcons";
import { ActivityIcon } from "./components/icons/UIIcons";
import {
  ScheduleIcon,
  SearchIcon,
  PeerMapIcon,
  StatsIcon,
  HistoryIcon,
  MenuIcon,
  ChevronsLeftIcon,
  ChevronsRightIcon,
  SunIcon,
  MoonIcon,
  HeartIcon,
  TrackerIcon,
} from "./components/icons/AppIcons";
import { Dashboard } from "./pages/Dashboard";
import { TorrentIndex } from "./pages/TorrentIndex";
import { SpeedSchedule } from "./pages/SpeedSchedule";
import { Indexers } from "./pages/Indexers";
import { Settings } from "./pages/Settings";
import SystemStatus from "./pages/SystemStatus";
import SystemResources from "./pages/SystemResources";
import Activity from "./pages/Activity";
import DownloadHistory from "./pages/DownloadHistory";
import DownloadClientTorrents from "./pages/DownloadClientTorrents";
import AddTorrentPage from "./pages/AddTorrentPage";
import PeerMap from "./pages/PeerMap";
import Statistics from "./pages/Statistics";
import SystemTasks from "./pages/SystemTasks";
import { useAppStore } from "./store/app";
import SystemBackup from "./pages/SystemBackup";
import SystemUpdates from "./pages/SystemUpdates";
import SystemEvents from "./pages/SystemEvents";
import SystemLogs from "./pages/SystemLogs";
import SystemNetwork from "./pages/SystemNetwork";
import DatabaseExplorer from "./pages/DatabaseExplorer";
import DeveloperDiagnostics from "./pages/DeveloperDiagnostics";
import DeveloperEvents from "./pages/DeveloperEvents";
import DeveloperCommands from "./pages/DeveloperCommands";
import DeveloperNetwork from "./pages/DeveloperNetwork";
import DeveloperWebhooks from "./pages/DeveloperWebhooks";
import DeveloperConfig from "./pages/DeveloperConfig";
import DeveloperTesting from "./pages/DeveloperTesting";
import DeveloperRepl from "./pages/DeveloperRepl";
import DeveloperDebugger from "./pages/DeveloperDebugger";
import DeveloperQuality from "./pages/DeveloperQuality";
import DeveloperUml from "./pages/DeveloperUml";
import DeveloperPullRequests from "./pages/DeveloperPullRequests";
import DeveloperIssues from "./pages/DeveloperIssues";
import { ApiDocsPage } from "./pages/ApiDocsPage";
import TrackerBoost from "./pages/TrackerBoost";
import TrackerServer from "./pages/TrackerServer";
import TrackerMetrics from "./pages/TrackerMetrics";
import Tags from "./pages/Tags";
import { TerminalPage } from "./pages/TerminalPage";
import { FileBrowser } from "./pages/FileBrowser";
import { AutomationPage } from "./pages/AutomationPage";
import { LoginPage } from "./pages/LoginPage";
import { StatusBar } from "./components/StatusBar";
import StorageWriteabilityBanner from "./components/StorageWriteabilityBanner";
import { IndexerSearchModal } from "./components/IndexerSearchModal";
import { AddTorrentModal } from "./components/AddTorrentModal";
import { AiCopilotDrawer } from "./components/AiCopilotDrawer";
import ToastContainer from "./components/Toast";
import { useToast } from "./context/ToastContext";
import { useTheme } from "./context/ThemeContext";
import { CommandPalette } from "./components/CommandPalette";
import { KeyboardShortcutsModal } from "./components/KeyboardShortcutsModal";
import {
  GettingStartedModal,
  STORAGE_KEY_HIDE_GUIDE,
  getHideGuideKey,
} from "./components/GettingStartedModal";
import {
  SETTINGS_GROUPS,
  LEGACY_SETTINGS_MAP,
} from "./pages/settings/settingsNavData";
import { useSettingsDirty } from "./pages/settings/SettingsDirtyContext";
import { ErrorBoundary } from "./components/ErrorBoundary";
import { useIdleTimer } from "./hooks/useIdleTimer";
import { IdleLockModal, IdleCountdownModal } from "./components/IdleLockModal";
import AriaLiveAnnouncer from "./components/AriaLiveAnnouncer";
import "./App.css";
import { LanguageSelector } from "./components/LanguageSelector";
import { useTranslation } from "./i18n";
import { getErrorMessage } from "./utils/errorUtils";
import {
  trackPageView,
  trackTorrentAction,
  trackThemeChange,
  trackModalOpen,
  setAnalyticsInstanceUuid,
  trackConfigAdoption,
} from "./utils/analytics";

function getSystemSubItems(t: (key: string, defaultValue?: string) => string) {
  return [
    { id: "status", label: t("system.status", "Status"), icon: "🟢" },
    { id: "resources", label: t("system.resources", "Resources"), icon: "📊" },
    { id: "tasks", label: t("system.tasks", "Tasks"), icon: "⏱️" },
    { id: "backup", label: t("system.backup", "Backup & Restore"), icon: "💾" },
    { id: "updates", label: t("system.updates", "Updates"), icon: "🔄" },
    { id: "events", label: t("system.events", "Events"), icon: "📜" },
    { id: "logs", label: t("system.logs", "Logs"), icon: "📋" },
    { id: "network", label: t("system.network", "Network"), icon: "🌐" },
  ];
}

function getDeveloperSubItems(t: (key: string, defaultValue?: string) => string) {
  return [
    { id: "database", label: t("developer.database", "Database Explorer"), icon: "🗄️" },
    { id: "quality", label: t("developer.quality", "Quality & Security"), icon: "🛡️" },
    { id: "uml", label: t("developer.uml", "UML Diagrams"), icon: "📐" },
    { id: "pull-requests", label: t("developer.pullRequests", "Pull Requests"), icon: "🐙" },
    { id: "issues", label: t("developer.issues", "Issues & Roadmap"), icon: "📋" },
    { id: "testing", label: t("developer.testing", "Test Runner"), icon: "🧪" },
    { id: "repl", label: t("developer.repl", "REPL Sandbox"), icon: "⚡" },
    { id: "debugger", label: t("developer.debugger", "Web Debugger"), icon: "🐞" },
    { id: "events", label: t("developer.events", "Event Bus"), icon: "📡" },
    { id: "commands", label: t("developer.commands", "Command Console"), icon: "⌨️" },
    { id: "network", label: t("developer.network", "Network Wiretap"), icon: "🌐" },
    { id: "webhooks", label: t("developer.webhooks", "Webhook Sandbox"), icon: "🪝" },
    { id: "config", label: t("developer.config", "Config & Env"), icon: "⚙️" },
    { id: "diagnostics", label: t("developer.diagnostics", "Diagnostics"), icon: "🛠️" },
    { id: "terminal", label: t("developer.terminal", "Terminal CLI"), icon: "💻" },
    { id: "api", label: t("developer.apiReference", "API Reference"), icon: "📖" },
  ];
}

function RedirectWithSearch({ to }: { to: string }) {
  const location = useLocation();
  return <Navigate to={`${to}${location.search}${location.hash}`} replace />;
}

interface SidebarNavItemProps {
  active?: boolean;
  activeParent?: boolean;
  onClick: () => void;
  title?: string;
  icon?: React.ReactNode;
  label: React.ReactNode;
  badge?: React.ReactNode;
  sub?: boolean;
}

const SidebarNavItem: React.FC<SidebarNavItemProps> = ({
  active,
  activeParent,
  onClick,
  title,
  icon,
  label,
  badge,
  sub,
}) => (
  <div
    className={`sidebar-nav-item ${sub ? "sidebar-nav-sub" : ""} ${active ? "active" : ""} ${activeParent ? "active-parent" : ""}`}
    role="button"
    tabIndex={0}
    onClick={onClick}
    onKeyDown={(e) => {
      if (e.key === "Enter" || e.key === " ") {
        e.preventDefault();
        onClick();
      }
    }}
    style={{ cursor: "pointer" }}
    title={title}
  >
    {icon}
    <span className="sidebar-nav-label">{label}</span>
    {badge}
  </div>
);

interface SidebarSettingsSubItemProps {
  active: boolean;
  onClick: () => void;
  title?: string;
  icon?: React.ReactNode;
  label: React.ReactNode;
  badge?: React.ReactNode;
}

const SidebarSettingsSubItem: React.FC<SidebarSettingsSubItemProps> = ({
  active,
  onClick,
  title,
  icon,
  label,
  badge,
}) => (
  <div
    className={`sidebar-settings-subitem ${active ? "active" : ""}`}
    role="button"
    tabIndex={0}
    onClick={onClick}
    onKeyDown={(e) => {
      if (e.key === "Enter" || e.key === " ") {
        e.preventDefault();
        onClick();
      }
    }}
    title={title}
  >
    <span
      style={{
        display: "inline-flex",
        alignItems: "center",
        gap: "0.45rem",
        overflow: "hidden",
        textOverflow: "ellipsis",
        whiteSpace: "nowrap",
      }}
    >
      <span
        style={{
          fontSize: "0.85rem",
          flexShrink: 0,
        }}
      >
        {icon}
      </span>
      <span
        style={{
          overflow: "hidden",
          textOverflow: "ellipsis",
        }}
      >
        {label}
      </span>
    </span>
    {badge && (
      <span
        className="sidebar-badge"
        style={{
          backgroundColor: active
            ? "var(--accent)"
            : "rgba(255,255,255,0.06)",
          color: active
            ? "#10111a"
            : "var(--text-muted)",
        }}
      >
        {badge}
      </span>
    )}
  </div>
);

export function App() {
  const { t } = useTranslation();
  const location = useLocation();
  const navigate = useNavigate();

  const queryClient = useQueryClient();
  const { data: torrents = [] } = useTorrents();
  const { connected, isReconnecting, reconnect } = useSignalR(queryClient);
  const [currentUser, setCurrentUser] = useState<
    import("./api/types").CurrentUser | null
  >(null);
  const setStoreCurrentUser = useAppStore((s) => s.setCurrentUser);
  const updateCurrentUser = useCallback(
    (user: import("./api/types").CurrentUser | null) => {
      setCurrentUser(user);
      setStoreCurrentUser(user);
    },
    [setStoreCurrentUser],
  );

  const { data: generalConfig } = useGeneralConfig();

  const loadUser = useCallback(async () => {
    try {
      const user = await api.getCurrentUser();
      updateCurrentUser(user);
      if (
        !user.isAuthenticated &&
        user.requiresPassword &&
        window.location.pathname !== "/login"
      ) {
        navigate("/login");
      }
    } catch (err: unknown) {
      // Auth might not be enabled or user not logged in
      if (
        (err as Error)?.message?.includes("401") &&
        window.location.pathname !== "/login"
      ) {
        navigate("/login");
      }
    }
  }, [updateCurrentUser, navigate]);

  useEffect(() => {
    void loadUser();
  }, [loadUser]);

  useEffect(() => {
    if (
      currentUser &&
      !currentUser.isAuthenticated &&
      currentUser.requiresPassword &&
      location.pathname !== "/login"
    ) {
      navigate("/login");
    }
  }, [currentUser, location.pathname, navigate]);

  useEffect(() => {
    if (generalConfig?.instanceUuid) {
      setAnalyticsInstanceUuid(generalConfig.instanceUuid);
      trackConfigAdoption({
        has_auth: generalConfig.authenticationEnabled,
        has_ssl: generalConfig.enableSsl,
        theme: generalConfig.themeStyle,
        color_scheme: generalConfig.colorScheme,
        language: generalConfig.uiLanguage,
      });
    }
  }, [generalConfig]);

  const handleLogout = async () => {
    try {
      await api.logout();
      updateCurrentUser(null);
      navigate("/login");
    } catch (err: unknown) {
      console.error("Logout failed", getErrorMessage(err).replace(/[\r\n\t]+/g, " ").trim());
    }
  };

  // Modals state
  const [showAddModal, setShowAddModal] = useState<boolean>(false);
  const [showSearchModal, setShowSearchModal] = useState<boolean>(false);
  const [showCommandPalette, setShowCommandPalette] = useState<boolean>(false);
  const [showShortcutsModal, setShowShortcutsModal] = useState<boolean>(false);
  const [showGettingStartedModal, setShowGettingStartedModal] =
    useState<boolean>(() => {
      return localStorage.getItem(STORAGE_KEY_HIDE_GUIDE) !== "true";
    });

  useEffect(() => {
    if (!generalConfig?.instanceUuid) return;
    const instanceKey = getHideGuideKey(generalConfig.instanceUuid);
    const isDismissed = localStorage.getItem(instanceKey);
    if (isDismissed !== null) {
      setShowGettingStartedModal(isDismissed !== "true");
    }
  }, [generalConfig?.instanceUuid]);
  const [openSettingsGroups, setOpenSettingsGroups] = useState<
    Record<string, boolean>
  >({});
  const [isSidebarCollapsed, setIsSidebarCollapsed] = useState<boolean>(() => {
    return localStorage.getItem("leecharr_sidebar_collapsed") === "true";
  });
  const [isMobileMenuOpen, setIsMobileMenuOpen] = useState(false);
  const [showProfileMenu, setShowProfileMenu] = useState<boolean>(false);
  const profileMenuRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const pagePath = location.pathname + location.search;
    trackPageView(pagePath);
  }, [location.pathname, location.search]);

  const openAddModal = useCallback(() => {
    trackModalOpen("add_torrent");
    setShowAddModal(true);
  }, []);

  const openSearchModal = useCallback(() => {
    trackModalOpen("indexer_search");
    setShowSearchModal(true);
  }, []);

  const openCommandPalette = useCallback(() => {
    trackModalOpen("command_palette");
    setShowCommandPalette(true);
  }, []);

  const openShortcutsModal = useCallback(() => {
    trackModalOpen("keyboard_shortcuts");
    setShowShortcutsModal(true);
  }, []);

  const closeGettingStartedModal = useCallback(() => {
    setShowGettingStartedModal(false);
  }, []);

  useEffect(() => {
    const handleClickOutside = (event: MouseEvent) => {
      if (
        profileMenuRef.current &&
        !profileMenuRef.current.contains(event.target as Node)
      ) {
        setShowProfileMenu(false);
      }
    };
    document.addEventListener("mousedown", handleClickOutside);
    return () => { document.removeEventListener("mousedown", handleClickOutside); };
  }, []);

  const toggleSidebar = useCallback(() => {
    if (typeof window !== "undefined" && window.innerWidth <= 768) {
      setIsMobileMenuOpen((prev) => !prev);
    } else {
      setIsSidebarCollapsed((prev) => {
        const next = !prev;
        localStorage.setItem("leecharr_sidebar_collapsed", String(next));
        return next;
      });
    }
  }, []);

  useEffect(() => {
    setIsMobileMenuOpen(false);
  }, [location.pathname]);

  const pathname = location.pathname;

  // Determine active top-level nav & sub-nav from URL path
  let activeNav = "dashboard";
  let activeSubNav = "";

  if (pathname === "/" || pathname === "/dashboard") {
    activeNav = "dashboard";
  } else if (pathname.startsWith("/torrents")) {
    activeNav = "torrents";
    if (pathname.includes("/add")) activeSubNav = "add";
    else activeSubNav = "all";
  } else if (pathname.startsWith("/activity")) {
    activeNav = "activity";
    if (pathname.includes("/history")) activeSubNav = "history";
    else if (pathname.includes("/metrics")) activeSubNav = "metrics";
    else if (pathname.includes("/client")) activeSubNav = "client";
    else activeSubNav = "history";
  } else if (pathname.startsWith("/peermap")) {
    activeNav = "peermap";
  } else if (pathname.startsWith("/schedule")) {
    activeNav = "schedule";
  } else if (pathname.startsWith("/statistics")) {
    activeNav = "statistics";
  } else if (
    pathname.startsWith("/indexers") ||
    pathname.startsWith("/search")
  ) {
    activeNav = "indexers";
  } else if (
    pathname.startsWith("/tracker") ||
    pathname.startsWith("/boost") ||
    pathname.startsWith("/downloadplusplus") ||
    pathname.startsWith("/trackermetrics")
  ) {
    activeNav = "tracker";
    if (
      pathname.startsWith("/tracker/trackerboost") ||
      pathname.startsWith("/tracker/boost") ||
      pathname === "/trackerboost" ||
      pathname === "/boost" ||
      pathname === "/downloadplusplus"
    ) {
      activeSubNav = "boost";
    } else if (
      pathname.startsWith("/tracker/metrics") ||
      pathname === "/trackermetrics"
    ) {
      activeSubNav = "metrics";
    } else {
      activeSubNav = "inbuilt";
    }
  } else if (pathname.startsWith("/settings")) {
    activeNav = "settings";
    const section = (pathname.split("/")[2] || "host").toLowerCase();
    const legacy = LEGACY_SETTINGS_MAP[section];
    if (legacy) {
      activeSubNav = legacy.pageId;
    } else {
      let foundPageId = "host";
      for (const g of SETTINGS_GROUPS) {
        if (g.id === section) {
          foundPageId = g.pages[0].id;
          break;
        }
        const p = g.pages.find((page) => page.id === section);
        if (p) {
          foundPageId = p.id;
          break;
        }
      }
      activeSubNav = foundPageId;
    }
  } else if (pathname.startsWith("/terminal")) {
    activeNav = "developer";
    activeSubNav = "terminal";
  } else if (pathname.startsWith("/developer")) {
    activeNav = "developer";
    const parts = pathname.split("/");
    activeSubNav = parts[2] || "database";
  } else if (pathname.startsWith("/files")) {
    activeNav = "files";
  } else if (pathname.startsWith("/system")) {
    activeNav = "system";
    const parts = pathname.split("/");
    activeSubNav = parts[2] || "status";
  }

  const refreshServerData = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: ["torrents"] });
    void queryClient.invalidateQueries({ queryKey: ["categories"] });
    void queryClient.invalidateQueries({ queryKey: ["speedschedule"] });
    void queryClient.invalidateQueries({ queryKey: ["subsystems"] });
    void queryClient.invalidateQueries({ queryKey: ["config"] });
    void queryClient.invalidateQueries({ queryKey: ["torrentengine"] });
    void queryClient.invalidateQueries({ queryKey: ["health"] });
    void queryClient.invalidateQueries({ queryKey: ["system", "status"] });
    void queryClient.invalidateQueries({ queryKey: ["diskspace"] });
  }, [queryClient]);

  const { showToast } = useToast();
  const { data: downloadClients } = useDownloadClients();
  const { theme, toggleTheme } = useTheme();

  const handleToggleTheme = useCallback(() => {
    const nextTheme = theme === "light" ? "dark" : "light";
    trackThemeChange(nextTheme);
    toggleTheme();
  }, [theme, toggleTheme]);
  const { confirmIfDirty } = useSettingsDirty();
  const [showTopApiKey, setShowTopApiKey] = useState(false);
  const [unmaskedTopApiKey, setUnmaskedTopApiKey] = useState<string | null>(
    null,
  );

  const [isManuallyLocked, setIsManuallyLocked] = useState(false);
  const [lockReason, setLockReason] = useState<"idle" | "expired">("idle");

  const {
    isIdle,
    isWarning,
    remainingSeconds,
    resetTimer,
    lockSession,
    unlockSession,
  } = useIdleTimer({
    enabled: Boolean(currentUser && location.pathname !== "/login"),
    onIdle: () => {
      setLockReason("idle");
    },
  });

  const isLocked =
    (isIdle || isManuallyLocked) &&
    Boolean((currentUser || isManuallyLocked) && location.pathname !== "/login");

  const handleUnlockSession = useCallback(() => {
    setIsManuallyLocked(false);
    unlockSession();
    void loadUser();
    showToast(
      t("auth.sessionUnlocked", "Session unlocked successfully"),
      "success",
    );
  }, [unlockSession, loadUser, showToast, t]);

  const handleStayLoggedIn = useCallback(async () => {
    resetTimer();
    try {
      await api.refreshSession(1);
    } catch {
      setLockReason("expired");
      setIsManuallyLocked(true);
    }
  }, [resetTimer]);

  const fetchUnmaskedTopKey = useCallback(async () => {
    if (unmaskedTopApiKey) return unmaskedTopApiKey;
    try {
      const res = await api.getApiKey();
      if (res.apiKey) {
        setUnmaskedTopApiKey(res.apiKey);
        return res.apiKey;
      }
    } catch {
      // Fallback
    }
    return generalConfig?.apiKey || "";
  }, [generalConfig?.apiKey, unmaskedTopApiKey]);

  const handleCopyApiKey = useCallback(async () => {
    try {
      let keyToCopy = unmaskedTopApiKey;
      if (!keyToCopy || keyToCopy.includes("*")) {
        keyToCopy = await fetchUnmaskedTopKey();
      }
      if (keyToCopy && !keyToCopy.includes("*")) {
        await navigator.clipboard.writeText(keyToCopy);
        showToast(
          t("settings.apiKeyCopied", "API key copied to clipboard"),
          "success",
        );
      } else {
        showToast(
          t(
            "settings.failedToCopyApiKey",
            "Failed to copy API key to clipboard",
          ),
          "error",
        );
      }
    } catch {
      showToast(
        t("settings.failedToCopyApiKey", "Failed to copy API key to clipboard"),
        "error",
      );
    }
  }, [fetchUnmaskedTopKey, showToast, t, unmaskedTopApiKey]);

  const handleMouseEnterTopKey = useCallback(async () => {
    setShowTopApiKey(true);
    if (!unmaskedTopApiKey) {
      await fetchUnmaskedTopKey();
    }
  }, [fetchUnmaskedTopKey, unmaskedTopApiKey]);

  const handleMouseLeaveTopKey = useCallback(() => {
    setShowTopApiKey(false);
  }, []);

  const guardedNavigate = useCallback(
    (to: string) => {
      void confirmIfDirty(() => { void navigate(to); });
    },
    [confirmIfDirty, navigate],
  );

  const lastKeySeqRef = useRef<{ key: string; time: number } | null>(null);

  useEffect(() => {
    const handleGlobalKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      const tagName = target?.tagName?.toLowerCase();
      const isInput =
        tagName === "input" ||
        tagName === "textarea" ||
        tagName === "select" ||
        target?.isContentEditable;

      // Command Palette hotkey: Ctrl+K / Cmd+K (allowed anywhere, even in inputs, except terminal)
      const isTerminal = !!(
        target?.closest(".xterm, .terminal") ||
        target?.classList?.contains("xterm-helper-textarea")
      );
      if (
        (e.ctrlKey || e.metaKey) &&
        (e.key === "k" || e.key === "K") &&
        !isTerminal
      ) {
        e.preventDefault();
        setShowCommandPalette((prev) => {
          if (!prev) trackModalOpen("command_palette");
          return !prev;
        });
        return;
      }

      // Sidebar toggle shortcut: Alt+M (allowed when not in input, supports Mac KeyM)
      if (
        !isInput &&
        e.altKey &&
        (e.key.toLowerCase() === "m" || e.code === "KeyM")
      ) {
        e.preventDefault();
        setIsSidebarCollapsed((prev) => {
          const next = !prev;
          localStorage.setItem("leecharr-sidebar-collapsed", String(next));
          return next;
        });
        return;
      }

      // Global Esc dismissal: dismiss open modals, palette, and quick settings
      if (e.key === "Escape") {
        setIsMobileMenuOpen(false);
        setShowCommandPalette(false);
        setShowShortcutsModal(false);
        setShowAddModal(false);
        setShowSearchModal(false);
        setShowProfileMenu(false);
        window.dispatchEvent(new CustomEvent("close-modals"));
        return;
      }

      // Ignore remaining shortcuts if focused inside an input/form control
      if (isInput) return;

      // Global search shortcut: '/' when not in input/modal
      if (
        e.key === "/" &&
        !e.ctrlKey &&
        !e.metaKey &&
        !e.altKey &&
        !e.shiftKey
      ) {
        const isModalOpen = !!document.querySelector(
          'dialog[open], [role="dialog"], [aria-modal="true"], .modal-overlay, .modal-backdrop',
        );
        if (!isModalOpen) {
          e.preventDefault();
          setShowCommandPalette(true);
          trackModalOpen("command_palette");
          return;
        }
      }

      // Quick settings drawer toggle: 'q' / 'Q' (only on routes where Quick Settings is available)
      const hasQuickSettings =
        location.pathname === "/torrents" ||
        location.pathname === "/torrents/";
      if (
        hasQuickSettings &&
        (e.key === "q" || e.key === "Q") &&
        !e.ctrlKey &&
        !e.metaKey &&
        !e.altKey &&
        !e.shiftKey
      ) {
        const isModalOpen = !!document.querySelector(
          'dialog[open], [role="dialog"], [aria-modal="true"], .modal-overlay, .modal-backdrop',
        );
        if (!isModalOpen) {
          e.preventDefault();
          window.dispatchEvent(new CustomEvent("toggle-quick-settings"));
          return;
        }
      }

      // Shortcuts Modal hotkey: '?' or Shift+'/'
      if (e.key === "?" || (e.shiftKey && e.key === "/")) {
        e.preventDefault();
        openShortcutsModal();
        return;
      }

      // Two-key sequence navigation starting with 'g' or 'G'
      const now = Date.now();
      if (lastKeySeqRef.current && now - lastKeySeqRef.current.time < 1200) {
        const prevKey = lastKeySeqRef.current.key.toLowerCase();
        if (prevKey === "g") {
          const nextKey = e.key.toLowerCase();
          lastKeySeqRef.current = null;
          if (nextKey === "d") {
            e.preventDefault();
            guardedNavigate("/");
            return;
          } else if (nextKey === "t") {
            e.preventDefault();
            guardedNavigate("/torrents");
            return;
          } else if (nextKey === "s") {
            e.preventDefault();
            guardedNavigate("/settings/host");
            return;
          } else if (nextKey === "a" || nextKey === "h") {
            e.preventDefault();
            guardedNavigate("/activity/history");
            return;
          } else if (nextKey === "f") {
            e.preventDefault();
            guardedNavigate("/files");
            return;
          } else if (nextKey === "c") {
            e.preventDefault();
            guardedNavigate("/developer/terminal");
            return;
          } else if (nextKey === "i") {
            e.preventDefault();
            guardedNavigate("/indexers");
            return;
          }
        }
      }

      if (
        (e.key.toLowerCase() === "g" || e.code === "KeyG") &&
        !e.ctrlKey &&
        !e.metaKey &&
        !e.altKey &&
        !e.shiftKey
      ) {
        lastKeySeqRef.current = { key: "g", time: now };
      } else {
        lastKeySeqRef.current = null;
      }
    };

    window.addEventListener("keydown", handleGlobalKeyDown);
    return () => { window.removeEventListener("keydown", handleGlobalKeyDown); };
  }, [guardedNavigate, location.pathname, openShortcutsModal]);

  useEffect(() => {
    const staleInterval = setInterval(() => {
      useTorrentStore.getState().purgeStaleTelemetry(8000);
    }, 4000);

    return () => {
      clearInterval(staleInterval);
    };
  }, []);

  const handlePause = async (id: number) => {
    trackTorrentAction("pause", id);
    const previousTelemetry = useTorrentStore.getState().telemetry[id];
    useTorrentStore.getState().updateTelemetry([
      {
        id,
        status: "paused",
        downloadSpeed: 0,
        uploadSpeed: 0,
      },
    ]);
    try {
      const res = await api.pauseTorrent(id);
      useTorrentStore.getState().updateTelemetry([
        {
          id: res.id,
          status: res.status,
          downloadSpeed: 0,
          uploadSpeed: 0,
        },
      ]);
      showToast(t("torrents.torrentPaused", "Torrent paused"), "info");
      refreshServerData();
    } catch (err: unknown) {
      if (previousTelemetry) {
        useTorrentStore.getState().updateTelemetry([
          { id, ...previousTelemetry },
        ]);
      } else {
        useTorrentStore.getState().clearTelemetryFor(id);
      }
      showToast(
        getErrorMessage(
          err,
          t("torrents.failedToPause", "Failed to pause torrent"),
        ),
        "error",
      );
    }
  };

  const handleResume = async (id: number) => {
    trackTorrentAction("resume", id);
    const previousTelemetry = useTorrentStore.getState().telemetry[id];
    useTorrentStore.getState().updateTelemetry([
      {
        id,
        status: "downloading",
      },
    ]);
    try {
      const res = await api.resumeTorrent(id);
      useTorrentStore.getState().updateTelemetry([
        {
          id: res.id,
          status: res.status,
          progress: res.progress,
          downloadSpeed: res.downloadSpeed,
          uploadSpeed: res.uploadSpeed,
        },
      ]);
      showToast(t("torrents.torrentResumed", "Torrent resumed"), "success");
      refreshServerData();
    } catch (err: unknown) {
      if (previousTelemetry) {
        useTorrentStore.getState().updateTelemetry([
          { id, ...previousTelemetry },
        ]);
      } else {
        useTorrentStore.getState().clearTelemetryFor(id);
      }
      showToast(
        getErrorMessage(
          err,
          t("torrents.failedToResume", "Failed to resume torrent"),
        ),
        "error",
      );
    }
  };

  const handleDelete = async (
    payload: { id: number; deleteFiles?: boolean } | number,
  ) => {
    const id = typeof payload === "number" ? payload : payload.id;
    const deleteFiles =
      typeof payload === "number" ? false : Boolean(payload.deleteFiles);

    trackTorrentAction("delete", id, deleteFiles);
    const previousTorrents = queryClient.getQueryData<
      import("./api/types").Torrent[]
    >(["torrents"]);
    queryClient.setQueryData<import("./api/types").Torrent[]>(
      ["torrents"],
      (current) => current?.filter((torrent) => torrent.id !== id) ?? [],
    );
    try {
      await api.deleteTorrent(id, deleteFiles);
      useTorrentStore.getState().removeTorrent(id);
      showToast(
        deleteFiles
          ? t("torrents.torrentAndFilesDeleted", "Torrent and files deleted")
          : t("torrents.torrentRemoved", "Torrent removed"),
        "info",
      );
      refreshServerData();
    } catch (err: unknown) {
      if (previousTorrents) {
        queryClient.setQueryData(["torrents"], previousTorrents);
      }
      showToast(
        getErrorMessage(
          err,
          t("torrents.failedToDelete", "Failed to delete torrent"),
        ),
        "error",
      );
    }
  };

  if (pathname === "/login") {
    return (
      <ErrorBoundary title={t("errors.login")}>
        <LoginPage
          onLoginSuccess={() => {
            void loadUser();
            navigate("/");
          }}
        />
      </ErrorBoundary>
    );
  }

  return (
    <div
      className={`app nav-${activeNav} ${isSidebarCollapsed ? "sidebar-collapsed" : ""} ${
        isMobileMenuOpen ? "mobile-sidebar-open" : ""
      }`}
    >
      {/* Sidebar Navigation */}
      <aside className={`sidebar sidebar-${activeNav}`}>
        <div className="sidebar-header">
          <div
            className="sidebar-logo"
            role="button"
            tabIndex={0}
            onClick={() => { guardedNavigate("/"); }}
            onKeyDown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.preventDefault();
                guardedNavigate("/");
              }
            }}
            style={{ cursor: "pointer" }}
            title="Leecharr"
          >
            <LeecharrLogo
              size={isSidebarCollapsed ? 36 : 96}
              className="brand-logo"
            />
            {!isSidebarCollapsed && (
              <LeecharrText width={140} className="brand-text" />
            )}
          </div>
          <button
            type="button"
            className="sidebar-toggle-btn"
            onClick={toggleSidebar}
            title={t(
              isSidebarCollapsed ? "nav.expandMenu" : "nav.collapseMenu",
            )}
            aria-label={
              isSidebarCollapsed ? "Expand sidebar" : "Collapse sidebar"
            }
          >
            {isSidebarCollapsed ? (
              <ChevronsRightIcon size={14} />
            ) : (
              <ChevronsLeftIcon size={14} />
            )}
          </button>
          <button
            type="button"
            className="mobile-sidebar-close-btn"
            onClick={() => { setIsMobileMenuOpen(false); }}
            aria-label="Close navigation"
          >
            ✕
          </button>
        </div>

        <nav className="sidebar-nav">
          {/* Dashboard */}
          <SidebarNavItem
            active={activeNav === "dashboard"}
            onClick={() => { guardedNavigate("/"); }}
            title={t("nav.dashboard")}
            icon={<DashboardIcon size={16} />}
            label={t("nav.dashboard")}
          />

          {/* Torrents (Primary Client / Transfers) */}
          <SidebarNavItem
            active={activeNav === "torrents"}
            onClick={() => { guardedNavigate("/torrents"); }}
            title={t("nav.torrents")}
            icon={<TorrentIcon size={16} />}
            label={t("nav.torrents")}
            badge={<span className="sidebar-nav-badge">{torrents.length}</span>}
          />
          {activeNav === "torrents" && (
            <>
              <SidebarNavItem
                sub
                active={activeSubNav === "all"}
                onClick={() => { guardedNavigate("/torrents"); }}
                title={t("nav.torrents")}
                icon={<DashboardIcon size={14} />}
                label={t("nav.torrents")}
                badge={<span className="sidebar-nav-badge">{torrents.length}</span>}
              />
              <SidebarNavItem
                sub
                active={activeSubNav === "add"}
                onClick={() => { guardedNavigate("/torrents/add"); }}
                title={t("modals.addTorrent")}
                icon={<span style={{ fontSize: "1.1rem", lineHeight: 1 }}>+</span>}
                label={t("modals.addTorrent")}
              />
            </>
          )}

          {/* Activity (History & Real-time Metrics) */}
          <SidebarNavItem
            active={activeNav === "activity"}
            onClick={() => { guardedNavigate("/activity/history"); }}
            title={t("nav.activity")}
            icon={<ActivityIcon size={16} />}
            label={t("nav.activity")}
          />
          {activeNav === "activity" && (
            <>
              <SidebarNavItem
                sub
                active={activeSubNav === "history"}
                onClick={() => { guardedNavigate("/activity/history"); }}
                title={t("nav.history")}
                icon={<HistoryIcon />}
                label={t("nav.history")}
              />
              {downloadClients &&
                downloadClients.filter((c) => c.enable).length > 1 && (
                  <SidebarNavItem
                    sub
                    active={location.pathname === "/activity/client/all"}
                    onClick={() => { guardedNavigate("/activity/client/all"); }}
                    title="All Clients"
                    icon={<DownloadAgentIcon size={14} />}
                    label="All Clients"
                  />
                )}
              {downloadClients
                ?.filter((c) => c.enable)
                .map((client) => (
                  <SidebarNavItem
                    key={client.id}
                    sub
                    active={location.pathname === `/activity/client/${client.id}`}
                    onClick={() => { guardedNavigate(`/activity/client/${client.id}`); }}
                    title={client.name}
                    icon={<DownloadAgentIcon size={14} />}
                    label={client.name}
                  />
                ))}
              <SidebarNavItem
                sub
                active={activeSubNav === "metrics"}
                onClick={() => { guardedNavigate("/activity/metrics"); }}
                title={t("nav.statistics")}
                icon={<StatsIcon size={14} />}
                label={t("nav.statistics")}
              />
            </>
          )}

          {/* Indexer Search & Discovery */}
          <SidebarNavItem
            active={activeNav === "indexers"}
            onClick={() => { guardedNavigate("/indexers"); }}
            title={t("nav.indexers")}
            icon={<SearchIcon size={16} />}
            label={t("nav.indexers")}
          />

          {/* Peer Map */}
          <SidebarNavItem
            active={activeNav === "peermap"}
            onClick={() => { guardedNavigate("/peermap"); }}
            title={t("nav.peerMap")}
            icon={<PeerMapIcon size={16} />}
            label={t("nav.peerMap")}
          />

          {/* Schedule */}
          <SidebarNavItem
            active={activeNav === "schedule"}
            onClick={() => { guardedNavigate("/schedule"); }}
            title={t("nav.speedSchedule")}
            icon={<ScheduleIcon size={16} />}
            label={t("nav.speedSchedule")}
          />

          {/* Statistics */}
          <SidebarNavItem
            active={activeNav === "statistics"}
            onClick={() => { guardedNavigate("/statistics"); }}
            title={t("nav.statistics")}
            icon={<StatsIcon size={16} />}
            label={t("nav.statistics")}
          />

          {/* Tracker Server & Swarms */}
          <SidebarNavItem
            activeParent={activeNav === "tracker"}
            onClick={() => { guardedNavigate("/tracker/inbuilt"); }}
            title="Tracker Endpoints, Swarms & Live Metrics"
            icon={<TrackerIcon />}
            label="Tracker"
          />
          {activeNav === "tracker" && (
            <>
              <SidebarNavItem
                sub
                active={activeSubNav === "inbuilt"}
                onClick={() => { guardedNavigate("/tracker/inbuilt"); }}
                title="Inbuilt Tracker Server & Swarms"
                icon={<TrackerIcon />}
                label="Inbuilt"
              />
              <SidebarNavItem
                sub
                active={activeSubNav === "boost"}
                onClick={() => { guardedNavigate("/tracker/trackerboost"); }}
                title="Tracker Boost Swarm Optimization & Discovery"
                icon={<TrackerBoostIcon size={14} />}
                label={t("nav.trackerBoost")}
              />
              <SidebarNavItem
                sub
                active={activeSubNav === "metrics"}
                onClick={() => { guardedNavigate("/tracker/metrics"); }}
                title="Tracker Live Telemetry & Metrics"
                icon={<StatsIcon size={14} />}
                label="Tracker Metrics"
              />
            </>
          )}

          {/* File Browser */}
          <SidebarNavItem
            active={activeNav === "files"}
            onClick={() => { guardedNavigate("/files"); }}
            title={t("nav.browseFiles")}
            icon={<FolderIcon size={16} />}
            label={t("nav.fileBrowser")}
          />

          {/* Automation & DSL Engine */}
          <SidebarNavItem
            active={activeNav === "automation"}
            onClick={() => { guardedNavigate("/automation"); }}
            title="Automation Scripting Engine & Marketplace"
            icon={<AutomationIcon size={16} />}
            label="Automation"
          />

          {/* Settings */}
          <SidebarNavItem
            activeParent={activeNav === "settings"}
            onClick={() => { guardedNavigate("/settings/host"); }}
            title={t("nav.settings")}
            icon={<SettingsIcon size={16} />}
            label={t("nav.settings")}
          />
          {activeNav === "settings" && (
            <div className="sidebar-settings-tree">
              {SETTINGS_GROUPS.map((group) => {
                const isGroupActive = group.pages.some(
                  (p) => p.id === activeSubNav,
                );
                const isOpen = openSettingsGroups[group.id] ?? isGroupActive;
                return (
                  <div key={group.id} className="sidebar-group-container">
                    <div
                      className="sidebar-group-header"
                      role="button"
                      tabIndex={0}
                      onClick={(e) => {
                        e.stopPropagation();
                        setOpenSettingsGroups((prev) => ({
                          ...prev,
                          [group.id]: !isOpen,
                        }));
                      }}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" || e.key === " ") {
                          e.preventDefault();
                          e.stopPropagation();
                          setOpenSettingsGroups((prev) => ({
                            ...prev,
                            [group.id]: !isOpen,
                          }));
                        }
                      }}
                      title={`Toggle ${t(group.title)}`}
                    >
                      <span
                        style={{
                          display: "flex",
                          alignItems: "center",
                          gap: "0.4rem",
                        }}
                      >
                        <span>{group.icon}</span>
                        <span>{t(group.shortLabel)}</span>
                      </span>
                      <span
                        className={`sidebar-group-chevron ${isOpen ? "open" : ""}`}
                      >
                        ▶
                      </span>
                    </div>
                    {isOpen &&
                      group.pages.map((page) => (
                        <SidebarSettingsSubItem
                          key={page.id}
                          active={activeSubNav === page.id}
                          onClick={() => { guardedNavigate(`/settings/${page.id}`); }}
                          title={t(page.description)}
                          icon={page.icon}
                          label={t(page.shortLabel)}
                          badge={page.badge ? t(page.badge) : undefined}
                        />
                      ))}
                  </div>
                );
              })}
            </div>
          )}

          {/* System */}
          <SidebarNavItem
            active={activeNav === "system"}
            onClick={() => { guardedNavigate("/system/status"); }}
            title={t("nav.system")}
            icon={<SystemIcon size={16} />}
            label={t("nav.system")}
          />
          {activeNav === "system" &&
            getSystemSubItems(t).map((item) => (
              <SidebarNavItem
                key={item.id}
                sub
                active={activeSubNav === item.id}
                onClick={() => { guardedNavigate(`/system/${item.id}`); }}
                title={item.label}
                icon={item.icon ? <span style={{ marginRight: "6px" }}>{item.icon}</span> : undefined}
                label={item.label}
              />
            ))}

          {/* Developer Tools */}
          <SidebarNavItem
            active={activeNav === "developer"}
            onClick={() => { guardedNavigate("/developer/database"); }}
            title={t("nav.developer", "Developer Tools")}
            icon={<CodeIcon size={16} />}
            label={t("nav.developer", "Developer")}
          />
          {activeNav === "developer" &&
            getDeveloperSubItems(t).map((item) => (
              <SidebarNavItem
                key={item.id}
                sub
                active={activeSubNav === item.id}
                onClick={() => { guardedNavigate(`/developer/${item.id}`); }}
                title={item.label}
                icon={item.icon ? <span style={{ marginRight: "6px" }}>{item.icon}</span> : undefined}
                label={item.label}
              />
            ))}
        </nav>
      </aside>

      {isMobileMenuOpen && (
        <div
          className="sidebar-backdrop"
          role="button"
          tabIndex={0}
          onClick={() => { setIsMobileMenuOpen(false); }}
          onKeyDown={(e) => {
            if (e.key === "Enter" || e.key === " ") {
              e.preventDefault();
              setIsMobileMenuOpen(false);
            }
          }}
          aria-label="Close navigation"
        />
      )}

      {/* Main Content Area */}
      <div className="main-wrapper">
        {/* Topbar Header */}
        <header className="topbar">
          <div
            className="topbar-left"
            style={{ display: "flex", alignItems: "center", gap: "0.5rem" }}
          >
            <button
              type="button"
              className="topbar-btn topbar-sidebar-toggle"
              onClick={toggleSidebar}
              title={
                isSidebarCollapsed
                  ? "Expand sidebar (Alt+M)"
                  : "Collapse sidebar (Alt+M)"
              }
              aria-label="Toggle navigation sidebar"
              style={{
                display: "inline-flex",
                alignItems: "center",
                justifyContent: "center",
                width: "28px",
                height: "28px",
                border: "1px solid var(--border-light, #162031)",
                borderRadius: "4px",
                background: "transparent",
                color: "var(--text-secondary)",
                cursor: "pointer",
                fontSize: "0.95rem",
                padding: 0,
              }}
            >
              <MenuIcon size={16} />
            </button>
            <div
              className="topbar-search"
              role="button"
              tabIndex={0}
              onClick={openCommandPalette}
              onKeyDown={(e) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  openCommandPalette();
                }
              }}
              style={{ cursor: "pointer" }}
              title={t(
                "topbar.searchPlaceholder",
                "Quick Jump / Search... (Ctrl+K)",
              )}
            >
              <SearchIcon size={14} />
              <input
                type="text"
                placeholder={t(
                  "topbar.searchPlaceholder",
                  "Quick Jump / Search... (Ctrl+K)",
                )}
                className="topbar-search-input"
                readOnly
                style={{ cursor: "pointer" }}
              />
              <kbd
                className="topbar-search-kbd"
                style={{
                  backgroundColor: "rgba(255, 255, 255, 0.08)",
                  border: "1px solid var(--border)",
                  borderRadius: "3px",
                  padding: "0.1rem 0.4rem",
                  fontSize: "0.7rem",
                  color: "var(--text-muted)",
                  fontFamily: "monospace",
                }}
              >
                Ctrl+K
              </kbd>
            </div>
          </div>

          <div
            className="topbar-actions"
            style={{ display: "flex", alignItems: "center", gap: "0.6rem" }}
          >
            <LanguageSelector />
            <button
              type="button"
              className="topbar-btn topbar-shortcuts-btn"
              onClick={openShortcutsModal}
              title={t("topbar.keyboardShortcuts", "Keyboard Shortcuts (?)")}
              aria-label={t(
                "topbar.keyboardShortcuts",
                "Keyboard Shortcuts (?)",
              )}
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: "0.35rem",
                padding: "0.25rem 0.5rem",
                borderRadius: "4px",
                cursor: "pointer",
                fontSize: "0.85rem",
              }}
            >
              <span style={{ fontSize: "1rem", lineHeight: 1 }}>⌨️</span>
              <kbd
                style={{
                  backgroundColor: "rgba(255, 255, 255, 0.08)",
                  border: "1px solid var(--border)",
                  borderRadius: "3px",
                  padding: "0.05rem 0.35rem",
                  fontSize: "0.7rem",
                  color: "var(--text-muted)",
                  fontFamily: "monospace",
                  lineHeight: 1.2,
                }}
              >
                ?
              </kbd>
            </button>
            <button
              className="btn btn-small"
              onClick={() => { setShowGettingStartedModal(true); }}
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: "0.4rem",
                backgroundColor:
                  "var(--accent-bg-medium, rgba(91, 141, 239, 0.12))",
                color: "var(--accent, #5b8def)",
                border:
                  "1px solid var(--accent-border-alert, rgba(91, 141, 239, 0.3))",
                fontWeight: 600,
              }}
              title={t("nav.gettingStarted")}
            >
              🚀 {t("nav.gettingStarted")}
            </button>

            <button
              type="button"
              className="topbar-apikey-btn"
              onClick={(...args: Parameters<typeof handleCopyApiKey>) => { void handleCopyApiKey(...args); }}
              onMouseEnter={(...args: Parameters<typeof handleMouseEnterTopKey>) => { void handleMouseEnterTopKey(...args); }}
              onMouseLeave={handleMouseLeaveTopKey}
              title={t(
                "apiDocs.copyApiKeyTooltip",
                "Click to copy API Key to clipboard",
              )}
            >
              <span style={{ fontSize: "0.85rem" }}>⚿</span>
              <span
                style={{
                  letterSpacing: showTopApiKey ? "0.5px" : "1px",
                  opacity: 0.85,
                  fontFamily: "monospace",
                  fontSize: "0.8rem",
                }}
              >
                {showTopApiKey
                  ? unmaskedTopApiKey ||
                    (generalConfig?.apiKey &&
                    !generalConfig.apiKey.includes("*")
                      ? generalConfig.apiKey
                      : "••••••••••••••••••••••••••••••••")
                  : "••••••••••••••••••••••••••••••••"}
              </span>
            </button>

            <button
              type="button"
              className="topbar-btn"
              onClick={handleToggleTheme}
              title={
                theme === "light"
                  ? t("nav.themeDark", "Switch to Dark Mode")
                  : t("nav.themeLight", "Switch to Light Mode")
              }
              aria-label="Toggle theme"
            >
              {theme === "light" ? <MoonIcon /> : <SunIcon />}
            </button>

            <a
              href="https://github.com/dmzoneill/Leecharr"
              target="_blank"
              rel="noreferrer"
              className="topbar-btn topbar-heart"
              title={t("nav.support", "Support & Donate")}
              aria-label="Support and Donate"
            >
              <HeartIcon size={15} />
            </a>

            {currentUser?.isAuthenticated && (
              <div
                className="topbar-user-profile"
                ref={profileMenuRef}
                style={{
                  position: "relative",
                  display: "flex",
                  alignItems: "center",
                }}
              >
                <button
                  type="button"
                  className="topbar-btn"
                  onClick={() => { setShowProfileMenu(!showProfileMenu); }}
                  title={currentUser.displayName || currentUser.username}
                  aria-expanded={showProfileMenu}
                  style={{
                    display: "inline-flex",
                    alignItems: "center",
                    justifyContent: "center",
                    padding: "2px",
                  }}
                >
                  <div
                    style={{
                      display: "inline-flex",
                      alignItems: "center",
                      justifyContent: "center",
                      width: "24px",
                      height: "24px",
                      borderRadius: "50%",
                      backgroundColor: "var(--bg-hover-elevated, #23324c)",
                      color: "var(--accent, #5b8def)",
                      fontSize: "11px",
                      fontWeight: 700,
                      border: "1px solid var(--border)",
                      overflow: "hidden",
                    }}
                  >
                    {currentUser.avatarUrl ? (
                      <img
                        src={currentUser.avatarUrl}
                        alt={currentUser.displayName || currentUser.username}
                        style={{
                          width: "100%",
                          height: "100%",
                          objectFit: "cover",
                        }}
                      />
                    ) : (
                      (currentUser.displayName || currentUser.username)
                        .charAt(0)
                        .toUpperCase()
                    )}
                  </div>
                </button>

                {showProfileMenu && (
                  <div
                    className="topbar-dropdown"
                    role="button"
                    tabIndex={0}
                    style={{ minWidth: "210px" }}
                    onClick={() => { setShowProfileMenu(false); }}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        setShowProfileMenu(false);
                      }
                    }}
                  >
                    <div
                      style={{
                        padding: "8px 14px",
                        borderBottom: "1px solid var(--border)",
                      }}
                    >
                      <div
                        style={{
                          fontWeight: 600,
                          fontSize: "0.85rem",
                          color: "var(--text-primary)",
                        }}
                      >
                        {currentUser.displayName || currentUser.username}
                      </div>
                      {currentUser.email && (
                        <div
                          style={{
                            fontSize: "0.75rem",
                            color: "var(--text-muted)",
                            marginTop: "2px",
                          }}
                        >
                          {currentUser.email}
                        </div>
                      )}
                    </div>

                    <button
                      type="button"
                      className="topbar-dropdown-item"
                      onClick={() => { guardedNavigate("/system/status"); }}
                    >
                      🖥️ {t("nav.systemStatus", "System Status")}
                    </button>
                    <button
                      type="button"
                      className="topbar-dropdown-item"
                      onClick={() => { guardedNavigate("/settings/host"); }}
                    >
                      ⚙️ {t("nav.settings", "Settings")}
                    </button>
                    <button
                      type="button"
                      className="topbar-dropdown-item"
                      onClick={openCommandPalette}
                    >
                      🔍 {t("nav.commandPalette", "Command Palette (Ctrl+K)")}
                    </button>
                    <button
                      type="button"
                      className="topbar-dropdown-item"
                      onClick={() => { setShowGettingStartedModal(true); }}
                    >
                      🚀 {t("nav.gettingStarted", "Getting Started Guide")}
                    </button>

                    <div className="topbar-dropdown-separator" />

                    <button
                      type="button"
                      className="topbar-dropdown-item topbar-dropdown-danger"
                      onClick={(...args: Parameters<typeof handleLogout>) => { void handleLogout(...args); }}
                    >
                      🚪 {t("nav.signOut", "Sign Out")}
                    </button>
                  </div>
                )}
              </div>
            )}
          </div>
        </header>

        {/* Reconnecting State Notification Banner */}
        {!connected && (
          <div
            role="alert"
            className="signalr-reconnection-banner"
            style={{
              backgroundColor: isReconnecting
                ? "rgba(245, 158, 11, 0.15)"
                : "rgba(239, 68, 68, 0.15)",
              borderBottom: isReconnecting
                ? "1px solid rgba(245, 158, 11, 0.4)"
                : "1px solid rgba(239, 68, 68, 0.4)",
              color: isReconnecting ? "#fbbf24" : "#fca5a5",
              padding: "0.5rem 1.25rem",
              display: "flex",
              alignItems: "center",
              justifyContent: "space-between",
              fontSize: "0.85rem",
              fontWeight: 500,
              zIndex: 1001,
            }}
          >
            <div
              style={{
                display: "flex",
                alignItems: "center",
                gap: "0.6rem",
              }}
            >
              <span
                className="reconnect-pulse-dot"
                style={{
                  width: "8px",
                  height: "8px",
                  borderRadius: "50%",
                  backgroundColor: isReconnecting ? "#f59e0b" : "#ef4444",
                  display: "inline-block",
                  boxShadow: isReconnecting
                    ? "0 0 8px #f59e0b"
                    : "0 0 8px #ef4444",
                  animation: isReconnecting
                    ? "skeleton-pulse 1.5s infinite ease-in-out"
                    : undefined,
                }}
              />
              <span>
                {isReconnecting
                  ? t(
                      "signalr.reconnecting",
                      "Real-time connection lost. Attempting to reconnect...",
                    )
                  : t(
                      "signalr.disconnected",
                      "Disconnected from server. Click Retry Now to reconnect.",
                    )}
              </span>
            </div>
            <button
              type="button"
              onClick={() => { void reconnect(); }}
              className="btn btn-small"
              style={{
                backgroundColor: isReconnecting ? "#f59e0b" : "#ef4444",
                color: isReconnecting ? "#000" : "#fff",
                fontWeight: 600,
                border: "none",
                padding: "0.2rem 0.65rem",
                cursor: "pointer",
                borderRadius: "4px",
                fontSize: "0.75rem",
              }}
            >
              {t("signalr.retryNow", "Retry Now")}
            </button>
          </div>
        )}

        <StorageWriteabilityBanner />

        {/* Declarative React Router Viewport */}
        <main className="app-main">
          <ErrorBoundary title={t("errors.view")}>
            <Routes>
              {/* Dashboard */}
              <Route
                path="/"
                element={
                  <ErrorBoundary title={t("errors.dashboard")}>
                    <div className="content-area" style={{ padding: "1.5rem" }}>
                      <Dashboard
                        torrents={torrents}
                        onNavigateTorrents={() => { guardedNavigate("/torrents"); }}
                        onNavigateSettings={(tab) => { guardedNavigate(`/settings/${tab}`); }
                        }
                      />
                    </div>
                  </ErrorBoundary>
                }
              />
              <Route path="/dashboard" element={<Navigate to="/" replace />} />

              {/* Torrents (Primary Client) */}
              <Route
                path="/torrents"
                element={
                  <ErrorBoundary title={t("errors.torrents")}>
                    <TorrentIndex
                      torrents={torrents}
                      onPause={(...args: Parameters<typeof handlePause>) => { void handlePause(...args); }}
                      onResume={(...args: Parameters<typeof handleResume>) => { void handleResume(...args); }}
                      onDelete={(...args: Parameters<typeof handleDelete>) => { void handleDelete(...args); }}
                      onOpenAddModal={openAddModal}
                      onOpenSearchModal={openSearchModal}
                      onNavigateTab={(nav, subNav) => {
                        if (nav === "settings")
                          guardedNavigate(`/settings/${subNav || "general"}`);
                        else if (nav === "system")
                          guardedNavigate(`/system/${subNav || "status"}`);
                        else if (subNav) guardedNavigate(`/${nav}/${subNav}`);
                        else guardedNavigate(`/${nav}`);
                      }}
                    />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/torrents/add"
                element={
                  <ErrorBoundary title={t("errors.addTorrent")}>
                    <AddTorrentPage
                      onSuccess={() => {
                        navigate("/torrents");
                        refreshServerData();
                      }}
                    />
                  </ErrorBoundary>
                }
              />

              {/* Activity Hub */}
              <Route
                path="/activity"
                element={<Navigate to="/activity/history" replace />}
              />
              <Route
                path="/activity/torrents"
                element={<Navigate to="/torrents" replace />}
              />
              <Route
                path="/activity/add"
                element={<Navigate to="/torrents/add" replace />}
              />
              <Route
                path="/activity/history"
                element={
                  <ErrorBoundary title={t("errors.downloadHistory")}>
                    <DownloadHistory />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/history"
                element={<Navigate to="/activity/history" replace />}
              />
              <Route
                path="/activity/metrics"
                element={
                  <ErrorBoundary title={t("errors.activity")}>
                    <Activity />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/activity/client/:id"
                element={
                  <ErrorBoundary
                    title={t(
                      "errors.downloadClients",
                      "Download Client Torrents",
                    )}
                  >
                    <DownloadClientTorrents />
                  </ErrorBoundary>
                }
              />

              {/* Indexers */}
              <Route
                path="/indexers"
                element={
                  <ErrorBoundary title={t("errors.indexers")}>
                    <Indexers />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/search"
                element={<Navigate to="/indexers" replace />}
              />

              {/* Operational Visualizations */}
              <Route
                path="/peermap"
                element={
                  <ErrorBoundary title={t("errors.peerMap")}>
                    <PeerMap />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/schedule"
                element={
                  <ErrorBoundary title={t("errors.speedSchedule")}>
                    <SpeedSchedule />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/statistics"
                element={
                  <ErrorBoundary title={t("errors.statistics")}>
                    <Statistics />
                  </ErrorBoundary>
                }
              />

              {/* Tracker */}
              <Route
                path="/tracker"
                element={<Navigate to="/tracker/inbuilt" replace />}
              />
              <Route
                path="/tracker/inbuilt"
                element={
                  <ErrorBoundary title={t("errors.trackerServer")}>
                    <TrackerServer />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/trackerboost"
                element={<Navigate to="/tracker/trackerboost" replace />}
              />
              <Route
                path="/boost"
                element={<Navigate to="/tracker/trackerboost" replace />}
              />
              <Route
                path="/downloadplusplus"
                element={<Navigate to="/tracker/trackerboost" replace />}
              />
              <Route
                path="/tracker/trackerboost"
                element={
                  <ErrorBoundary title={t("errors.trackerBoost")}>
                    <TrackerBoost />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/tracker/boost"
                element={<Navigate to="/tracker/trackerboost" replace />}
              />
              <Route
                path="/tracker/metrics"
                element={
                  <ErrorBoundary title={t("errors.trackerMetrics")}>
                    <TrackerMetrics />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/trackermetrics"
                element={<Navigate to="/tracker/metrics" replace />}
              />

              {/* Automation */}
              <Route
                path="/automation"
                element={
                  <ErrorBoundary title={t("errors.automation")}>
                    <AutomationPage />
                  </ErrorBoundary>
                }
              />

              {/* Settings */}
              <Route path="/settings/tags" element={<Tags />} />
              <Route
                path="/settings"
                element={<Navigate to="/settings/general" replace />}
              />
              <Route
                path="/settings/:section"
                element={
                  <ErrorBoundary title={t("errors.settings")}>
                    <Settings />
                  </ErrorBoundary>
                }
              />

              {/* System Diagnostics & Maintenance */}
              <Route
                path="/system"
                element={<Navigate to="/system/status" replace />}
              />
              <Route
                path="/system/status"
                element={
                  <ErrorBoundary title={t("errors.systemStatus")}>
                    <SystemStatus />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/system/resources"
                element={
                  <ErrorBoundary title={t("errors.systemResources")}>
                    <SystemResources />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/system/telemetry"
                element={<Navigate to="/system/resources" replace />}
              />
              <Route
                path="/system/tasks"
                element={
                  <ErrorBoundary title={t("errors.systemTasks")}>
                    <SystemTasks />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/system/backup"
                element={
                  <ErrorBoundary title={t("errors.systemBackup")}>
                    <SystemBackup />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/system/updates"
                element={
                  <ErrorBoundary title={t("errors.systemUpdates")}>
                    <SystemUpdates />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/system/events"
                element={
                  <ErrorBoundary title={t("errors.systemEvents")}>
                    <SystemEvents />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/system/logs"
                element={
                  <ErrorBoundary title={t("errors.systemLogs")}>
                    <SystemLogs />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/system/network"
                element={
                  <ErrorBoundary title={t("errors.systemNetwork")}>
                    <SystemNetwork />
                  </ErrorBoundary>
                }
              />
              {/* Developer Tools */}
              <Route
                path="/developer"
                element={<Navigate to="/developer/database" replace />}
              />
              <Route
                path="/developer/database"
                element={
                  <ErrorBoundary title={t("errors.databaseExplorer")}>
                    <DatabaseExplorer />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/quality"
                element={
                  <ErrorBoundary title={t("errors.qualityDashboard", "Quality Dashboard")}>
                    <DeveloperQuality />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/uml"
                element={
                  <ErrorBoundary title={t("errors.umlDiagrams", "UML Diagrams")}>
                    <DeveloperUml />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/pull-requests"
                element={
                  <ErrorBoundary title={t("errors.pullRequests", "Pull Requests")}>
                    <DeveloperPullRequests />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/issues"
                element={
                  <ErrorBoundary title={t("errors.issues", "Issues & Roadmap")}>
                    <DeveloperIssues />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/testing"
                element={
                  <ErrorBoundary title={t("errors.inAppTestRunner")}>
                    <DeveloperTesting />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/repl"
                element={
                  <ErrorBoundary title={t("errors.interactiveRepl")}>
                    <DeveloperRepl />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/debugger"
                element={
                  <ErrorBoundary title={t("errors.webDebugger")}>
                    <DeveloperDebugger />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/events"
                element={
                  <ErrorBoundary title={t("errors.eventBusWiretap")}>
                    <DeveloperEvents />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/commands"
                element={
                  <ErrorBoundary title={t("errors.commandConsole")}>
                    <DeveloperCommands />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/network"
                element={
                  <ErrorBoundary title={t("errors.networkWiretap")}>
                    <DeveloperNetwork />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/webhooks"
                element={
                  <ErrorBoundary title={t("errors.webhookSandbox")}>
                    <DeveloperWebhooks />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/config"
                element={
                  <ErrorBoundary title={t("errors.configEnvironment")}>
                    <DeveloperConfig />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/terminal"
                element={
                  <ErrorBoundary title={t("errors.terminal")}>
                    <TerminalPage />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/api"
                element={
                  <ErrorBoundary title={t("errors.apiReference")}>
                    <ApiDocsPage />
                  </ErrorBoundary>
                }
              />
              <Route
                path="/developer/diagnostics"
                element={
                  <ErrorBoundary title={t("developer.diagnostics", "Diagnostics")}>
                    <DeveloperDiagnostics />
                  </ErrorBoundary>
                }
              />

              {/* Legacy Navigation Redirects */}
              <Route
                path="/terminal"
                element={<RedirectWithSearch to="/developer/terminal" />}
              />
              <Route
                path="/system/terminal"
                element={<RedirectWithSearch to="/developer/terminal" />}
              />
              <Route
                path="/system/database"
                element={<RedirectWithSearch to="/developer/database" />}
              />
              <Route
                path="/system/api"
                element={<RedirectWithSearch to="/developer/api" />}
              />
              <Route
                path="/system/api-docs"
                element={<RedirectWithSearch to="/developer/api" />}
              />
              <Route
                path="/system/swagger"
                element={<RedirectWithSearch to="/developer/api" />}
              />
              <Route
                path="/api-docs"
                element={<RedirectWithSearch to="/developer/api" />}
              />

              {/* File Browser */}
              <Route
                path="/files"
                element={
                  <ErrorBoundary title={t("errors.fileBrowser")}>
                    <FileBrowser />
                  </ErrorBoundary>
                }
              />

              {/* Fallback */}
              <Route path="*" element={<Navigate to="/" replace />} />
            </Routes>
          </ErrorBoundary>
        </main>

        {/* Bottom Status Bar */}
        <StatusBar connected={connected} isReconnecting={isReconnecting} />
      </div>

      {/* Add Torrent Modal */}
      {showAddModal && (
        <ErrorBoundary title={t("errors.addTorrentModal")}>
          <AddTorrentModal
            isOpen={showAddModal}
            onClose={() => { setShowAddModal(false); }}
            onSuccess={() => {
              setShowAddModal(false);
              refreshServerData();
            }}
          />
        </ErrorBoundary>
      )}

      {/* Indexer Search Modal */}
      {showSearchModal && (
        <ErrorBoundary title={t("errors.searchModal")}>
          <IndexerSearchModal
            onClose={() => { setShowSearchModal(false); }}
            onTorrentAdded={refreshServerData}
          />
        </ErrorBoundary>
      )}

      {/* Getting Started & Setup Guide Modal */}
      <ErrorBoundary title={t("errors.setupGuide")}>
        <GettingStartedModal
          isOpen={showGettingStartedModal}
          onClose={closeGettingStartedModal}
          onNavigateSettings={(tab) => { guardedNavigate(`/settings/${tab}`); }}
          onNavigateTorrents={() => { guardedNavigate("/torrents"); }}
          onNavigateIndexers={() => { guardedNavigate("/indexers"); }}
          instanceUuid={generalConfig?.instanceUuid}
        />
      </ErrorBoundary>

      {/* Discrete Collapsible AI Copilot Drawer */}
      <ErrorBoundary title={t("errors.copilotDrawer")}>
        <AiCopilotDrawer />
      </ErrorBoundary>

      {/* Command Palette (Ctrl+K / Cmd+K) */}
      <ErrorBoundary title={t("errors.commandPalette")}>
        <CommandPalette
          isOpen={showCommandPalette}
          onClose={() => { setShowCommandPalette(false); }}
          onNavigate={guardedNavigate}
          onOpenAddTorrent={openAddModal}
          onOpenIndexerSearch={openSearchModal}
          onOpenShortcuts={openShortcutsModal}
          onOpenGettingStarted={() => { setShowGettingStartedModal(true); }}
        />
      </ErrorBoundary>

      {/* Global Keyboard Shortcuts Cheatsheet Modal (?) */}
      <ErrorBoundary title={t("errors.keyboardShortcuts")}>
        <KeyboardShortcutsModal
          isOpen={showShortcutsModal}
          onClose={() => { setShowShortcutsModal(false); }}
        />
      </ErrorBoundary>

      {/* Idle Lock Modal & Screen Saver */}
      <IdleLockModal
        isOpen={isLocked}
        currentUser={currentUser}
        lockReason={lockReason}
        onUnlock={handleUnlockSession}
        onLogout={(...args: Parameters<typeof handleLogout>) => { void handleLogout(...args); }}
      />
      <IdleCountdownModal
        isOpen={
          isWarning &&
          !isLocked &&
          Boolean(currentUser && location.pathname !== "/login")
        }
        remainingSeconds={remainingSeconds}
        onStayLoggedIn={(...args: Parameters<typeof handleStayLoggedIn>) => { void handleStayLoggedIn(...args); }}
        onLockNow={() => {
          setLockReason("idle");
          lockSession();
        }}
        onLogout={(...args: Parameters<typeof handleLogout>) => { void handleLogout(...args); }}
      />

      {/* Screen Reader Live Telemetry Announcer */}
      <AriaLiveAnnouncer />

      {/* Real-time SignalR Event Dispatcher & Query Synchronizer */}
      <SignalRProvider />

      {/* Global Floating Toast Notifications */}
      <ToastContainer />
    </div>
  );
}

export default App;
