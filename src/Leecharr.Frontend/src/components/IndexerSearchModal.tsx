import React, { useState, useEffect } from "react";
import {
  SparklesIcon,
  ChevronDownIcon,
  ChevronUpIcon,
  CheckCircleIcon,
  CloseIcon,
} from "./icons/AiIcons";
import { ReleaseInfo, AiSearchParameters } from "../api/types";
import {
  useAiNaturalSearch,
  useAiConfig,
  useIndexerSearch,
  useDownloadIndexerRelease,
} from "../api/hooks";
import { useToast } from "../context/ToastContext";
import { useFocusTrap } from "../hooks/useFocusTrap";
import { useModalRegistration } from "./ModalProvider";
import { useTranslation } from "../i18n";
import { trackIndexerSearch, trackReleaseGrab } from "../utils/analytics";

interface IndexerSearchModalProps {
  onClose: () => void;
  onTorrentAdded: () => void;
  initialQuery?: string;
  initialCategory?: string;
  isOpen?: boolean;
}

export const IndexerSearchModal: React.FC<IndexerSearchModalProps> = ({
  onClose,
  onTorrentAdded,
  initialQuery,
  initialCategory,
  isOpen,
}) => {
  const { t } = useTranslation();
  const trapRef = useFocusTrap<HTMLDivElement>({
    isOpen: isOpen ?? true,
    onClose,
  });

  useModalRegistration({
    id: "indexer-search-modal",
    isOpen: isOpen ?? true,
    onClose,
    modalRef: trapRef,
  });

  const [query, setQuery] = useState<string>(initialQuery || "");
  const [activeSearchTerm, setActiveSearchTerm] = useState<string>(
    initialQuery || "",
  );
  const [category, setCategory] = useState<string>(initialCategory || "");
  const [freeleechOnly, setFreeleechOnly] = useState<boolean>(false);
  const [minSeedersFilter, setMinSeedersFilter] = useState<number>(0);
  const [downloadingKey, setDownloadingKey] = useState<string | null>(null);

  useEffect(() => {
    if (initialQuery) {
      setQuery(initialQuery);
      setActiveSearchTerm(initialQuery);
    }
  }, [initialQuery]);

  useEffect(() => {
    if (initialCategory) {
      setCategory(initialCategory);
    }
  }, [initialCategory]);

  // All hooks must be called before any conditional return (Rules of Hooks).
  const { showToast } = useToast();
  const { data: aiConfig } = useAiConfig();
  const isAiSearchEnabled = aiConfig?.enableNaturalSearch !== false;

  const searchResultsQuery = useIndexerSearch(
    {
      query: activeSearchTerm,
      category: category || undefined,
    },
    Boolean(activeSearchTerm.trim()),
  );
  const downloadReleaseMutation = useDownloadIndexerRelease();

  // Collapsible AI Search Bar State
  const [isAiExpanded, setIsAiExpanded] = useState<boolean>(() => {
    return localStorage.getItem("leecharr_ai_search_expanded") === "true";
  });
  const [naturalQuery, setNaturalQuery] = useState<string>("");
  const [aiParams, setAiParams] = useState<AiSearchParameters | null>(null);

  const naturalSearchMutation = useAiNaturalSearch();

  useEffect(() => {
    localStorage.setItem(
      "leecharr_ai_search_expanded",
      isAiExpanded ? "true" : "false",
    );
  }, [isAiExpanded]);

  // Safe to return early now — all hooks have been called above.
  if (isOpen !== undefined && !isOpen) return null;

  const handleAiNaturalParse = (e?: React.FormEvent) => {
    if (e) e.preventDefault();
    if (!naturalQuery.trim() || naturalSearchMutation.isPending) return;

    naturalSearchMutation.mutate(
      { query: naturalQuery.trim() },
      {
        onSuccess: (params) => {
          setAiParams(params);
        },
      },
    );
  };

  const handleApplyAiParams = () => {
    if (!aiParams) return;
    const cleanSearch =
      aiParams.cleanTitle || aiParams.cleanQuery || naturalQuery;
    setQuery(cleanSearch);
    if (aiParams.freeleechOnly) {
      setFreeleechOnly(true);
    }
    if (aiParams.minSeeders > 0) {
      setMinSeedersFilter(aiParams.minSeeders);
    }
    if (aiParams.category) {
      setCategory(aiParams.category);
    }
    const term = cleanSearch.trim();
    trackIndexerSearch(term);
    setActiveSearchTerm(term);
  };

  const handleSearch = (e: React.FormEvent) => {
    e.preventDefault();
    if (query.trim()) {
      trackIndexerSearch(query.trim());
      setActiveSearchTerm(query.trim());
    }
  };

  const handleGrab = (result: ReleaseInfo) => {
    const itemKey = result.guid || result.infoHash || result.title;
    setDownloadingKey(itemKey);

    downloadReleaseMutation.mutate(
      {
        title: result.title,
        downloadUrl: result.downloadUrl || undefined,
        magnetUrl: result.magnetUrl || undefined,
        infoHash: result.infoHash || undefined,
        indexerId: result.indexerId,
        indexerName: result.indexerName || result.indexer || "",
        minimumRatio: result.minimumRatio,
        minimumSeedTime: result.minimumSeedTime,
        category: category || result.category || undefined,
      },
      {
        onSuccess: () => {
          trackReleaseGrab(
            result.title,
            result.indexerName || result.indexer || "",
          );
          setDownloadingKey(null);
          showToast(
            t("modals.addedToQueue", 'Added "{title}" to download queue', {
              title: result.title,
            }),
            "success",
          );
          onTorrentAdded();
        },
        onError: (err) => {
          setDownloadingKey(null);
          showToast(
            t("modals.failedToGrab", "Failed to grab release: {error}", {
              error: err.message || "Release grab failed",
            }),
            "error",
          );
        },
      },
    );
  };

  const formatBytes = (bytes: number) => {
    if (!bytes) return "0 B";
    const k = 1024;
    const sizes = ["B", "KB", "MB", "GB", "TB"];
    const i = Math.floor(Math.log(bytes) / Math.log(k));
    let unit: string | undefined;
    for (const [index, name] of sizes.entries()) {
      if (index === i) {
        unit = name;
      }
    }
    return `${(bytes / Math.pow(k, i)).toFixed(2)} ${unit}`;
  };

  const rawResults = searchResultsQuery.data || [];
  const filteredResults = rawResults.filter((r) => {
    if (minSeedersFilter > 0 && (r.seeders ?? 0) < minSeedersFilter)
      return false;
    if (freeleechOnly) {
      const isFl =
        Boolean(r.isFreeleech) ||
        r.downloadVolumeFactor === 0 ||
        (r.category || "").toLowerCase().includes("freeleech") ||
        (r.categories || []).some((c) =>
          c.toLowerCase().includes("freeleech"),
        ) ||
        (r.downloadUrl || "").toLowerCase().includes("freeleech") ||
        (r.magnetUrl || "").toLowerCase().includes("freeleech");
      return isFl;
    }
    return true;
  });

  return (
    <div
      className="modal-overlay"
      role="button"
      tabIndex={0}
      onClick={onClose}
      onKeyDown={(e) => {
        if (e.key === "Enter" || e.key === " ") {
          e.preventDefault();
          onClose();
        }
      }}
      aria-modal="true"
      aria-labelledby="indexer-search-modal-title"
    >
      <div
        ref={trapRef}
        className="modal-content indexer-search-modal"
        role="button"
        tabIndex={0}
        onClick={(e) => { e.stopPropagation(); }}
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.stopPropagation();
          }
        }}
        style={{ maxWidth: "800px", width: "100%" }}
      >
        <div className="modal-header">
          <div style={{ display: "flex", alignItems: "center", gap: "0.5rem" }}>
            <SparklesIcon size={18} style={{ color: "var(--accent-gold)" }} />
            <h3 id="indexer-search-modal-title">
              {t("indexers.indexerDiscoverySearch")}
            </h3>
          </div>
          <button
            type="button"
            className="btn-close"
            onClick={onClose}
            aria-label={t("common.close", undefined, "Close")}
            title={t("common.close", undefined, "Close")}
          >
            <CloseIcon size={18} />
          </button>
        </div>

        <div
          className="modal-body"
          style={{ display: "flex", flexDirection: "column", gap: "1rem" }}
        >
          {/* Collapsible Discrete AI Smart Search Accordion */}
          {isAiSearchEnabled && (
            <div
              style={{
                borderRadius: "8px",
                border: "1px solid var(--border)",
                backgroundColor: "var(--bg-secondary)",
                overflow: "hidden",
              }}
            >
              <button
                type="button"
                onClick={() => { setIsAiExpanded(!isAiExpanded); }}
                style={{
                  width: "100%",
                  padding: "0.5rem 0.75rem",
                  display: "flex",
                  alignItems: "center",
                  justifyContent: "space-between",
                  backgroundColor: "transparent",
                  border: "none",
                  cursor: "pointer",
                  color: "var(--text-primary)",
                  fontSize: "0.75rem",
                  fontWeight: 600,
                }}
              >
                <div
                  style={{
                    display: "flex",
                    alignItems: "center",
                    gap: "0.4rem",
                  }}
                >
                  <SparklesIcon
                    size={14}
                    style={{ color: "var(--accent-gold)" }}
                  />
                  <span>{t("indexers.aiSmartSearch")}</span>
                  <span
                    style={{
                      fontSize: "0.65rem",
                      padding: "0.1rem 0.35rem",
                      borderRadius: "4px",
                      backgroundColor: "var(--border)",
                      color: "var(--accent-gold)",
                      fontFamily: "monospace",
                    }}
                  >
                    {t("indexers.ai")}
                  </span>
                </div>
                <div
                  style={{
                    display: "flex",
                    alignItems: "center",
                    gap: "0.3rem",
                    color: "var(--text-muted)",
                  }}
                >
                  <span style={{ fontSize: "0.7rem", fontWeight: 400 }}>
                    {isAiExpanded
                      ? t("indexers.collapse")
                      : t("indexers.expand")}
                  </span>
                  {isAiExpanded ? (
                    <ChevronUpIcon size={14} />
                  ) : (
                    <ChevronDownIcon size={14} />
                  )}
                </div>
              </button>

              {isAiExpanded && (
                <div
                  style={{
                    padding: "0.75rem",
                    borderTop: "1px solid var(--border)",
                    backgroundColor: "var(--bg-primary)",
                    display: "flex",
                    flexDirection: "column",
                    gap: "0.6rem",
                  }}
                >
                  <p
                    style={{
                      margin: 0,
                      fontSize: "0.75rem",
                      color: "var(--text-muted)",
                    }}
                  >
                    {t("indexers.describeNaturalQuery")}{" "}
                    <em style={{ color: "var(--accent-gold)" }}>
                      {'"'}
                      {t("indexers.naturalQueryExample")}
                      {'"'}
                    </em>
                    {t("indexers.aiExtractsHint")}
                  </p>

                  <div
                    style={{
                      display: "flex",
                      alignItems: "center",
                      gap: "0.4rem",
                    }}
                  >
                    <input
                      type="text"
                      value={naturalQuery}
                      onChange={(e) => { setNaturalQuery(e.target.value); }}
                      onKeyDown={(e) => {
                        if (e.key === "Enter") handleAiNaturalParse(e);
                      }}
                      placeholder={t("indexers.typeNaturalQuery")}
                      style={{
                        flex: 1,
                        backgroundColor: "var(--bg-secondary)",
                        border: "1px solid var(--border)",
                        borderRadius: "6px",
                        padding: "0.4rem 0.6rem",
                        fontSize: "0.75rem",
                        color: "var(--text-primary)",
                        outline: "none",
                      }}
                    />
                    <button
                      type="button"
                      onClick={() => { handleAiNaturalParse(); }}
                      disabled={
                        !naturalQuery.trim() || naturalSearchMutation.isPending
                      }
                      style={{
                        padding: "0.4rem 0.75rem",
                        backgroundColor: "var(--border)",
                        color: "var(--accent-gold)",
                        border: "1px solid var(--accent-border-alert)",
                        borderRadius: "6px",
                        fontSize: "0.75rem",
                        fontWeight: 600,
                        cursor: "pointer",
                        display: "flex",
                        alignItems: "center",
                        gap: "0.3rem",
                        opacity:
                          !naturalQuery.trim() ||
                          naturalSearchMutation.isPending
                            ? 0.5
                            : 1,
                      }}
                    >
                      <SparklesIcon size={13} />
                      <span>
                        {naturalSearchMutation.isPending
                          ? t("indexers.parsing")
                          : t("indexers.extractIntent")}
                      </span>
                    </button>
                  </div>

                  {/* Parsed Parameter Chips */}
                  {aiParams && (
                    <div
                      style={{
                        backgroundColor: "var(--bg-secondary)",
                        border: "1px solid var(--border)",
                        borderRadius: "6px",
                        padding: "0.6rem",
                        display: "flex",
                        flexDirection: "column",
                        gap: "0.5rem",
                      }}
                    >
                      <div
                        style={{
                          display: "flex",
                          alignItems: "center",
                          justifyContent: "space-between",
                        }}
                      >
                        <span
                          style={{
                            fontSize: "0.75rem",
                            fontWeight: 700,
                            color: "var(--text-primary)",
                            display: "flex",
                            alignItems: "center",
                            gap: "0.3rem",
                          }}
                        >
                          <CheckCircleIcon
                            size={14}
                            style={{ color: "var(--success)" }}
                          />
                          {t("indexers.extractedFiltersConfidence")}{" "}
                          {Math.round(aiParams.confidenceScore * 100)}%):
                        </span>
                        <button
                          type="button"
                          onClick={handleApplyAiParams}
                          style={{
                            padding: "0.25rem 0.6rem",
                            backgroundColor: "var(--accent-gold)",
                            color: "var(--bg-primary)",
                            border: "none",
                            borderRadius: "4px",
                            fontSize: "0.75rem",
                            fontWeight: 700,
                            cursor: "pointer",
                          }}
                        >
                          {t("indexers.applySearch")}
                        </button>
                      </div>

                      <div
                        style={{
                          display: "flex",
                          flexWrap: "wrap",
                          gap: "0.3rem",
                        }}
                      >
                        {aiParams.cleanTitle && (
                          <span
                            style={{
                              fontSize: "0.7rem",
                              padding: "0.15rem 0.4rem",
                              borderRadius: "4px",
                              backgroundColor: "var(--border)",
                              color: "var(--text-primary)",
                              fontFamily: "monospace",
                            }}
                          >
                            {t("common.title")}:{" "}
                            <strong>{aiParams.cleanTitle}</strong>
                          </span>
                        )}
                        {aiParams.category && (
                          <span
                            style={{
                              fontSize: "0.7rem",
                              padding: "0.15rem 0.4rem",
                              borderRadius: "4px",
                              backgroundColor: "var(--border)",
                              color: "var(--accent-gold)",
                              fontFamily: "monospace",
                            }}
                          >
                            {t("common.category")}:{" "}
                            <strong>{aiParams.category}</strong>
                          </span>
                        )}
                        {aiParams.resolution && (
                          <span
                            style={{
                              fontSize: "0.7rem",
                              padding: "0.15rem 0.4rem",
                              borderRadius: "4px",
                              backgroundColor: "var(--border)",
                              color: "var(--info, #7dd3fc)",
                              fontFamily: "monospace",
                            }}
                          >
                            {t("indexers.resolution")}:{" "}
                            <strong>{aiParams.resolution}</strong>
                          </span>
                        )}
                        {aiParams.quality && (
                          <span
                            style={{
                              fontSize: "0.7rem",
                              padding: "0.15rem 0.4rem",
                              borderRadius: "4px",
                              backgroundColor: "var(--border)",
                              color: "#d8b4fe",
                              fontFamily: "monospace",
                            }}
                          >
                            {t("indexers.quality")}:{" "}
                            <strong>{aiParams.quality}</strong>
                          </span>
                        )}
                        {aiParams.minSeeders > 0 && (
                          <span
                            style={{
                              fontSize: "0.7rem",
                              padding: "0.15rem 0.4rem",
                              borderRadius: "4px",
                              backgroundColor: "var(--success-bg)",
                              color: "var(--success)",
                              fontFamily: "monospace",
                            }}
                          >
                            {t("indexers.seedsGe")}{" "}
                            <strong>{aiParams.minSeeders}</strong>
                          </span>
                        )}
                        {aiParams.freeleechOnly && (
                          <span
                            style={{
                              fontSize: "0.7rem",
                              padding: "0.15rem 0.4rem",
                              borderRadius: "4px",
                              backgroundColor: "var(--accent-bg)",
                              color: "var(--accent-gold)",
                              fontFamily: "monospace",
                              fontWeight: 700,
                            }}
                          >
                            {t("indexers.freeleechOnly")}
                          </span>
                        )}
                      </div>
                    </div>
                  )}
                </div>
              )}
            </div>
          )}

          {/* Standard Search Bar */}
          <form onSubmit={handleSearch} className="search-form">
            <input
              type="text"
              placeholder={t("indexers.searchPlaceholder")}
              value={query}
              onChange={(e) => { setQuery(e.target.value); }}
              className="search-input"
            />
            <button
              type="submit"
              className="btn btn-primary"
              disabled={searchResultsQuery.isLoading}
            >
              {searchResultsQuery.isLoading
                ? t("indexers.searchingBtn")
                : t("indexers.searchBtn")}
            </button>
          </form>

          <div
            className="filter-bar"
            style={{
              display: "flex",
              alignItems: "center",
              gap: "1rem",
              flexWrap: "wrap",
            }}
          >
            <label className="checkbox-label">
              <input
                type="checkbox"
                checked={freeleechOnly}
                onChange={(e) => { setFreeleechOnly(e.target.checked); }}
              />
              {t("indexers.freeleechOnly100")}
            </label>
            <div
              style={{
                display: "flex",
                alignItems: "center",
                gap: "0.4rem",
              }}
            >
              <label
                htmlFor="indexerModalCategorySelect"
                style={{
                  fontSize: "0.85rem",
                  color: "var(--text-secondary)",
                }}
              >
                {t("tags.category", "Category:")}
              </label>
              <select
                id="indexerModalCategorySelect"
                value={category}
                onChange={(e) => { setCategory(e.target.value); }}
                style={{
                  padding: "0.25rem 0.5rem",
                  fontSize: "0.8rem",
                  borderRadius: "4px",
                  backgroundColor: "var(--bg-secondary)",
                  color: "inherit",
                  border: "1px solid var(--border)",
                }}
              >
                <option value="">
                  {t("tags.allCategories", "All Categories")}
                </option>
                <option value="movies">Movies</option>
                <option value="tv">TV</option>
                <option value="music">Music</option>
                <option value="games">Games</option>
                <option value="apps">Apps / Software</option>
                <option value="books">Books</option>
                <option value="anime">Anime</option>
                <option value="other">Other</option>
                {category &&
                  ![
                    "movies",
                    "tv",
                    "music",
                    "games",
                    "apps",
                    "books",
                    "anime",
                    "other",
                  ].includes(category.toLowerCase()) && (
                    <option value={category}>{category}</option>
                  )}
              </select>
              {category && (
                <button
                  type="button"
                  onClick={() => { setCategory(""); }}
                  style={{
                    background: "none",
                    border: "none",
                    color: "var(--text-muted)",
                    cursor: "pointer",
                    padding: "0.1rem 0.3rem",
                    fontSize: "0.85rem",
                    lineHeight: 1,
                  }}
                  title={t("common.clear", "Clear")}
                  aria-label={t("common.clear", "Clear")}
                >
                  ✕
                </button>
              )}
            </div>
          </div>

          <div className="results-list">
            {searchResultsQuery.isLoading ? (
              <p className="text-muted text-center py-4">
                {t("indexers.searchingIndexers")}
              </p>
            ) : filteredResults.length === 0 ? (
              <p className="text-muted text-center py-4">
                {activeSearchTerm
                  ? t("indexers.noResults")
                  : t("indexers.searchPrompt")}
              </p>
            ) : (
              filteredResults.map((r, i) => {
                const itemKey = r.guid || r.infoHash || r.title;
                const isGrabbing = downloadingKey === itemKey;
                const isFl =
                  Boolean(r.isFreeleech) ||
                  r.downloadVolumeFactor === 0 ||
                  (r.category || "").toLowerCase().includes("freeleech") ||
                  (r.categories || []).some((c) =>
                    c.toLowerCase().includes("freeleech"),
                  ) ||
                  (r.downloadUrl || "").toLowerCase().includes("freeleech") ||
                  (r.magnetUrl || "").toLowerCase().includes("freeleech");

                return (
                  <div key={r.guid || r.infoHash || i} className="result-card">
                    <div className="result-details">
                      <div className="result-title">
                        <strong>{r.title}</strong>
                        {isFl && (
                          <span className="freeleech-badge">
                            {t("indexers.freeleech")}
                          </span>
                        )}
                      </div>
                      <div className="result-meta">
                        <span className="meta-item">
                          <strong>{t("indexers.indexer")}:</strong>{" "}
                          {r.indexerName || r.indexer || "Torznab"}
                        </span>
                        <span className="meta-item">
                          <strong>{t("common.category")}:</strong>{" "}
                          {(r.categories && r.categories.length > 0
                            ? r.categories.join(", ")
                            : r.category) || t("common.general", "General")}
                        </span>
                        <span className="meta-item">
                          <strong>{t("common.size")}:</strong>{" "}
                          {formatBytes(r.size)}
                        </span>
                        <span className="meta-item">
                          <strong>{t("indexers.seeders")}:</strong>{" "}
                          {r.seeders ?? 0}
                        </span>
                        <span className="meta-item">
                          <strong>{t("indexers.leechers")}:</strong>{" "}
                          {r.leechers ?? 0}
                        </span>
                      </div>
                    </div>
                    <button
                      className="btn btn-grab"
                      onClick={() => { handleGrab(r); }}
                      disabled={isGrabbing}
                    >
                      {isGrabbing ? t("indexers.grabbing") : t("indexers.grab")}
                    </button>
                  </div>
                );
              })
            )}
          </div>
        </div>
      </div>
    </div>
  );
};
