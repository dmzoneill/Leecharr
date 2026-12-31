import React from "react";
import {
  useSeedingConfig,
  useSaveSeedingConfig,
  useBitTorrentConfig,
  useSaveBitTorrentConfig,
} from "../../api/hooks";
import { DiskStorageBadge } from "./DiskStorageBadge";
import { useToast } from "../../context/ToastContext";
import { useTranslation } from "../../i18n";

const RATIO_PRESETS = [
  { label: "1.0", value: 1.0 },
  { label: "1.5", value: 1.5 },
  { label: "2.0", value: 2.0 },
  { label: "∞", value: 0 },
];

const IDLE_SEED_PRESETS = [0, 30, 60, 180, 360, 720];

interface SeedingAutomationCardProps {
  onNavigateSettings?: (tab: string) => void;
}

export const SeedingAutomationCard: React.FC<SeedingAutomationCardProps> = ({
  onNavigateSettings,
}) => {
  const { t } = useTranslation();
  const { data: seedConfig, isLoading: seedLoading } = useSeedingConfig();
  const saveSeedMutation = useSaveSeedingConfig();

  const { data: btConfig, isLoading: btLoading } = useBitTorrentConfig();
  const saveBtMutation = useSaveBitTorrentConfig();
  const { showToast } = useToast();

  const handleSeedUpdate = (
    updates: Partial<import("../../api/types").SeedingConfig>,
  ) => {
    if (!seedConfig) return;
    saveSeedMutation.mutate(
      {
        ...seedConfig,
        ...updates,
      },
      {
        onError: (err: unknown) => {
          const msg = (err as Error).message || "";
          showToast(
            t("quickSettings.failedToUpdateSeeding", {
              error: msg,
              0: msg,
            }),
            "error",
          );
        },
      },
    );
  };

  const handleBtUpdate = (
    updates: Partial<import("../../api/types").BitTorrentConfig>,
  ) => {
    if (!btConfig) return;
    saveBtMutation.mutate(
      {
        ...btConfig,
        ...updates,
      },
      {
        onError: (err: unknown) => {
          const msg = (err as Error).message || "";
          showToast(
            t("quickSettings.failedToUpdatePiecePicker", {
              error: msg,
              0: msg,
            }),
            "error",
          );
        },
      },
    );
  };

  if (seedLoading || btLoading || !seedConfig || !btConfig) {
    return (
      <div className="quick-card loading">
        <div className="quick-card-header">
          <span className="quick-card-title">
            {t("quickSettings.seedingStorage")}
          </span>
        </div>
        <div className="quick-card-body">
          {t("quickSettings.loadingSeeding")}
        </div>
      </div>
    );
  }

  const currentRatio = seedConfig.globalSeedRatioLimit;
  const currentStrategy = btConfig.piecePickerStrategy || "RarestFirst";
  const isSequential = currentStrategy.toLowerCase().includes("sequential");
  const idleSeedLimit = btConfig.idleSeedingLimitMinutes ?? 0;

  return (
    <div className="quick-card">
      <div className="quick-card-header">
        <span className="quick-card-title">
          {t("quickSettings.seedingStorage")}
        </span>
        <DiskStorageBadge
          compact
          onClick={
            onNavigateSettings ? () => { onNavigateSettings("storage"); } : undefined
          }
        />
      </div>

      <div className="quick-card-body">
        {/* Seed Ratio Limit */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <span>{t("quickSettings.ratioGoal")}</span>
            <span className="quick-control-current">
              {currentRatio === 0 ? "∞" : `${currentRatio.toFixed(1)}x`}
            </span>
          </div>
          <div className="quick-presets-group">
            {RATIO_PRESETS.map((p) => {
              const active = currentRatio === p.value;
              return (
                <button
                  key={p.label}
                  type="button"
                  className={`preset-chip ${active ? "active" : ""}`}
                  onClick={() => { handleSeedUpdate({ globalSeedRatioLimit: p.value }); }
                  }
                  disabled={saveSeedMutation.isPending}
                  title={
                    p.value === 0
                      ? t("quickSettings.unlimitedRatioTitle")
                      : t("quickSettings.targetRatioTitle", {
                          ratio: p.label,
                          0: p.label,
                        })
                  }
                >
                  {p.label}
                </button>
              );
            })}
          </div>
        </div>

        {/* Piece Picker / Sequential Mode Toggle */}
        <div className="quick-toggle-row">
          <label
            className="quick-checkbox-label"
            title={t("quickSettings.sequentialPiecePickingTitle")}
          >
            <input
              type="checkbox"
              checked={isSequential}
              disabled={saveBtMutation.isPending}
              onChange={(e) => { handleBtUpdate({
                  piecePickerStrategy: e.target.checked
                    ? "Sequential"
                    : "RarestFirst",
                }); }
              }
            />
            <span>{t("quickSettings.sequentialPiecePicking")}</span>
          </label>
        </div>

        {/* Idle Seeding Limit */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <span>{t("quickSettings.idleSeeding")}</span>
            <span className="quick-control-current">
              {idleSeedLimit === 0 ? t("quickSettings.off") : `${idleSeedLimit}m`}
            </span>
          </div>
          <div className="quick-presets-group">
            {IDLE_SEED_PRESETS.map((minutes) => (
              <button
                key={minutes}
                type="button"
                className={`preset-chip ${idleSeedLimit === minutes ? "active" : ""}`}
                onClick={() => { handleBtUpdate({ idleSeedingLimitMinutes: minutes }); }}
                disabled={saveBtMutation.isPending}
                title={t("quickSettings.idleSeedingTitle")}
              >
                {minutes === 0 ? t("quickSettings.off") : `${minutes}m`}
              </button>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
};

export default SeedingAutomationCard;
