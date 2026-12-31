import React, { useState, useEffect, useRef } from "react";
import { useSeedingConfig, useSaveSeedingConfig } from "../../api/hooks";
import { DownloadIcon, UploadIcon } from "../icons/UIIcons";
import { useToast } from "../../context/ToastContext";
import { useTranslation } from "../../i18n";
import { trackSpeedModeChange } from "../../utils/analytics";

export const DL_STEPS: number[] = [
  0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000,
  1500, 2000, 2500, 3000, 3500, 4000, 4500, 5000, 6000, 7000, 8000, 9000, 10000,
  12000, 14000, 16000, 18000, 20000, 25000, 30000, 40000, 50000, 60000, 75000,
  100000,
];

export const UL_STEPS: number[] = [
  0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000,
  1500, 2000, 2500, 3000, 3500, 4000, 4500, 5000, 6000, 7000, 8000, 9000, 10000,
  12000, 15000, 20000, 25000, 30000, 40000, 50000,
];

export function valueToStepIndex(val: number, steps: number[]): number {
  if (val <= 0) return 0;
  let closestIdx = 0;
  let minDiff = Infinity;
  for (const [i, step] of steps.entries()) {
    const diff = Math.abs(step - val);
    if (diff < minDiff) {
      minDiff = diff;
      closestIdx = i;
    }
  }
  return closestIdx;
}

/**
 * Returns the step value for a slider position (e.g. an input's string value),
 * or undefined when the position is not a valid index into `steps`.
 */
export function stepValueAt(
  steps: number[],
  position: string | number,
): number | undefined {
  const idx = Number(position);
  if (!Number.isInteger(idx) || idx < 0) return undefined;
  const [value] = steps.slice(idx, idx + 1);
  return value as number | undefined;
}

export function formatSpeedLimit(kbps: number): string {
  if (kbps <= 0) return "∞";
  if (kbps < 1000) return `${kbps} KB/s`;
  const mb = kbps / 1000;
  return `${Number(mb.toFixed(mb >= 10 || mb % 1 === 0 ? 0 : 1))} MB/s`;
}

