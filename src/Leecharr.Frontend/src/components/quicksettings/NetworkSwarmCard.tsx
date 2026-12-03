import React from "react";
import {
  useNetworkConfig,
  useSaveNetworkConfig,
  useBitTorrentConfig,
  useSaveBitTorrentConfig,
  useNetworkStatus,
} from "../../api/hooks";
import { UsersIcon, WifiIcon } from "../icons/UIIcons";
import { useToast } from "../../context/ToastContext";
import { useTranslation } from "../../i18n";

export const GLOBAL_CONN_OPTIONS = [100, 200, 300, 500, 1000];
export const PER_TORRENT_CONN_OPTIONS = [20, 50, 80, 100, 200];
export const UPLOAD_SLOT_OPTIONS = [2, 4, 8, 16, 32, 64];
export const HALF_OPEN_OPTIONS = [10, 25, 50, 100, 200];

const ENCRYPTION_OPTIONS = [
  { value: "preferEncrypted", label: "Prefer", labelKey: "encryptionPrefer" },
  { value: "forceEncrypted", label: "Require", labelKey: "encryptionRequire" },
  { value: "allowPlaintext", label: "Allow plain", labelKey: "encryptionAllowPlain" },
  { value: "disabled", label: "Off", labelKey: "encryptionOff" },
];

