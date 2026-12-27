import { useTranslation } from "../../i18n";
import { useState, useRef } from "react";
import {
  useIndexers,
  useCreateIndexer,
  useUpdateIndexer,
  useDeleteIndexer,
  useBulkDeleteIndexers,
  useTestIndexer,
  useTestDirectIndexer,
  useSyncProwlarr,
  useRssRules,
  useCreateRssRule,
  useUpdateRssRule,
  useDeleteRssRule,
  useSyncRss,
  useGeneralConfig,
  useSaveGeneralConfig,
} from "../../api/hooks";
import type {
  IndexerDefinition,
  IndexerTestResult,
  RssRule,
} from "../../api/types";
import {
  TextInput,
  NumberInput,
  SelectInput,
  Toggle,
  SectionCard,
  ModalTestResultBanner,
} from "./shared";
import { useToast } from "../../context/ToastContext";
import { useConfirm } from "../../context/ConfirmContext";
import { useFocusTrap } from "../../hooks/useFocusTrap";
import { trackIndexerAction } from "../../utils/analytics";
import { ownValue } from "../../utils/recordUtils";

export function normalizeIndexerPayload(
  editing: Partial<IndexerDefinition>,
): IndexerDefinition {
  let categories: number[] = [];
  if (Array.isArray(editing.categories)) {
    categories = (editing.categories as (number | string)[])
      .map((c) => Number(c))
      .filter((n) => !Number.isNaN(n));
  } else if (
    typeof editing.categories === "string" &&
    (editing.categories as string).trim()
  ) {
    categories = (editing.categories as string)
      .split(",")
      .map((s) => Number(s.trim()))
      .filter((n) => !Number.isNaN(n));
  } else if (typeof editing.categories === "number") {
    categories = [editing.categories];
  }

  let url = editing.url?.trim() || "";
  const isProwlarr =
    editing.indexerType === "Prowlarr" ||
    editing.implementation?.includes("Prowlarr") ||
    editing.name?.toLowerCase().includes("prowlarr");

  if (!isProwlarr && editing.apiPath && !url.includes(editing.apiPath)) {
    let baseUrl = url;
    while (baseUrl.endsWith("/")) {
      baseUrl = baseUrl.slice(0, -1);
    }
    const path = editing.apiPath.replace(/^\/+/, "");
    if (path) {
      url = `${baseUrl}/${path}`;
    }
  } else if (isProwlarr) {
    url = url
      .replace(/\/api\/v1\/?$/i, "")
      .replace(/\/api\/?$/i, "");
    while (url.endsWith("/")) {
      url = url.slice(0, -1);
    }
  }

  const name = editing.name?.trim() || editing.indexerType || "Indexer";
  const implementation =
    editing.implementation || `${editing.indexerType || "Prowlarr"}Indexer`;

  return {
    ...editing,
    name,
    url,
    implementation,
    configContract: editing.configContract || "IndexerDefinition",
    categories,
    enable: editing.enable ?? true,
  } as IndexerDefinition;
}

export function parseIndexerIds(input: string): number[] {
  return input
    .split(",")
    .map((s) => Number(s.trim()))
    .filter((n) => !Number.isNaN(n) && n > 0);
}