export const BandwidthCard: React.FC = () => {
  const { t } = useTranslation();
  const { data: config, isLoading } = useSeedingConfig();
  const saveMutation = useSaveSeedingConfig();
  const { showToast } = useToast();

  const serverDl = config?.maxDownloadSpeedKbps ?? 0;
  const serverUl = config?.maxUploadSpeedKbps ?? 0;

  const [localDl, setLocalDl] = useState<number>(serverDl);
  const [localUl, setLocalUl] = useState<number>(serverUl);
  const [isDraggingDl, setIsDraggingDl] = useState(false);
  const [isDraggingUl, setIsDraggingUl] = useState(false);

  const localDlRef = useRef<number>(serverDl);
  const localUlRef = useRef<number>(serverUl);

  useEffect(() => {
    if (!isDraggingDl) {
      setLocalDl(serverDl);
      localDlRef.current = serverDl;
    }
  }, [serverDl, isDraggingDl]);

  useEffect(() => {
    if (!isDraggingUl) {
      setLocalUl(serverUl);
      localUlRef.current = serverUl;
    }
  }, [serverUl, isDraggingUl]);

  const handleUpdate = (
    updates: Partial<import("../../api/types").SeedingConfig>,
  ) => {
    if (!config) return;
    saveMutation.mutate(
      {
        ...config,
        ...updates,
      },
      {
        onError: (err: unknown) => {
          const msg = (err as Error).message || "";
          showToast(
            t("quickSettings.failedToUpdateSpeed", {
              error: msg,
              0: msg,
            }),
            "error",
          );
        },
      },
    );
  };

  if (isLoading || !config) {
    return (
      <div className="quick-card loading">
        <div className="quick-card-header">
          <span className="quick-card-title">
            {t("quickSettings.bandwidthLimits")}
          </span>
        </div>
        <div className="quick-card-body">
          {t("quickSettings.loadingBandwidth")}
        </div>
      </div>
    );
  }

  const isAltActive = config.alternativeSpeedEnabled;

  const dlIndex = valueToStepIndex(localDl, DL_STEPS);
  const dlPercent = (dlIndex / (DL_STEPS.length - 1)) * 100;

  const ulIndex = valueToStepIndex(localUl, UL_STEPS);
  const ulPercent = (ulIndex / (UL_STEPS.length - 1)) * 100;

  const handleDlChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setIsDraggingDl(true);
    const nextVal = stepValueAt(DL_STEPS, e.target.value) ?? 0;
    localDlRef.current = nextVal;
    setLocalDl(nextVal);
  };

  const commitDlChange = (e?: React.SyntheticEvent<HTMLInputElement>) => {
    setIsDraggingDl(false);
    let val = localDlRef.current;
    const target = (e?.target || e?.currentTarget) as HTMLInputElement | undefined;
    if (target && typeof target.value === "string") {
      const stepVal = stepValueAt(DL_STEPS, target.value);
      if (stepVal !== undefined) {
        val = stepVal;
        localDlRef.current = val;
        setLocalDl(val);
      }
    }
    handleUpdate({ maxDownloadSpeedKbps: val });
  };

  const setDlDirect = (val: number) => {
    localDlRef.current = val;
    setLocalDl(val);
    handleUpdate({ maxDownloadSpeedKbps: val });
  };

  const handleUlChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    setIsDraggingUl(true);
    const nextVal = stepValueAt(UL_STEPS, e.target.value) ?? 0;
    localUlRef.current = nextVal;
    setLocalUl(nextVal);
  };

  const commitUlChange = (e?: React.SyntheticEvent<HTMLInputElement>) => {
    setIsDraggingUl(false);
    let val = localUlRef.current;
    const target = (e?.target || e?.currentTarget) as HTMLInputElement | undefined;
    if (target && typeof target.value === "string") {
      const stepVal = stepValueAt(UL_STEPS, target.value);
      if (stepVal !== undefined) {
        val = stepVal;
        localUlRef.current = val;
        setLocalUl(val);
      }
    }
    handleUpdate({ maxUploadSpeedKbps: val });
  };

  const setUlDirect = (val: number) => {
    localUlRef.current = val;
    setLocalUl(val);
    handleUpdate({ maxUploadSpeedKbps: val });
  };

  return (
    <div className="quick-card">
      <div className="quick-card-header">
        <span className="quick-card-title">
          {t("quickSettings.bandwidthLimits")}
        </span>
        <button
          type="button"
          className={`quick-pill-btn ${isAltActive ? "active-turtle" : ""}`}
          onClick={() => {
            const next = !isAltActive;
            trackSpeedModeChange("alternative", next);
            handleUpdate({ alternativeSpeedEnabled: next });
          }}
          disabled={saveMutation.isPending}
          title={t("quickSettings.turtleModeToggle")}
        >
          {t("quickSettings.turtleMode")}{" "}
          {isAltActive
            ? t("quickSettings.turtleModeOn")
            : t("quickSettings.turtleModeOff")}
        </button>
      </div>

      <div className="quick-card-body">
        {/* Download Speed Slider */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <DownloadIcon size={13} />
            <span>{t("quickSettings.maxDl")}</span>
            <span className="quick-control-current">
              {formatSpeedLimit(localDl)}
            </span>
          </div>
          <div className="quick-slider-container">
            <button
              type="button"
              className={`quick-slider-bound ${localDl === 0 ? "active" : ""}`}
              onClick={() => { setDlDirect(0); }}
              disabled={saveMutation.isPending}
              title={t("quickSettings.setDownloadToUnlimited")}
              aria-label={t("quickSettings.setDownloadToUnlimited")}
            >
              ∞
            </button>
            <input
              type="range"
              min={0}
              max={DL_STEPS.length - 1}
              value={dlIndex}
              disabled={saveMutation.isPending}
              onChange={handleDlChange}
              onPointerDown={(e) => {
                setIsDraggingDl(true);
                try {
                  (e.target as HTMLElement).setPointerCapture(e.pointerId);
                } catch {
                  // ignore in environments without pointer capture support
                }
              }}
              onPointerUp={(e) => {
                try {
                  if ((e.target as HTMLElement).hasPointerCapture(e.pointerId)) {
                    (e.target as HTMLElement).releasePointerCapture(e.pointerId);
                  }
                } catch {
                  // ignore
                }
                commitDlChange(e);
              }}
              onPointerCancel={(e) => {
                try {
                  if ((e.target as HTMLElement).hasPointerCapture?.(e.pointerId)) {
                    (e.target as HTMLElement).releasePointerCapture?.(e.pointerId);
                  }
                } catch {
                  // ignore
                }
                commitDlChange(e);
              }}
              onKeyUp={commitDlChange}
              onBlur={commitDlChange}
              className="quick-range-slider"
              style={{
                background: `linear-gradient(to right, var(--accent, #ffd166) 0%, var(--accent, #ffd166) ${dlPercent}%, rgba(255, 255, 255, 0.12) ${dlPercent}%, rgba(255, 255, 255, 0.12) 100%)`,
              }}
              title={t("quickSettings.maxDownload", {
                0: formatSpeedLimit(localDl),
                limit: formatSpeedLimit(localDl),
              })}
              aria-label={t("quickSettings.maxDownloadSpeedLimit")}
            />
            <button
              type="button"
              className={`quick-slider-bound ${localDl === DL_STEPS[DL_STEPS.length - 1] ? "active" : ""}`}
              onClick={() => { setDlDirect(DL_STEPS[DL_STEPS.length - 1]); }}
              disabled={saveMutation.isPending}
              title={t("quickSettings.setDownloadToMax", {
                0: formatSpeedLimit(DL_STEPS[DL_STEPS.length - 1]),
                limit: formatSpeedLimit(DL_STEPS[DL_STEPS.length - 1]),
              })}
            >
              100M
            </button>
          </div>
        </div>

        {/* Upload Speed Slider */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <UploadIcon size={13} />
            <span>{t("quickSettings.maxUl")}</span>
            <span className="quick-control-current">
              {formatSpeedLimit(localUl)}
            </span>
          </div>
          <div className="quick-slider-container">
            <button
              type="button"
              className={`quick-slider-bound ${localUl === 0 ? "active" : ""}`}
              onClick={() => { setUlDirect(0); }}
              disabled={saveMutation.isPending}
              title={t("quickSettings.setUploadToUnlimited")}
              aria-label={t("quickSettings.setUploadToUnlimited")}
            >
              ∞
            </button>
            <input
              type="range"
              min={0}
              max={UL_STEPS.length - 1}
              value={ulIndex}
              disabled={saveMutation.isPending}
              onChange={handleUlChange}
              onPointerDown={(e) => {
                setIsDraggingUl(true);
                try {
                  (e.target as HTMLElement).setPointerCapture?.(e.pointerId);
                } catch {
                  // ignore in environments without pointer capture support
                }
              }}
              onPointerUp={(e) => {
                try {
                  if ((e.target as HTMLElement).hasPointerCapture?.(e.pointerId)) {
                    (e.target as HTMLElement).releasePointerCapture?.(e.pointerId);
                  }
                } catch {
                  // ignore
                }
                commitUlChange(e);
              }}
              onPointerCancel={(e) => {
                try {
                  if ((e.target as HTMLElement).hasPointerCapture?.(e.pointerId)) {
                    (e.target as HTMLElement).releasePointerCapture?.(e.pointerId);
                  }
                } catch {
                  // ignore
                }
                commitUlChange(e);
              }}
              onKeyUp={commitUlChange}
              onBlur={commitUlChange}
              className="quick-range-slider"
              style={{
                background: `linear-gradient(to right, var(--accent, #ffd166) 0%, var(--accent, #ffd166) ${ulPercent}%, rgba(255, 255, 255, 0.12) ${ulPercent}%, rgba(255, 255, 255, 0.12) 100%)`,
              }}
              title={t("quickSettings.maxUpload", {
                0: formatSpeedLimit(localUl),
                limit: formatSpeedLimit(localUl),
              })}
              aria-label={t("quickSettings.maxUploadSpeedLimit")}
            />
            <button
              type="button"
              className={`quick-slider-bound ${localUl === UL_STEPS[UL_STEPS.length - 1] ? "active" : ""}`}
              onClick={() => { setUlDirect(UL_STEPS[UL_STEPS.length - 1]); }}
              disabled={saveMutation.isPending}
              title={t("quickSettings.setUploadToMax", {
                0: formatSpeedLimit(UL_STEPS[UL_STEPS.length - 1]),
                limit: formatSpeedLimit(UL_STEPS[UL_STEPS.length - 1]),
              })}
            >
              50M
            </button>
          </div>
        </div>

        {/* Alternative Limits Sub-row if active */}
        {isAltActive && (
          <div className="quick-alt-speed-banner">
            <span
              style={{
                fontSize: "0.75rem",
                color: "var(--accent, #ffd166)",
                fontWeight: 600,
              }}
            >
              {t("quickSettings.altLimitsActive")}
            </span>
            <span
              style={{ fontSize: "0.75rem", color: "var(--text-secondary)" }}
            >
              DL: {config.altDownloadSpeedKbps} KB/s | UL:{" "}
              {config.altUploadSpeedKbps} KB/s
            </span>
          </div>
        )}
      </div>
    </div>
  );
};

export default BandwidthCard;