export const NetworkSwarmCard: React.FC = () => {
  const { t } = useTranslation();
  const { data: netConfig, isLoading: netLoading } = useNetworkConfig();
  const saveNetMutation = useSaveNetworkConfig();

  const { data: btConfig, isLoading: btLoading } = useBitTorrentConfig();
  const saveBtMutation = useSaveBitTorrentConfig();

  const { data: netStatus } = useNetworkStatus();
  const { showToast } = useToast();

  const handleNetUpdate = (
    updates: Partial<import("../../api/types").NetworkConfig>,
  ) => {
    if (!netConfig) return;
    saveNetMutation.mutate(
      {
        ...netConfig,
        ...updates,
      },
      {
        onError: (err: unknown) => {
          const msg = (err as Error).message || "";
          showToast(
            t("quickSettings.failedToUpdateNetwork", {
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
          const msg = (err as Error)?.message || "";
          showToast(
            t("quickSettings.failedToUpdateProtocol", {
              error: msg,
              0: msg,
            }),
            "error",
          );
        },
      },
    );
  };

  if (netLoading || btLoading || !netConfig || !btConfig) {
    return (
      <div className="quick-card loading">
        <div className="quick-card-header">
          <span className="quick-card-title">
            {t("quickSettings.networkSwarms")}
          </span>
        </div>
        <div className="quick-card-body">
          {t("quickSettings.loadingNetwork")}
        </div>
      </div>
    );
  }

  const globalConns = netConfig.maxGlobalConnections;
  const perTorrentConns = netConfig.maxPerTorrentConnections;
  const uploadSlots = netConfig.maxUploadSlots;
  const halfOpenConnections = netConfig.maximumHalfOpenConnections ?? 50;
  const vpnKillSwitch = netConfig.enableVpnKillSwitch ?? false;
  const dht = btConfig.enableDht;
  const pex = btConfig.enablePex;
  const lpd = btConfig.enableLpd;
  const encryptionMode = btConfig.encryptionMode || "preferEncrypted";

  const activeInterface =
    netStatus?.networkInterface || netConfig.bindInterface || "All";

  return (
    <div className="quick-card">
      <div className="quick-card-header">
        <span className="quick-card-title">
          {t("quickSettings.networkSwarms")}
        </span>
        <button
          type="button"
          className={`quick-vpn-badge ${vpnKillSwitch ? "vpn-active" : ""}`}
          onClick={() => { handleNetUpdate({ enableVpnKillSwitch: !vpnKillSwitch }); }
          }
          title={
            vpnKillSwitch
              ? t("quickSettings.killSwitchActiveTitle", {
                  interface: activeInterface,
                  0: activeInterface,
                })
              : t("quickSettings.killSwitchDisabledTitle")
          }
        >
          {vpnKillSwitch
            ? t("quickSettings.killSwitchOn")
            : t("quickSettings.killSwitchOff")}
        </button>
      </div>

      <div className="quick-card-body">
        {/* Max Global Connections */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <UsersIcon size={12} />
            <span>{t("quickSettings.maxConns")}</span>
          </div>
          <div className="quick-inline-inputs">
            <div
              className="quick-mini-input-group"
              title={t("quickSettings.globalMaxConnsTitle")}
            >
              <span className="quick-mini-label">
                {t("quickSettings.global")}
              </span>
              <select
                className="quick-select"
                value={globalConns}
                onChange={(e) => { handleNetUpdate({
                    maxGlobalConnections: Number.parseInt(e.target.value, 10),
                  }); }
                }
              >
                {!GLOBAL_CONN_OPTIONS.includes(globalConns) && (
                  <option key={globalConns} value={globalConns}>
                    {globalConns} (Custom)
                  </option>
                )}
                {GLOBAL_CONN_OPTIONS.map((val) => (
                  <option key={val} value={val}>
                    {val}
                  </option>
                ))}
              </select>
            </div>
            <div
              className="quick-mini-input-group"
              title={t("quickSettings.perTorrentMaxConnsTitle")}
            >
              <span className="quick-mini-label">
                {t("quickSettings.perTorrent")}
              </span>
              <select
                className="quick-select"
                value={perTorrentConns}
                onChange={(e) => { handleNetUpdate({
                    maxPerTorrentConnections: Number.parseInt(e.target.value, 10),
                  }); }
                }
              >
                {!PER_TORRENT_CONN_OPTIONS.includes(perTorrentConns) && (
                  <option key={perTorrentConns} value={perTorrentConns}>
                    {perTorrentConns} (Custom)
                  </option>
                )}
                {PER_TORRENT_CONN_OPTIONS.map((val) => (
                  <option key={val} value={val}>
                    {val}
                  </option>
                ))}
              </select>
            </div>
          </div>
        </div>

        {/* Socket Limits */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <UsersIcon size={12} />
            <span>{t("quickSettings.socketLimits")}</span>
          </div>
          <div className="quick-inline-inputs">
            <div className="quick-mini-input-group" title={t("quickSettings.uploadSlotsTitle")}>
              <span className="quick-mini-label">{t("quickSettings.slots")}</span>
              <select
                className="quick-select"
                value={uploadSlots}
                onChange={(e) => {
                  handleNetUpdate({ maxUploadSlots: Number.parseInt(e.target.value, 10) });
                }}
              >
                {!UPLOAD_SLOT_OPTIONS.includes(uploadSlots) && (
                  <option value={uploadSlots}>{uploadSlots} (Custom)</option>
                )}
                {UPLOAD_SLOT_OPTIONS.map((value) => (
                  <option key={value} value={value}>{value}</option>
                ))}
              </select>
            </div>
            <div className="quick-mini-input-group" title={t("quickSettings.halfOpenTitle")}>
              <span className="quick-mini-label">{t("quickSettings.halfOpen")}</span>
              <select
                className="quick-select"
                value={halfOpenConnections}
                onChange={(e) => {
                  handleNetUpdate({ maximumHalfOpenConnections: Number.parseInt(e.target.value, 10) });
                }}
              >
                {!HALF_OPEN_OPTIONS.includes(halfOpenConnections) && (
                  <option value={halfOpenConnections}>{halfOpenConnections} (Custom)</option>
                )}
                {HALF_OPEN_OPTIONS.map((value) => (
                  <option key={value} value={value}>{value}</option>
                ))}
              </select>
            </div>
          </div>
        </div>

        {/* Protocol Switches */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <WifiIcon size={12} />
            <span>{t("quickSettings.protocols")}</span>
          </div>
          <div className="quick-protocol-chips">
            <label
              className={`protocol-chip ${dht ? "active" : ""}`}
              title={t("quickSettings.dhtTitle")}
            >
              <input
                type="checkbox"
                checked={dht}
                onChange={(e) => { handleBtUpdate({ enableDht: e.target.checked }); }
                }
              />
              <span>{t("quickSettings.dht")}</span>
            </label>
            <label
              className={`protocol-chip ${pex ? "active" : ""}`}
              title={t("quickSettings.pexTitle")}
            >
              <input
                type="checkbox"
                checked={pex}
                onChange={(e) => { handleBtUpdate({ enablePex: e.target.checked }); }
                }
              />
              <span>{t("quickSettings.pex")}</span>
            </label>
            <label
              className={`protocol-chip ${lpd ? "active" : ""}`}
              title={t("quickSettings.lpdTitle")}
            >
              <input
                type="checkbox"
                checked={lpd}
                onChange={(e) => { handleBtUpdate({ enableLpd: e.target.checked }); }
                }
              />
              <span>{t("quickSettings.lpd")}</span>
            </label>
          </div>
        </div>

        {/* Peer Encryption */}
        <div className="quick-control-row">
          <div className="quick-control-label">
            <WifiIcon size={12} />
            <span>{t("quickSettings.encryption")}</span>
          </div>
          <select
            className="quick-select"
            value={encryptionMode}
            onChange={(e) => { handleBtUpdate({ encryptionMode: e.target.value }); }}
            title={t("quickSettings.encryptionTitle")}
          >
            {ENCRYPTION_OPTIONS.map((option) => (
              <option key={option.value} value={option.value}>
                {t(`quickSettings.${option.labelKey}`, option.label)}
              </option>
            ))}
          </select>
        </div>
      </div>
    </div>
  );
};

export default NetworkSwarmCard;
