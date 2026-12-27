import React, { useState } from "react";
import { useNavigate, useSearchParams } from "react-router";
import {
  useIndexers,
  useIndexerSearch,
  useDownloadIndexerRelease,
  useTestIndexer,
  useUpdateIndexer,
  useCategories,
} from "../api/hooks";
import { formatBytes, formatDate } from "../utils/formatters";
import { useToast } from "../context/ToastContext";
import { useTranslation } from "../i18n";
import type { ReleaseInfo, IndexerDefinition } from "../api/types";
import { trackIndexerSearch, trackReleaseGrab } from "../utils/analytics";

interface IndexersProps {
  selectedSubNav?: string;
  onSelectIndexer?: (id: string) => void;
  onNavigateSettings?: (section: string) => void;
}

export const Indexers: React.FC<IndexersProps> = ({
  selectedSubNav,
  onSelectIndexer,
  onNavigateSettings,
}) => {
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const [internalIndexer, setInternalIndexer] = useState<string>("all");
  const { t } = useTranslation();
  const { data: indexers, isLoading: isIndexersLoading } = useIndexers();
  const { data: categories } = useCategories();
  const testIndexerMutation = useTestIndexer();
  const updateIndexerMutation = useUpdateIndexer();
  const downloadReleaseMutation = useDownloadIndexerRelease();
  const { showToast } = useToast();

  const [query, setQuery] = useState("");
  const [activeSearchTerm, setActiveSearchTerm] = useState("");
  const [selectedCategory, setSelectedCategory] = useState("");
  const [freeleechOnly, setFreeleechOnly] = useState(false);
  const [downloadingGuid, setDownloadingGuid] = useState<string | null>(null);
  const [testingId, setTestingId] = useState<number | null>(null);

  // Determine active indexer
  const enabledIndexers = (indexers || []).filter((i) => i.enable);
  const activeSelection =
    selectedSubNav !== undefined
      ? selectedSubNav
      : searchParams.get("indexer") || internalIndexer || "all";
  const parsedId = Number(activeSelection);
  const isAll =
    activeSelection === "all" || !activeSelection || Number.isNaN(parsedId);
  const currentIndexerId = !isAll ? parsedId : undefined;
  const currentIndexer = indexers?.find((i) => i.id === currentIndexerId);

  const handleNavigateSettings = (section = "indexers") => {
    if (onNavigateSettings) {
      onNavigateSettings(section);
    } else {
      void Promise.resolve(navigate(`/settings/${section}`));
    }
  };

  const handleSelectIndexer = (id: string) => {
    if (onSelectIndexer) {
      onSelectIndexer(id);
    } else {
      setInternalIndexer(id);
      setSearchParams((prev) => {
        const next = new URLSearchParams(prev);
        if (id === "all") {
          next.delete("indexer");
        } else {
          next.set("indexer", id);
        }
        return next;
      });
    }
  };

  const handleClearFilter = () => {
    handleSelectIndexer("all");
  };

  // Live Indexer Search Hook
  const searchResults = useIndexerSearch(
    {
      query: activeSearchTerm,
      indexerId: currentIndexerId,
      category: selectedCategory || undefined,
    },
    Boolean(activeSearchTerm.trim()),
  );

  const handleSearch = (e: React.FormEvent) => {
    e.preventDefault();
    if (query.trim()) {
      trackIndexerSearch(query.trim());
      setActiveSearchTerm(query.trim());
    }
  };

  const handleGrab = (release: ReleaseInfo) => {
    const itemKey = release.guid || release.infoHash || release.title;
    setDownloadingGuid(itemKey);

    downloadReleaseMutation.mutate(
      {
        title: release.title,
        downloadUrl: release.downloadUrl || undefined,
        magnetUrl: release.magnetUrl || undefined,
        infoHash: release.infoHash || undefined,
        indexerId: release.indexerId,
        indexerName: release.indexerName || release.indexer || "",
        minimumRatio: release.minimumRatio,
        minimumSeedTime: release.minimumSeedTime,
        category: selectedCategory || release.category || undefined,
      },
      {
        onSuccess: () => {
          trackReleaseGrab(
            release.title,
            release.indexerName || release.indexer || "",
          );
          setDownloadingGuid(null);
          showToast(
            t("indexers.grabbedSuccess", 'Grabbed "{title}" successfully', {
              title: release.title,
            }),
            "success",
          );
        },
        onError: (err) => {
          setDownloadingGuid(null);
          showToast(
            t("indexers.failedToGrab", "Failed to grab: {error}", {
              error: err.message || "Indexer grab request failed",
            }),
            "error",
          );
        },
      },
    );
  };

  const handleTest = (id: number) => {
    setTestingId(id);
    testIndexerMutation.mutate(id, {
      onSuccess: (res) => {
        setTestingId(null);
        if (res.success) {
          showToast(
            t(
              "indexers.connectionVerified",
              "Connection to indexer verified ({ms}ms)",
              { ms: res.responseTimeMs || 0 },
            ),
            "success",
          );
        } else {
          showToast(
            t("indexers.indexerTestFailed", "Indexer test failed: {error}", {
              error: res.message,
            }),
            "error",
          );
        }
      },
      onError: (err) => {
        setTestingId(null);
        showToast(
          t("indexers.testError", "Test error: {error}", {
            error: err.message,
          }),
          "error",
        );
      },
    });
  };

  const handleToggleEnable = (indexer: IndexerDefinition) => {
    updateIndexerMutation.mutate(
      {
        ...indexer,
        enable: !indexer.enable,
      },
      {
        onSuccess: () => {
          showToast(
            t("indexers.indexerToggled", 'Indexer "{name}" {status}', {
              name: indexer.name,
              status: !indexer.enable
                ? t("common.enabled", "enabled")
                : t("common.disabled", "disabled"),
            }),
            "success",
          );
        },
      },
    );
  };

  const rawResults = searchResults.data || [];
  const filtered = freeleechOnly
    ? rawResults.filter(
        (r) =>
          r.downloadVolumeFactor === 0 ||
          (r.categories &&
            r.categories.some((c) => c.toLowerCase().includes("freeleech"))),
      )
    : rawResults;

  if (isIndexersLoading) {
    return (
      <div
        className="content-area"
        style={{ padding: "2rem", textAlign: "center" }}
      >
        <div className="loading">
          {t("indexers.loadingIndexers", "Loading configured indexers...")}
        </div>
      </div>
    );
  }

  return (
    <div
      className="content-area indexers-page"
      style={{
        display: "flex",
        flexDirection: "column",
        minHeight: 0,
        padding: "1.5rem",
      }}
    >
      {/* Top Header Card */}
      <div
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          flexWrap: "wrap",
          gap: "1rem",
          marginBottom: "1.5rem",
          flexShrink: 0,
        }}
      >
        <div>
          <h1
            style={{
              fontSize: "1.75rem",
              fontWeight: 700,
              margin: 0,
              display: "flex",
              alignItems: "center",
              gap: "0.5rem",
            }}
          >
            <span>🔍</span>{" "}
            {currentIndexer
              ? t("indexers.indexerColon", "Indexer: {name}", {
                  name: currentIndexer.name,
                })
              : t(
                  "indexers.multiIndexerDiscovery",
                  "Multi-Indexer Search & Discovery",
                )}
          </h1>
          <p
            style={{
              color: "var(--text-muted, #888)",
              margin: "0.25rem 0 0 0",
              fontSize: "0.9rem",
            }}
          >
            {currentIndexer
              ? t(
                  "indexers.directQueryEndpoint",
                  "Direct query endpoint for {type} ({url})",
                  {
                    type: currentIndexer.indexerType,
                    url: currentIndexer.url,
                  },
                )
              : t(
                  "indexers.unifiedSearchDescription",
                  "Unified Torznab & Newznab search across all linked indexers with Freeleech detection.",
                )}
          </p>
        </div>

        <div style={{ display: "flex", gap: "0.5rem" }}>
          {currentIndexer && (
            <>
              <button
                type="button"
                className="btn btn-small btn-outline"
                onClick={() => { handleTest(currentIndexer.id); }}
                disabled={testingId === currentIndexer.id}
              >
                {testingId === currentIndexer.id
                  ? t("common.testing", "Testing...")
                  : t("indexers.testConnection", "⚡ Test Connection")}
              </button>
              <button
                type="button"
                className="btn btn-small btn-outline"
                onClick={() => { handleToggleEnable(currentIndexer); }}
              >
                {currentIndexer.enable
                  ? t("indexers.disable", "⏸ Disable")
                  : t("indexers.enable", "▶ Enable")}
              </button>
            </>
          )}
          <button
            type="button"
            className="btn btn-small"
            onClick={() => { handleNavigateSettings("indexers"); }}
            style={{
              backgroundColor: "rgba(255, 209, 102, 0.1)",
              color: "var(--accent, #ffd166)",
              border: "1px solid var(--accent, #ffd166)",
              fontWeight: 600,
            }}
          >
            ⚙ {t("indexers.manageIndexers", "Manage Indexers")}
          </button>
        </div>
      </div>

      {/* No Indexers Warning Banner */}
      {!isIndexersLoading && (!indexers || indexers.length === 0) && (
        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "0.85rem 1.25rem",
            backgroundColor: "rgba(255, 209, 102, 0.12)",
            border: "1px solid var(--accent, #ffd166)",
            borderRadius: "6px",
            marginBottom: "1rem",
            color: "var(--text-primary, #f8f4ed)",
            fontSize: "0.9rem",
            flexShrink: 0,
          }}
        >
          <div>
            <strong>
              {t(
                "indexers.noIndexersConfiguredStrong",
                "⚠️ No indexers configured.",
              )}
            </strong>{" "}
            {t(
              "indexers.noIndexersConfiguredHint",
              "You need to add a Torznab indexer or sync with Prowlarr in Settings > Indexers to search for releases.",
            )}
          </div>
          <button
            type="button"
            className="btn btn-small"
            onClick={() => { handleNavigateSettings("indexers"); }}
            style={{
              backgroundColor: "var(--accent, #ffd166)",
              color: "#10111a",
              fontWeight: 600,
              whiteSpace: "nowrap",
              marginLeft: "1rem",
            }}
          >
            {t("indexers.configureIndexers", "Configure Indexers")}
          </button>
        </div>
      )}

      {/* Indexer Filter Pills / Chips */}
      {enabledIndexers.length > 0 && (
        <div
          style={{
            display: "flex",
            gap: "0.5rem",
            marginBottom: "1rem",
            overflowX: "auto",
            paddingBottom: "0.25rem",
            flexShrink: 0,
          }}
        >
          <button
            type="button"
            className="badge"
            onClick={handleClearFilter}
            style={{
              padding: "0.35rem 0.75rem",
              borderRadius: "20px",
              backgroundColor: isAll
                ? "var(--accent, #ffd166)"
                : "var(--bg-secondary, #171b35)",
              color: isAll ? "#000000" : "var(--text-secondary, #c7c5d3)",
              fontWeight: isAll ? 600 : "normal",
              border: isAll ? "none" : "1px solid var(--border-light)",
              cursor: "pointer",
            }}
          >
            {t("indexers.allIndexersCount", "All Indexers ({count})", {
              count: enabledIndexers.length,
            })}
          </button>
          {enabledIndexers.map((idx) => {
            const isSelected = !isAll && currentIndexerId === idx.id;
            return (
              <button
                key={idx.id}
                type="button"
                className="badge"
                onClick={() => { handleSelectIndexer(String(idx.id)); }}
                style={{
                  padding: "0.35rem 0.75rem",
                  borderRadius: "20px",
                  backgroundColor: isSelected
                    ? "var(--accent, #ffd166)"
                    : "var(--bg-secondary, #171b35)",
                  color: isSelected
                    ? "#000000"
                    : "var(--text-secondary, #c7c5d3)",
                  fontWeight: isSelected ? 600 : "normal",
                  border: isSelected ? "none" : "1px solid var(--border-light)",
                  cursor: "pointer",
                }}
              >
                {idx.name} ({idx.indexerType})
              </button>
            );
          })}
        </div>
      )}

      {/* Search Input Box Card */}
      <div
        className="card"
        style={{
          padding: "1.25rem",
          borderRadius: "8px",
          backgroundColor: "var(--bg-secondary, #171b35)",
          border: "1px solid var(--border-light)",
          marginBottom: "1rem",
          flexShrink: 0,
        }}
      >
        <form
          onSubmit={handleSearch}
          style={{ display: "flex", gap: "0.75rem", flexWrap: "wrap" }}
        >
          <input
            type="text"
            placeholder={
              currentIndexer
                ? t(
                    "indexers.searchIndexerPlaceholder",
                    "Search {name} (e.g. 1080p, 2160p, Linux, Debian)...",
                    { name: currentIndexer.name },
                  )
                : t(
                    "indexers.searchAllPlaceholder",
                    "Search all indexers (e.g. 1080p, 2160p, Linux, Debian)...",
                  )
            }
            value={query}
            onChange={(e) => { setQuery(e.target.value); }}
            className="form-input"
            style={{
              flex: 1,
              minWidth: "260px",
              padding: "0.6rem 1rem",
              fontSize: "0.95rem",
              borderRadius: "6px",
              backgroundColor: "var(--bg-primary, #10111a)",
              border: "1px solid var(--border-light)",
              color: "inherit",
            }}
          />
          <button
            type="submit"
            className="btn btn-primary"
            disabled={searchResults.isFetching}
            style={{
              padding: "0.6rem 1.5rem",
              fontWeight: 600,
              borderRadius: "6px",
            }}
          >
            {searchResults.isFetching
              ? t("indexers.searchingSwarms", "Searching swarms...")
              : t("indexers.searchReleases", "Search Releases")}
          </button>
        </form>

        <div
          style={{
            display: "flex",
            gap: "1.5rem",
            alignItems: "center",
            marginTop: "0.75rem",
            fontSize: "0.85rem",
            flexWrap: "wrap",
          }}
        >
          <label
            style={{
              display: "flex",
              alignItems: "center",
              gap: "0.4rem",
              cursor: "pointer",
              color: "var(--text-secondary, #c7c5d3)",
            }}
          >
            <input
              type="checkbox"
              checked={freeleechOnly}
              onChange={(e) => { setFreeleechOnly(e.target.checked); }}
            />
            <span>
              {t(
                "indexers.freeleechOnly",
                "Freeleech Only (100% Free / Zero Ratio Cost)",
              )}
            </span>
          </label>

          <div
            style={{
              display: "flex",
              alignItems: "center",
              gap: "0.5rem",
            }}
          >
            <label
              htmlFor="indexerCategorySelect"
              style={{
                color: "var(--text-secondary, #c7c5d3)",
                fontSize: "0.85rem",
              }}
            >
              {t("tags.category", "Category:")}
            </label>
            <select
              id="indexerCategorySelect"
              value={selectedCategory}
              onChange={(e) => { setSelectedCategory(e.target.value); }}
              className="form-input"
              style={{
                padding: "0.3rem 0.6rem",
                fontSize: "0.85rem",
                borderRadius: "4px",
                backgroundColor: "var(--bg-primary, #10111a)",
                color: "inherit",
                border: "1px solid var(--border-light)",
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
              {categories
                ?.filter(
                  (c) =>
                    ![
                      "movies",
                      "tv",
                      "music",
                      "games",
                      "apps",
                      "books",
                      "anime",
                      "other",
                    ].includes(c.name.toLowerCase()),
                )
                .map((c) => (
                  <option key={c.id} value={c.name}>
                    {c.name}
                  </option>
                ))}
              {selectedCategory &&
                ![
                  "movies",
                  "tv",
                  "music",
                  "games",
                  "apps",
                  "books",
                  "anime",
                  "other",
                  ...(categories?.map((c) => c.name.toLowerCase()) || []),
                ].includes(selectedCategory.toLowerCase()) && (
                  <option value={selectedCategory}>{selectedCategory}</option>
                )}
            </select>
            {selectedCategory && (
              <button
                type="button"
                onClick={() => { setSelectedCategory(""); }}
                style={{
                  background: "none",
                  border: "none",
                  color: "var(--text-muted, #8e92a4)",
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
      </div>

      {/* Results Table Card */}
      <div
        className="card"
        style={{
          flex: "1 1 auto",
          minHeight: 0,
          display: "flex",
          flexDirection: "column",
          borderRadius: "8px",
          backgroundColor: "var(--bg-secondary, #171b35)",
          border: "1px solid var(--border-light)",
          overflow: "hidden",
        }}
      >
        <div style={{ flex: "1 1 auto", minHeight: 0, overflowY: "auto" }}>
          {searchResults.isFetching && (
            <div style={{ padding: "4rem", textAlign: "center" }}>
              <div
                className="loading"
                style={{ fontSize: "1rem", color: "var(--accent, #ffd166)" }}
              >
                {currentIndexer
                  ? t("indexers.queryingIndexer", "Querying {name}...", {
                      name: currentIndexer.name,
                    })
                  : t(
                      "indexers.queryingAllIndexers",
                      "Querying {count} active indexers...",
                      { count: enabledIndexers.length },
                    )}
              </div>
            </div>
          )}

          {searchResults.isError && (
            <div
              style={{
                padding: "3rem",
                textAlign: "center",
                color: "var(--danger, #ef4444)",
              }}
            >
              {t("indexers.searchQueryFailed", "Search query failed: {error}", {
                error:
                  (searchResults.error as Error).message ||
                  t("indexers.checkConnection", "Check indexer connection"),
              })}
            </div>
          )}

          {!searchResults.isFetching &&
            !searchResults.isError &&
            !activeSearchTerm && (
              <div
                style={{
                  padding: "4rem 2rem",
                  textAlign: "center",
                  color: "var(--text-muted, #7e8092)",
                }}
              >
                <div style={{ fontSize: "2.5rem", marginBottom: "0.75rem" }}>
                  🔍
                </div>
                <div
                  style={{
                    fontWeight: 600,
                    fontSize: "1.05rem",
                    color: "var(--text-primary, #f8f4ed)",
                    marginBottom: "0.25rem",
                  }}
                >
                  {currentIndexer
                    ? t(
                        "indexers.readyToSearchIndexer",
                        "Ready to search {name}",
                        { name: currentIndexer.name },
                      )
                    : t(
                        "indexers.readyToSearchAll",
                        "Ready to search all indexers",
                      )}
                </div>
                <p
                  style={{
                    maxWidth: "480px",
                    margin: "0 auto",
                    fontSize: "0.85rem",
                  }}
                >
                  {t(
                    "indexers.readySearchHint",
                    "Enter keywords above to search releases, compare seeds/peers, and one-click grab directly into your download queue.",
                  )}
                </p>
              </div>
            )}

          {!searchResults.isFetching &&
            !searchResults.isError &&
            activeSearchTerm &&
            filtered.length === 0 && (
              <div
                style={{
                  padding: "4rem 2rem",
                  textAlign: "center",
                  color: "var(--text-muted, #7e8092)",
                }}
              >
                <div style={{ fontSize: "2.5rem", marginBottom: "0.75rem" }}>
                  📭
                </div>
                <div
                  style={{
                    fontWeight: 600,
                    fontSize: "1.05rem",
                    color: "var(--text-primary, #f8f4ed)",
                    marginBottom: "0.25rem",
                  }}
                >
                  {t(
                    "indexers.noReleasesFound",
                    'No releases found for "{term}"',
                    { term: activeSearchTerm },
                  )}
                </div>
                <p
                  style={{
                    maxWidth: "440px",
                    margin: "0 auto",
                    fontSize: "0.85rem",
                  }}
                >
                  {!indexers || indexers.length === 0
                    ? t(
                        "indexers.noIndexersConfiguredSearchHint",
                        "No indexers are currently configured. Add a Torznab indexer or sync with Prowlarr in Settings > Indexers to enable search.",
                      )
                    : t(
                        "indexers.adjustSearchHint",
                        "Try adjusting your search query, unchecking Freeleech filter, or adding more indexers in Settings.",
                      )}
                </p>
              </div>
            )}

          {!searchResults.isFetching &&
            !searchResults.isError &&
            filtered.length > 0 && (
              <table
                className="table"
                style={{ width: "100%", borderCollapse: "collapse" }}
              >
                <thead>
                  <tr
                    style={{
                      borderBottom: "1px solid var(--border-light)",
                      textAlign: "left",
                      fontSize: "0.8rem",
                      color: "var(--text-muted, #7e8092)",
                      position: "sticky",
                      top: 0,
                      backgroundColor: "var(--bg-primary, #10111a)",
                      zIndex: 2,
                    }}
                  >
                    <th style={{ padding: "0.75rem 1rem" }}>
                      {t("indexers.titleAndCategories", "Title & Categories")}
                    </th>
                    <th style={{ padding: "0.75rem 1rem", width: "140px" }}>
                      {t("indexers.indexer", "Indexer")}
                    </th>
                    <th style={{ padding: "0.75rem 1rem", width: "110px" }}>
                      {t("indexers.size", "Size")}
                    </th>
                    <th style={{ padding: "0.75rem 1rem", width: "110px" }}>
                      {t("indexers.seedsLeech", "Seeds / Leech")}
                    </th>
                    <th style={{ padding: "0.75rem 1rem", width: "130px" }}>
                      {t("indexers.published", "Published")}
                    </th>
                    <th
                      style={{
                        padding: "0.75rem 1rem",
                        width: "100px",
                        textAlign: "right",
                      }}
                    >
                      {t("indexers.action", "Action")}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {filtered.map((rel) => {
                    const itemKey = rel.guid || rel.infoHash || rel.title;
                    const isDownloading = downloadingGuid === itemKey;
                    const isFree =
                      Boolean(rel.isFreeleech) ||
                      rel.downloadVolumeFactor === 0 ||
                      (rel.category || "")
                        .toLowerCase()
                        .includes("freeleech") ||
                      (rel.categories || []).some((c) =>
                        c.toLowerCase().includes("freeleech"),
                      ) ||
                      (rel.downloadUrl || "")
                        .toLowerCase()
                        .includes("freeleech") ||
                      (rel.magnetUrl || "").toLowerCase().includes("freeleech");
                    const catList =
                      rel.categories && rel.categories.length > 0
                        ? rel.categories
                        : rel.category
                          ? rel.category
                              .split(",")
                              .map((c) => c.trim())
                              .filter(Boolean)
                          : [];

                    return (
                      <tr
                        key={itemKey}
                        style={{
                          borderBottom: "1px solid var(--border-light)",
                          fontSize: "0.85rem",
                        }}
                      >
                        <td style={{ padding: "0.75rem 1rem" }}>
                          <div
                            style={{
                              fontWeight: 500,
                              color: "var(--text-primary, #f8f4ed)",
                              wordBreak: "break-word",
                            }}
                          >
                            {rel.title}
                            {isFree && (
                              <span
                                className="badge"
                                style={{
                                  marginLeft: "0.5rem",
                                  fontSize: "0.65rem",
                                  padding: "0.1rem 0.4rem",
                                  borderRadius: "3px",
                                  backgroundColor: "rgba(34, 197, 94, 0.15)",
                                  color: "var(--success, #22c55e)",
                                  fontWeight: 700,
                                }}
                              >
                                {t("indexers.freeleechBadge", "FREELEECH")}
                              </span>
                            )}
                          </div>
                          {catList.length > 0 && (
                            <div
                              style={{
                                display: "flex",
                                gap: "0.3rem",
                                marginTop: "0.3rem",
                              }}
                            >
                              {catList.slice(0, 3).map((c, i) => (
                                <span
                                  key={i}
                                  className="badge badge-secondary"
                                  style={{
                                    fontSize: "0.65rem",
                                    padding: "0.1rem 0.35rem",
                                    borderRadius: "3px",
                                    backgroundColor:
                                      "rgba(255, 255, 255, 0.06)",
                                  }}
                                >
                                  {c}
                                </span>
                              ))}
                            </div>
                          )}
                        </td>

                        <td style={{ padding: "0.75rem 1rem" }}>
                          <span
                            className="badge"
                            style={{
                              fontSize: "0.75rem",
                              padding: "0.15rem 0.5rem",
                              borderRadius: "4px",
                              backgroundColor: "rgba(255, 209, 102, 0.12)",
                              color: "var(--accent, #ffd166)",
                              fontWeight: 600,
                            }}
                          >
                            {rel.indexerName ||
                              rel.indexer ||
                              t("indexers.indexerFallback", "Indexer")}
                          </span>
                        </td>

                        <td
                          style={{
                            padding: "0.75rem 1rem",
                            whiteSpace: "nowrap",
                          }}
                        >
                          {formatBytes(rel.size)}
                        </td>

                        <td
                          style={{
                            padding: "0.75rem 1rem",
                            whiteSpace: "nowrap",
                          }}
                        >
                          <span
                            style={{
                              color: "var(--success, #22c55e)",
                              fontWeight: 600,
                            }}
                          >
                            ▲ {rel.seeders ?? 0}
                          </span>{" "}
                          <span
                            style={{
                              color: "var(--text-muted, #7e8092)",
                              marginLeft: "0.25rem",
                            }}
                          >
                            ▼ {rel.leechers ?? 0}
                          </span>
                        </td>

                        <td
                          style={{
                            padding: "0.75rem 1rem",
                            fontSize: "0.8rem",
                            color: "var(--text-muted, #7e8092)",
                            whiteSpace: "nowrap",
                          }}
                        >
                          {rel.publishDate ? formatDate(rel.publishDate) : "-"}
                        </td>

                        <td
                          style={{
                            padding: "0.75rem 1rem",
                            textAlign: "right",
                          }}
                        >
                          <button
                            type="button"
                            className="btn btn-success"
                            style={{
                              fontSize: "0.78rem",
                              padding: "0.35rem 0.75rem",
                              borderRadius: "4px",
                              fontWeight: 600,
                            }}
                            onClick={() => { handleGrab(rel); }}
                            disabled={isDownloading}
                          >
                            {isDownloading
                              ? t("indexers.grabbing", "Grabbing...")
                              : t("indexers.grab", "+ Grab")}
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            )}
        </div>
      </div>
    </div>
  );
};

export default Indexers;