export function IndexersTab() {
  const { t } = useTranslation();

  const { showToast } = useToast();
  const { data: indexers, isLoading: isIndexersLoading } = useIndexers();
  const { data: rssRules, isLoading: isRssRulesLoading } = useRssRules();
  const { data: generalConfig } = useGeneralConfig();

  const createMutation = useCreateIndexer();
  const updateMutation = useUpdateIndexer();
  const deleteMutation = useDeleteIndexer();
  const bulkDeleteMutation = useBulkDeleteIndexers();
  const testMutation = useTestIndexer();
  const testDirectMutation = useTestDirectIndexer();
  const syncMutation = useSyncProwlarr();
  const saveGeneralMutation = useSaveGeneralConfig();

  const createRuleMutation = useCreateRssRule();
  const updateRuleMutation = useUpdateRssRule();
  const deleteRuleMutation = useDeleteRssRule();
  const syncRssMutation = useSyncRss();

  const [selectedIndexerIds, setSelectedIndexerIds] = useState<Set<number>>(
    new Set(),
  );
  const [editing, setEditing] = useState<Partial<IndexerDefinition> | null>(
    null,
  );
  const [editingRule, setEditingRule] = useState<Partial<RssRule> | null>(null);
  const [rawIndexerIds, setRawIndexerIds] = useState<string>("");
  const confirm = useConfirm();

  const initialIndexerRef = useRef<string>("");
  const initialRuleRef = useRef<string>("");
  const initialRawIndexerIdsRef = useRef<string>("");

  const handleCloseIndexerModal = async () => {
    const isDirty = Boolean(
      editing &&
      initialIndexerRef.current &&
      JSON.stringify(editing) !== initialIndexerRef.current,
    );
    if (isDirty) {
      const ok = await confirm({
        title: t("settingsTabs.shared.unsavedChangesTitle"),
        message: t("settingsTabs.shared.unsavedChangesDesc"),
        confirmText: t("settingsTabs.shared.discardAndLeave"),
        cancelText: t("settingsTabs.shared.stayOnPage"),
        danger: true,
      });
      if (!ok) return;
    }
    setEditing(null);
    setModalTestResult(null);
  };

  const handleCloseRuleModal = async () => {
    const isDirty = Boolean(
      editingRule &&
      initialRuleRef.current &&
      (JSON.stringify(editingRule) !== initialRuleRef.current ||
        rawIndexerIds !== initialRawIndexerIdsRef.current),
    );
    if (isDirty) {
      const ok = await confirm({
        title: t("settingsTabs.shared.unsavedChangesTitle"),
        message: t("settingsTabs.shared.unsavedChangesDesc"),
        confirmText: t("settingsTabs.shared.discardAndLeave"),
        cancelText: t("settingsTabs.shared.stayOnPage"),
        danger: true,
      });
      if (!ok) return;
    }
    setEditingRule(null);
    setRawIndexerIds("");
  };

  const indexerTrapRef = useFocusTrap<HTMLDivElement>({
    isOpen: Boolean(editing),
    onClose: (...args: Parameters<typeof handleCloseIndexerModal>) => { void handleCloseIndexerModal(...args); },
  });

  const ruleTrapRef = useFocusTrap<HTMLDivElement>({
    isOpen: Boolean(editingRule),
    onClose: (...args: Parameters<typeof handleCloseRuleModal>) => { void handleCloseRuleModal(...args); },
  });

  const [testResults, setTestResults] = useState<
    Record<number, boolean | null>
  >({});
  const [modalTestResult, setModalTestResult] =
    useState<IndexerTestResult | null>(null);

  const defaultIndexer: Partial<IndexerDefinition> = {
    name: "Prowlarr",
    indexerType: "Prowlarr",
    url: "https://prowlarr:9696",
    apiKey: "",
    apiPath: "/api",
    enableRss: true,
    enableSearch: true,
    categories: "",
    downloadClientId: 0,
    enable: true,
  };

  const defaultRssRule: Partial<RssRule> = {
    name: t("settingsTabs.indexers.newRssRule"),
    isEnabled: true,
    mustContain: "",
    mustNotContain: "",
    minSeeders: 1,
    minSizeBytes: 0,
    maxSizeBytes: 0,
    maxAgeDays: 0,
    freeleechOnly: false,
    categoryId: 0,
    indexerIds: [],
  };

  const handleSave = () => {
    if (!editing) return;
    if (!editing.name?.trim()) {
      showToast(
        t("settingsTabs.indexers.nameRequired", "Name is required"),
        "error",
      );
      return;
    }
    if (!editing.url?.trim()) {
      showToast(
        t("settingsTabs.indexers.urlRequired", "URL is required"),
        "error",
      );
      return;
    }
    if (editing.indexerType === "Prowlarr" && !editing.id) {
      syncMutation.mutate(
        {
          url: editing.url || "http://localhost:9696",
          apiKey: editing.apiKey || "",
        },
        {
          onSuccess: (data) => {
            trackIndexerAction("sync", "Prowlarr", true);
            showToast(
              t("settingsTabs.indexers.syncedProwlarr", {
                count: data.syncedCount,
                defaultValue: `Synced ${data.syncedCount} indexers from Prowlarr`,
              }),
              "success",
            );
            setEditing(null);
            setModalTestResult(null);
          },
          onError: (err) => {
            trackIndexerAction("sync", "Prowlarr", false);
            showToast(
              err.message || t("settingsTabs.indexers.syncProwlarrFailed"),
              "error",
            );
          },
        },
      );
      return;
    }
    const payload = normalizeIndexerPayload(editing);
    if (editing.id) {
      updateMutation.mutate(payload, {
        onSuccess: () => {
          trackIndexerAction("edit", payload.indexerType || "Prowlarr", true);
          showToast(
            t("settingsTabs.indexers.indexerUpdated", {
              name: payload.name,
              defaultValue: `Indexer "${payload.name}" updated`,
            }),
            "success",
          );
          const isProwlarr =
            editing.indexerType === "Prowlarr" ||
            editing.implementation?.includes("Prowlarr") ||
            editing.name?.toLowerCase().includes("prowlarr");
          if (isProwlarr) {
            const syncParams =
              editing.apiKey && !editing.apiKey.includes("*")
                ? {
                    url: payload.url || editing.url || "http://localhost:9696",
                    apiKey: editing.apiKey,
                  }
                : undefined;
            syncMutation.mutate(syncParams, {
              onSuccess: (data) => {
                trackIndexerAction("sync", "Prowlarr", true);
                showToast(
                  t("settingsTabs.indexers.syncedProwlarr", {
                    count: data.syncedCount,
                    defaultValue: `Synced ${data.syncedCount} indexers from Prowlarr`,
                  }),
                  "success",
                );
              },
              onError: (err: unknown) => {
                trackIndexerAction("sync", "Prowlarr", false);
                const errObj = err as Error | null;
                showToast(
                  errObj?.message ||
                    t("settingsTabs.indexers.syncProwlarrFailed"),
                  "error",
                );
              },
            });
          }
          setEditing(null);
          setModalTestResult(null);
        },
        onError: (err: unknown) => {
          trackIndexerAction("edit", payload.indexerType || "Prowlarr", false);
          const errObj = err as Error | null;
          showToast(
            errObj?.message ||
              t(
                "settingsTabs.indexers.updateFailed",
                "Failed to update indexer",
              ),
            "error",
          );
        },
      });
    } else {
      createMutation.mutate(payload, {
        onSuccess: () => {
          trackIndexerAction("add", payload.indexerType || "Prowlarr", true);
          showToast(
            t("settingsTabs.indexers.indexerCreated", {
              name: payload.name,
              defaultValue: `Indexer "${payload.name}" created`,
            }),
            "success",
          );
          setEditing(null);
          setModalTestResult(null);
        },
        onError: (err: unknown) => {
          trackIndexerAction("add", payload.indexerType || "Prowlarr", false);
          const errObj = err as Error | null;
          showToast(
            errObj?.message ||
              t(
                "settingsTabs.indexers.createFailed",
                "Failed to create indexer",
              ),
            "error",
          );
        },
      });
    }
  };

  const handleSaveRule = () => {
    if (!editingRule) return;
    if (!editingRule.name?.trim()) {
      showToast(
        t("settingsTabs.indexers.ruleNameRequired", "Rule name is required"),
        "error",
      );
      return;
    }
    const name = editingRule.name.trim();
    const ids = parseIndexerIds(rawIndexerIds);
    const payload: RssRule = {
      id: editingRule.id || 0,
      name,
      isEnabled: editingRule.isEnabled ?? true,
      mustContain: editingRule.mustContain || "",
      mustNotContain: editingRule.mustNotContain || "",
      minSeeders: Number(editingRule.minSeeders) || 0,
      minSizeBytes: Number(editingRule.minSizeBytes) || 0,
      maxSizeBytes: Number(editingRule.maxSizeBytes) || 0,
      maxAgeDays: Number(editingRule.maxAgeDays) || 0,
      freeleechOnly: Boolean(editingRule.freeleechOnly),
      categoryId: Number(editingRule.categoryId) || 0,
      indexerIds: ids,
    };

    if (editingRule.id) {
      updateRuleMutation.mutate(payload, {
        onSuccess: () => {
          showToast(
            t("settingsTabs.indexers.rssRuleUpdated", { name }),
            "success",
          );
          setEditingRule(null);
          setRawIndexerIds("");
        },
        onError: (err: unknown) => {
          const errObj = err as Error | null;
          showToast(
            errObj?.message || t("settingsTabs.indexers.rssRuleUpdateFailed"),
            "error",
          );
        },
      });
    } else {
      createRuleMutation.mutate(payload, {
        onSuccess: () => {
          showToast(
            t("settingsTabs.indexers.rssRuleCreated", { name }),
            "success",
          );
          setEditingRule(null);
          setRawIndexerIds("");
        },
        onError: (err: unknown) => {
          const errObj = err as Error | null;
          showToast(
            errObj?.message || t("settingsTabs.indexers.rssRuleCreateFailed"),
            "error",
          );
        },
      });
    }
  };

  const handleTest = (id: number) => {
    setTestResults((prev) => ({ ...prev, [id]: null }));
    testMutation.mutate(id, {
      onSuccess: (data) => {
        trackIndexerAction("test", "indexer", data.success);
        setTestResults((prev) => ({ ...prev, [id]: data.success }));
      },
      onError: () => {
        trackIndexerAction("test", "indexer", false);
        setTestResults((prev) => ({ ...prev, [id]: false }));
      },
    });
  };

  const handleModalTest = () => {
    if (!editing) return;
    setModalTestResult(null);
    const payload = normalizeIndexerPayload(editing);
    testDirectMutation.mutate(payload, {
      onSuccess: (res) => {
        trackIndexerAction(
          "test",
          payload.indexerType || "indexer",
          res.success,
        );
        setModalTestResult(res);
      },
      onError: (err) => {
        trackIndexerAction("test", payload.indexerType || "indexer", false);
        setModalTestResult({
          success: false,
          message:
            err.message || t("settingsTabs.indexers.failedToTestConnection"),
        });
      },
    });
  };

  const handleSyncProwlarrNow = () => {
    syncMutation.mutate(undefined, {
      onSuccess: (data) => {
        trackIndexerAction("sync", "Prowlarr", true);
        showToast(
          t("settingsTabs.indexers.syncedProwlarr", {
            count: data.syncedCount,
            defaultValue: `Synced ${data.syncedCount} indexers from Prowlarr`,
          }),
          "success",
        );
      },
      onError: (err: unknown) => {
        trackIndexerAction("sync", "Prowlarr", false);
        const errObj = err as Error | null;
        showToast(
          errObj?.message || t("settingsTabs.indexers.syncProwlarrFailed"),
          "error",
        );
      },
    });
  };

  const prowlarrSyncEnabled = generalConfig?.prowlarrSyncEnabled ?? true;

  const handleProwlarrSyncEnabledChange = (enabled: boolean) => {
    if (!generalConfig) {
      return;
    }

    saveGeneralMutation.mutate(
      { ...generalConfig, prowlarrSyncEnabled: enabled },
      {
        onSuccess: () => {
          showToast(
            t(
              "settingsTabs.indexers.prowlarrSyncSettingSaved",
              "Prowlarr sync setting saved",
            ),
            "success",
          );
        },
        onError: (err) => {
          showToast(
            err.message ||
              t(
                "settingsTabs.indexers.prowlarrSyncSettingFailed",
                "Failed to save Prowlarr sync setting",
              ),
            "error",
          );
        },
      },
    );
  };

  const handleSyncRssNow = () => {
    syncRssMutation.mutate(undefined, {
      onSuccess: (res) => {
        showToast(
          t("settingsTabs.indexers.rssSyncComplete", {
            grabbedCount: res.grabbedCount,
          }),
          "success",
        );
      },
      onError: (err: unknown) => {
        const errObj = err as Error | null;
        showToast(
          errObj?.message || t("settingsTabs.indexers.rssSyncFailed"),
          "error",
        );
      },
    });
  };

  const allIndexerIds = (indexers ?? []).map((idx) => idx.id);
  const isAllSelected =
    allIndexerIds.length > 0 &&
    allIndexerIds.every((id) => selectedIndexerIds.has(id));
  const isSomeSelected =
    allIndexerIds.some((id) => selectedIndexerIds.has(id)) && !isAllSelected;

  const handleToggleSelectAll = () => {
    if (isAllSelected) {
      setSelectedIndexerIds(new Set());
    } else {
      setSelectedIndexerIds(new Set(allIndexerIds));
    }
  };

  const handleToggleSelect = (id: number) => {
    setSelectedIndexerIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) {
        next.delete(id);
      } else {
        next.add(id);
      }
      return next;
    });
  };

  const handleBulkDelete = async () => {
    if (selectedIndexerIds.size === 0) return;
    const count = selectedIndexerIds.size;
    const ok = await confirm({
      title: t(
        "settingsTabs.indexers.deleteSelectedTitle",
        "Delete Selected Indexers",
      ),
      message: t(
        "settingsTabs.indexers.deleteSelectedConfirmMessage",
        { count },
        `Are you sure you want to delete ${count} selected indexer(s)?`,
      ),
      danger: true,
      confirmText: t("settingsTabs.categories.deleteConfirm", "Delete"),
    });
    if (!ok) return;

    const idsToDelete = Array.from(selectedIndexerIds);
    bulkDeleteMutation.mutate(idsToDelete, {
      onSuccess: (res) => {
        setSelectedIndexerIds(new Set());
        trackIndexerAction("delete", "indexer", true);
        showToast(
          t(
            "settingsTabs.indexers.bulkDeleteSuccess",
            { count: res?.count},
            `Deleted ${res?.count} indexer(s)`,
          ),
          "info",
        );
      },
      onError: (err: unknown) => {
        trackIndexerAction("delete", "indexer", false);
        const errObj = err as Error | null;
        showToast(
          errObj?.message ||
            t(
              "settingsTabs.indexers.bulkDeleteFailed",
              "Failed to delete selected indexers",
            ),
          "error",
        );
      },
    });
  };

  if (isIndexersLoading || isRssRulesLoading)
    return <div className="loading">{t("settingsTabs.indexers.loading")}</div>;

  return (
    <>
      <SectionCard
        title={t("settingsTabs.indexers.torznabTitle")}
        description={t("settingsTabs.indexers.torznabDesc")}
      >
        <div
          style={{
            display: "flex",
            justifyContent: "space-between",
            alignItems: "center",
            flexWrap: "wrap",
            gap: "0.75rem",
            marginBottom: "1rem",
          }}
        >
          <div
            style={{
              display: "flex",
              alignItems: "center",
              gap: "0.75rem",
            }}
          >
            {indexers && indexers.length > 0 && (
              <>
                <label
                  style={{
                    display: "inline-flex",
                    alignItems: "center",
                    gap: "0.4rem",
                    cursor: "pointer",
                    fontSize: "0.85rem",
                    userSelect: "none",
                  }}
                >
                  <input
                    type="checkbox"
                    className="torrent-checkbox"
                    checked={isAllSelected}
                    ref={(el) => {
                      if (el) el.indeterminate = isSomeSelected;
                    }}
                    onChange={handleToggleSelectAll}
                    aria-label={t(
                      "settingsTabs.indexers.selectAll",
                      "Select All",
                    )}
                  />
                  <span>
                    {isAllSelected
                      ? t("settingsTabs.indexers.deselectAll", "Deselect All")
                      : t("settingsTabs.indexers.selectAll", "Select All")}
                  </span>
                </label>
                {selectedIndexerIds.size > 0 && (
                  <>
                    <span className="bulk-actions-count">
                      {t("settingsTabs.indexers.selectedCount", {
                        count: selectedIndexerIds.size,
                      })}
                    </span>
                    <button
                      type="button"
                      className="btn btn-danger btn-small"
                      onClick={(...args: Parameters<typeof handleBulkDelete>) => { void handleBulkDelete(...args); }}
                      disabled={bulkDeleteMutation.isPending}
                    >
                      {bulkDeleteMutation.isPending
                        ? t(
                            "settingsTabs.indexers.deletingSelected",
                            "Deleting...",
                          )
                        : t(
                            "settingsTabs.indexers.deleteSelected",
                            "Delete Selected",
                          )}
                    </button>
                  </>
                )}
              </>
            )}
          </div>

          <div
            style={{
              display: "flex",
              alignItems: "center",
              gap: "0.75rem",
              flexWrap: "wrap",
            }}
          >
            <Toggle
              label={t(
                "settingsTabs.indexers.prowlarrSyncEnabled",
                "Enable Prowlarr sync",
              )}
              checked={prowlarrSyncEnabled}
              onChange={handleProwlarrSyncEnabledChange}
              hint={t(
                "settingsTabs.indexers.prowlarrSyncEnabledHint",
                "Automatically sync indexers from configured Prowlarr instances.",
              )}
            />
            <button
              type="button"
              className="btn btn-outline btn-small"
              onClick={handleSyncProwlarrNow}
              disabled={
                syncMutation.isPending ||
                saveGeneralMutation.isPending ||
                !prowlarrSyncEnabled
              }
            >
              {syncMutation.isPending
                ? t("settingsTabs.indexers.syncingProwlarr")
                : t("settingsTabs.indexers.syncProwlarr")}
            </button>
          </div>
        </div>

        <div className="provider-cards">
          {indexers?.map((idx) => {
            const isSelected = selectedIndexerIds.has(idx.id);
            return (
              <div
                key={idx.id}
                className={`provider-card ${isSelected ? "provider-card-selected" : ""}`}
                role="button"
                tabIndex={0}
                onClick={() => {
                  const initial = { ...idx };
                  initialIndexerRef.current = JSON.stringify(initial);
                  setEditing(initial);
                  setModalTestResult(null);
                }}
                onKeyDown={(e) => {
                  if (e.key === "Enter" || e.key === " ") {
                    e.preventDefault();
                    const initial = { ...idx };
                    initialIndexerRef.current = JSON.stringify(initial);
                    setEditing(initial);
                    setModalTestResult(null);
                  }
                }}
              >
                <div className="provider-card-actions">
                  {idx.url && (
                    <a
                      href={idx.url}
                      target="_blank"
                      rel="noopener noreferrer"
                      className="provider-card-action"
                      title={t("settingsTabs.indexers.openWebUI", {
                        name: idx.name,
                        url: idx.url,
                      })}
                      onClick={(e) => { e.stopPropagation(); }}
                      style={{ textDecoration: "none", color: "inherit" }}
                    >
                      ↗
                    </a>
                  )}
                  <button
                    className="provider-card-action"
                    title={t("settingsTabs.indexers.testConnection")}
                    onClick={(e) => {
                      e.stopPropagation();
                      handleTest(idx.id);
                    }}
                  >
                    ✓
                  </button>
                  <button
                    className="provider-card-action provider-card-action-danger"
                    title={t("settingsTabs.indexers.deleteIndexer")}
                    onClick={(e) => { void (async () => {
                      e.stopPropagation();
                      const ok = await confirm({
                        title: t("settingsTabs.indexers.deleteIndexer"),
                        message: t(
                          "settingsTabs.indexers.deleteIndexerConfirmMessage",
                          { name: idx.name },
                        ),
                        danger: true,
                        confirmText: t("settingsTabs.categories.deleteConfirm"),
                      });
                      if (!ok) return;

                      deleteMutation.mutate(idx.id, {
                        onSuccess: () => {
                          setSelectedIndexerIds((prev) => {
                            if (!prev.has(idx.id)) return prev;
                            const next = new Set(prev);
                            next.delete(idx.id);
                            return next;
                          });
                          trackIndexerAction(
                            "delete",
                            idx.indexerType || "indexer",
                            true,
                          );
                          showToast(
                            t("settingsTabs.indexers.indexerDeleted", {
                              name: idx.name,
                            }),
                            "info",
                          );
                        },
                        onError: (err: unknown) => {
                          trackIndexerAction(
                            "delete",
                            idx.indexerType || "indexer",
                            false,
                          );
                          const errObj = err as Error | null;
                          showToast(
                            errObj?.message ||
                              t("settingsTabs.indexers.deleteIndexerFailed"),
                            "error",
                          );
                        },
                      });
                    })(); }}
                  >
                    ✕
                  </button>
                </div>
                <div
                  style={{
                    display: "flex",
                    alignItems: "center",
                    gap: "0.5rem",
                    marginBottom: "0.75rem",
                  }}
                >
                  <input
                    type="checkbox"
                    className="torrent-checkbox"
                    checked={isSelected}
                    onChange={(e) => {
                      e.stopPropagation();
                      handleToggleSelect(idx.id);
                    }}
                    onClick={(e) => { e.stopPropagation(); }}
                    aria-label={`Select ${idx.name}`}
                  />
                  <div
                    className="provider-card-name"
                    style={{ margin: 0, paddingRight: "1.5rem", flex: 1 }}
                  >
                    {idx.name}
                  </div>
                </div>
              <div className="provider-card-badges">
                <span className="provider-card-badge provider-card-badge-green">
                  {t(
                    `settingsTabs.indexers.${idx.indexerType.toLowerCase() || "torznab"}`,
                    idx.indexerType,
                  )}
                </span>
                {idx.enableRss && (
                  <span className="provider-card-badge provider-card-badge-blue">
                    {t("settingsTabs.indexers.badgeRss")}
                  </span>
                )}
                {idx.enableSearch && (
                  <span className="provider-card-badge provider-card-badge-blue">
                    {t("settingsTabs.indexers.badgeSearch")}
                  </span>
                )}
              </div>
              <div className="provider-card-info">{idx.url}</div>
              {testResults[idx.id] === true && (
                <div className="provider-card-test provider-card-test-ok">
                  {t("settingsTabs.indexers.connectionPassed")}
                </div>
              )}
              {testResults[idx.id] === false && (
                <div className="provider-card-test provider-card-test-fail">
                  {t("settingsTabs.indexers.connectionFailed")}
                </div>
              )}
              {testResults[idx.id] === null && (
                <div className="provider-card-test provider-card-test-pending">
                  {t("settingsTabs.notifications.testing")}
                </div>
              )}
            </div>
          );
        })}
          <div
            className="provider-card-add"
            role="button"
            tabIndex={0}
            onClick={() => {
              const initial = { ...defaultIndexer };
              initialIndexerRef.current = JSON.stringify(initial);
              setEditing(initial);
              setModalTestResult(null);
            }}
            onKeyDown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.preventDefault();
                const initial = { ...defaultIndexer };
                initialIndexerRef.current = JSON.stringify(initial);
                setEditing(initial);
                setModalTestResult(null);
              }
            }}
            title={t("settingsTabs.indexers.addIndexer")}
          >
            <span className="provider-card-add-icon">+</span>
          </div>
        </div>
      </SectionCard>

      <SectionCard
        title={t("settingsTabs.indexers.rssRulesTitle")}
        description={t("settingsTabs.indexers.rssRulesDesc")}
      >
        <div
          style={{
            display: "flex",
            justifyContent: "flex-end",
            marginBottom: "1rem",
          }}
        >
          <button
            type="button"
            className="btn btn-outline btn-small"
            onClick={handleSyncRssNow}
            disabled={syncRssMutation.isPending}
          >
            {syncRssMutation.isPending
              ? t("settingsTabs.indexers.syncingRss")
              : t("settingsTabs.indexers.syncRssNow")}
          </button>
        </div>

        <div className="provider-cards">
          {rssRules?.map((rule) => (
            <div
              key={rule.id}
              className="provider-card"
              role="button"
              tabIndex={0}
              onClick={() => {
                const initial = { ...rule };
                const rawIds = Array.isArray(initial.indexerIds)
                  ? initial.indexerIds.join(", ")
                  : "";
                initialRuleRef.current = JSON.stringify(initial);
                initialRawIndexerIdsRef.current = rawIds;
                setEditingRule(initial);
                setRawIndexerIds(rawIds);
              }}
              onKeyDown={(e) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  const initial = { ...rule };
                  const rawIds = Array.isArray(initial.indexerIds)
                    ? initial.indexerIds.join(", ")
                    : "";
                  initialRuleRef.current = JSON.stringify(initial);
                  initialRawIndexerIdsRef.current = rawIds;
                  setEditingRule(initial);
                  setRawIndexerIds(rawIds);
                }
              }}
            >
              <div className="provider-card-actions">
                <button
                  className="provider-card-action provider-card-action-danger"
                  title={t("settingsTabs.indexers.deleteRssRule")}
                  onClick={(e) => { void (async () => {
                    e.stopPropagation();
                    const ok = await confirm({
                      title: t("settingsTabs.indexers.deleteRssRule"),
                      message: `Are you sure you want to delete the RSS rule "${rule.name}"?`,
                      danger: true,
                      confirmText: t("settingsTabs.categories.deleteConfirm"),
                    });
                    if (!ok) return;

                    deleteRuleMutation.mutate(rule.id, {
                      onSuccess: () => { showToast(
                          t("settingsTabs.indexers.rssRuleDeleted", {
                            name: rule.name,
                            defaultValue: `RSS Rule "${rule.name}" deleted`,
                          }),
                          "info",
                        ); },
                      onError: (err: unknown) => {
                        const errObj = err as Error | null;
                        showToast(
                          errObj?.message ||
                            t("settingsTabs.indexers.deleteRssRuleFailed"),
                          "error",
                        );
                      },
                    });
                  })(); }}
                >
                  &#x2715;
                </button>
              </div>
              <div className="provider-card-name">{rule.name}</div>
              <div className="provider-card-badges">
                <span
                  className={`provider-card-badge ${
                    rule.isEnabled
                      ? "provider-card-badge-green"
                      : "provider-card-badge-gray"
                  }`}
                >
                  {rule.isEnabled
                    ? t("settingsTabs.indexers.enabled")
                    : t("settingsTabs.categories.table.disabled")}
                </span>
                {rule.minSeeders > 0 && (
                  <span className="provider-card-badge provider-card-badge-blue">
                    ≥ {rule.minSeeders} seeds
                  </span>
                )}
                {rule.freeleechOnly && (
                  <span className="provider-card-badge provider-card-badge-gold">
                    {t("settingsTabs.indexers.freeleech")}
                  </span>
                )}
                {rule.maxAgeDays != null && rule.maxAgeDays > 0 && (
                  <span className="provider-card-badge provider-card-badge-blue">
                    ≤ {rule.maxAgeDays}d
                  </span>
                )}
                {rule.categoryId > 0 && (
                  <span className="provider-card-badge provider-card-badge-blue">
                    Cat: {rule.categoryId}
                  </span>
                )}
                <span className="provider-card-badge provider-card-badge-blue">
                  {rule.indexerIds && rule.indexerIds.length > 0
                    ? `${rule.indexerIds.length} Indexers`
                    : t("settingsTabs.indexers.allIndexers")}
                </span>
              </div>
              <div className="provider-card-info">
                {rule.mustContain && (
                  <div style={{ wordBreak: "break-all" }}>
                    <strong>{t("settingsTabs.indexers.mustContain")}</strong>{" "}
                    <code>{rule.mustContain}</code>
                  </div>
                )}
                {rule.mustNotContain && (
                  <div style={{ wordBreak: "break-all" }}>
                    <strong>{t("settingsTabs.indexers.mustNotContain")}</strong>{" "}
                    <code>{rule.mustNotContain}</code>
                  </div>
                )}
                {!rule.mustContain && !rule.mustNotContain && (
                  <div>{t("settingsTabs.indexers.catchAllRule")}</div>
                )}
              </div>
            </div>
          ))}
          <div
            className="provider-card-add"
            role="button"
            tabIndex={0}
            onClick={() => {
              const initial = { ...defaultRssRule };
              const rawIds = Array.isArray(initial.indexerIds)
                ? initial.indexerIds.join(", ")
                : "";
              initialRuleRef.current = JSON.stringify(initial);
              initialRawIndexerIdsRef.current = rawIds;
              setEditingRule(initial);
              setRawIndexerIds(rawIds);
            }}
            onKeyDown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.preventDefault();
                const initial = { ...defaultRssRule };
                const rawIds = Array.isArray(initial.indexerIds)
                  ? initial.indexerIds.join(", ")
                  : "";
                initialRuleRef.current = JSON.stringify(initial);
                initialRawIndexerIdsRef.current = rawIds;
                setEditingRule(initial);
                setRawIndexerIds(rawIds);
              }
            }}
            title={t("settingsTabs.indexers.addRssRule")}
          >
            <span className="provider-card-add-icon">+</span>
          </div>
        </div>
      </SectionCard>

      {editing && (
        <div
          className="modal-overlay"
          onClick={(...args: Parameters<typeof handleCloseIndexerModal>) => { void handleCloseIndexerModal(...args); }}
          role="dialog"
          aria-modal="true"
        >
          <div
            ref={indexerTrapRef}
            className="modal"
            role="button"
            tabIndex={0}
            onClick={(e) => { e.stopPropagation(); }}
            onKeyDown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.stopPropagation();
              }
            }}
            style={{
              maxWidth: 520,
              borderRadius: "8px",
              boxShadow: "0 16px 40px rgba(0,0,0,0.7)",
              border: "1px solid var(--border)",
            }}
          >
            <div
              className="modal-title"
              style={{ fontSize: "1.2rem", marginBottom: "1rem" }}
            >
              {editing.id
                ? t("settingsTabs.indexers.editIndexerTitle")
                : t("settingsTabs.indexers.addIndexer")}
            </div>
            <TextInput
              label={t("settingsTabs.categories.table.name")}
              value={editing.name || ""}
              onChange={(v) => {
                setEditing({ ...editing, name: v });
                setModalTestResult(null);
              }}
              placeholder={t("settingsTabs.indexers.namePlaceholder")}
            />
            <SelectInput
              label={t("settingsTabs.indexers.typeLabel")}
              value={editing.indexerType || "Prowlarr"}
              onChange={(v) => {
                const defaults: Record<string, string> = {
                  Prowlarr: "http://localhost:9696",
                  Torznab: "http://localhost:9117",
                  Newznab: "http://localhost:5076",
                };
                setEditing({
                  ...editing,
                  indexerType: v,
                  url: ownValue(defaults, v) || editing.url || "",
                });
                setModalTestResult(null);
              }}
              options={[
                {
                  value: "Prowlarr",
                  label: t("settingsTabs.indexers.prowlarr"),
                },
                {
                  value: "Torznab",
                  label: t("settingsTabs.indexers.torznab"),
                },
                {
                  value: "Newznab",
                  label: t("settingsTabs.indexers.newznab"),
                },
              ]}
            />
            <TextInput
              label={t("settingsTabs.indexers.urlLabel")}
              value={editing.url || ""}
              onChange={(v) => {
                setEditing({ ...editing, url: v });
                setModalTestResult(null);
              }}
              placeholder="http://localhost:9696"
            />
            <TextInput
              label={t("settingsTabs.indexers.apiKeyLabel")}
              value={editing.apiKey || ""}
              onChange={(v) => {
                setEditing({ ...editing, apiKey: v });
                setModalTestResult(null);
              }}
              type="password"
            />
            <TextInput
              label={t("settingsTabs.indexers.apiPathLabel")}
              value={editing.apiPath || "/api"}
              onChange={(v) => {
                setEditing({ ...editing, apiPath: v });
                setModalTestResult(null);
              }}
              placeholder="api"
            />
            <TextInput
              label={t("settingsTabs.indexers.categoriesLabel")}
              value={
                Array.isArray(editing.categories)
                  ? editing.categories.join(",")
                  : editing.categories || ""
              }
              onChange={(v) => {
                setEditing({ ...editing, categories: v });
                setModalTestResult(null);
              }}
              placeholder="2000,5000"
            />
            <Toggle
              label={t("settingsTabs.indexers.enableLabel")}
              checked={editing.enable ?? true}
              onChange={(v) => {
                setEditing({ ...editing, enable: v });
                setModalTestResult(null);
              }}
            />
            <Toggle
              label={t("settingsTabs.indexers.badgeRss")}
              checked={editing.enableRss ?? true}
              onChange={(v) => {
                setEditing({ ...editing, enableRss: v });
                setModalTestResult(null);
              }}
            />
            <Toggle
              label={t("settingsTabs.indexers.badgeSearch")}
              checked={editing.enableSearch ?? true}
              onChange={(v) => {
                setEditing({ ...editing, enableSearch: v });
                setModalTestResult(null);
              }}
            />

            {testDirectMutation.isPending && (
              <div
                style={{
                  marginTop: "1rem",
                  padding: "0.75rem 1rem",
                  borderRadius: "6px",
                  fontSize: "0.875rem",
                  backgroundColor: "rgba(200, 168, 78, 0.12)",
                  color: "var(--accent, #c8a84e)",
                  border: "1px solid rgba(200, 168, 78, 0.35)",
                  display: "flex",
                  alignItems: "center",
                  gap: "0.5rem",
                }}
              >
                <span>Testing connection to {editing.url || "indexer"}...</span>
              </div>
            )}

            {!testDirectMutation.isPending && (
              <ModalTestResultBanner result={modalTestResult} />
            )}

            {(createMutation.isError || updateMutation.isError) && (
              <div className="modal-error">
                {(createMutation.error || updateMutation.error)?.message}
              </div>
            )}
            <div
              className="modal-actions"
              style={{
                display: "flex",
                justifyContent: "space-between",
                alignItems: "center",
                marginTop: "1.5rem",
              }}
            >
              <button
                type="button"
                className="btn btn-outline btn-small"
                onClick={handleModalTest}
                disabled={testDirectMutation.isPending}
              >
                {testDirectMutation.isPending
                  ? t("settingsTabs.notifications.testing")
                  : t("settingsTabs.indexers.testConnection")}
              </button>
              <div style={{ display: "flex", gap: "0.5rem" }}>
                <button
                  type="button"
                  className="btn btn-outline btn-small"
                  onClick={(...args: Parameters<typeof handleCloseIndexerModal>) => { void handleCloseIndexerModal(...args); }}
                >
                  {t("settingsTabs.categories.modal.cancel")}
                </button>
                <button
                  className="btn btn-primary btn-small"
                  onClick={handleSave}
                  disabled={
                    createMutation.isPending ||
                    updateMutation.isPending ||
                    syncMutation.isPending
                  }
                >
                  {createMutation.isPending ||
                  updateMutation.isPending ||
                  syncMutation.isPending
                    ? t("settingsTabs.categories.modal.saving")
                    : t("settingsTabs.notifications.save")}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {editingRule && (
        <div
          className="modal-overlay"
          onClick={(...args: Parameters<typeof handleCloseRuleModal>) => { void handleCloseRuleModal(...args); }}
          role="dialog"
          aria-modal="true"
        >
          <div
            ref={ruleTrapRef}
            className="modal"
            role="button"
            tabIndex={0}
            onClick={(e) => { e.stopPropagation(); }}
            onKeyDown={(e) => {
              if (e.key === "Enter" || e.key === " ") {
                e.stopPropagation();
              }
            }}
            style={{
              maxWidth: 520,
              borderRadius: "8px",
              boxShadow: "0 16px 40px rgba(0,0,0,0.7)",
              border: "1px solid var(--border)",
            }}
          >
            <div
              className="modal-title"
              style={{ fontSize: "1.2rem", marginBottom: "1rem" }}
            >
              {editingRule.id
                ? t("settingsTabs.indexers.editRssRuleTitle")
                : t("settingsTabs.indexers.addRssRule")}
            </div>
            <TextInput
              label={t("settingsTabs.indexers.ruleNameLabel")}
              value={editingRule.name || ""}
              onChange={(v) => { setEditingRule({ ...editingRule, name: v }); }}
              placeholder={t("settingsTabs.indexers.ruleNamePlaceholder")}
            />
            <Toggle
              label={t("settingsTabs.indexers.enableRuleLabel")}
              checked={editingRule.isEnabled ?? true}
              onChange={(v) => { setEditingRule({ ...editingRule, isEnabled: v }); }}
            />
            <TextInput
              label={t("settingsTabs.indexers.mustContainLabel")}
              value={editingRule.mustContain || ""}
              onChange={(v) => { setEditingRule({ ...editingRule, mustContain: v }); }
              }
              placeholder={t("settingsTabs.indexers.mustContainPlaceholder")}
              hint={t("settingsTabs.indexers.mustContainHint")}
            />
            <TextInput
              label={t("settingsTabs.indexers.mustNotContainLabel")}
              value={editingRule.mustNotContain || ""}
              onChange={(v) => { setEditingRule({ ...editingRule, mustNotContain: v }); }
              }
              placeholder={t("settingsTabs.indexers.mustNotContainPlaceholder")}
              hint={t("settingsTabs.indexers.mustNotContainHint")}
            />
            <NumberInput
              label={t("settingsTabs.indexers.minSeedersLabel")}
              value={editingRule.minSeeders ?? 1}
              onChange={(v) => { setEditingRule({ ...editingRule, minSeeders: v }); }
              }
              min={0}
            />
            <NumberInput
              label={t("settingsTabs.indexers.minSizeLabel")}
              value={editingRule.minSizeBytes ?? 0}
              onChange={(v) => { setEditingRule({ ...editingRule, minSizeBytes: v }); }
              }
              min={0}
              hint={t("settingsTabs.indexers.minSizeConstraintHint")}
            />
            <NumberInput
              label={t("settings.maximumSizeBytes")}
              value={editingRule.maxSizeBytes ?? 0}
              onChange={(v) => { setEditingRule({ ...editingRule, maxSizeBytes: v }); }
              }
              min={0}
              hint={t("settingsTabs.indexers.maxSizeConstraintHint")}
            />
            <NumberInput
              label="Max Age (Days)"
              value={editingRule.maxAgeDays ?? 0}
              onChange={(v) => { setEditingRule({ ...editingRule, maxAgeDays: v }); }
              }
              min={0}
              hint="Maximum age of releases in days to match (0 = no limit)"
            />
            <NumberInput
              label={t("settings.categoryID")}
              value={editingRule.categoryId ?? 0}
              onChange={(v) => { setEditingRule({ ...editingRule, categoryId: v }); }
              }
              min={0}
              hint={t("settingsTabs.indexers.categoryIdHint")}
            />
            <TextInput
              label={t("settings.assignedIndexersIDs")}
              value={rawIndexerIds}
              onChange={(v) => {
                setRawIndexerIds(v);
                const ids = parseIndexerIds(v);
                setEditingRule((prev) =>
                  prev ? { ...prev, indexerIds: ids } : prev,
                );
              }}
              onBlur={() => {
                const ids = parseIndexerIds(rawIndexerIds);
                setEditingRule((prev) =>
                  prev ? { ...prev, indexerIds: ids } : prev,
                );
              }}
              placeholder={t(
                "settingsTabs.indexers.assignedIndexersPlaceholder",
              )}
              hint={t("settingsTabs.indexers.assignedIndexersHint")}
            />
            <Toggle
              label={t("settings.freeleechOnly")}
              checked={editingRule.freeleechOnly ?? false}
              onChange={(v) => { setEditingRule({ ...editingRule, freeleechOnly: v }); }
              }
            />

            {(createRuleMutation.isError || updateRuleMutation.isError) && (
              <div className="modal-error">
                {
                  (createRuleMutation.error || updateRuleMutation.error)
                    ?.message
                }
              </div>
            )}
            <div
              className="modal-actions"
              style={{
                display: "flex",
                justifyContent: "flex-end",
                gap: "0.5rem",
                marginTop: "1.5rem",
              }}
            >
              <button
                type="button"
                className="btn btn-outline btn-small"
                onClick={(...args: Parameters<typeof handleCloseRuleModal>) => { void handleCloseRuleModal(...args); }}
              >
                {t("settingsTabs.categories.modal.cancel")}
              </button>
              <button
                className="btn btn-primary btn-small"
                onClick={handleSaveRule}
                disabled={
                  createRuleMutation.isPending || updateRuleMutation.isPending
                }
              >
                {createRuleMutation.isPending || updateRuleMutation.isPending
                  ? t("settingsTabs.categories.modal.saving")
                  : t("settingsTabs.notifications.save")}
              </button>
            </div>
          </div>
        </div>
      )}
    </>
  );
}
