import { Link } from "react-router";
import { useHealthChecks } from "../api/hooks";
import { useTranslation } from "../i18n";

type StorageHealthCheck = {
  source?: string;
  type?: string | number;
  message?: string | null;
};

function isWarningOrError(type: string | number | undefined): boolean {
  if (typeof type === "string") {
    const normalized = type.toLowerCase();
    return normalized === "warning" || normalized === "error";
  }

  return type === 2 || type === 3;
}

export function isStorageWriteabilityIssue(
  check: StorageHealthCheck,
): boolean {
  return (
    check.source?.toLowerCase() === "downloadstoragepermissions" &&
    isWarningOrError(check.type) &&
    Boolean(check.message?.trim())
  );
}

export default function StorageWriteabilityBanner() {
  const { t } = useTranslation();
  const { data: checks } = useHealthChecks();
  const issue = checks?.find(isStorageWriteabilityIssue);

  if (!issue) {
    return null;
  }

  return (
    <div
      className="storage-writeability-banner"
      role="alert"
      aria-live="assertive"
    >
      <div className="storage-writeability-banner-content">
        <span className="storage-writeability-banner-icon" aria-hidden="true">
          ⚠️
        </span>
        <div>
          <strong>
            {t("storage.writeabilityTitle", "Download storage is not writable")}
          </strong>
          <div className="storage-writeability-banner-message">
            {issue.message}
          </div>
        </div>
      </div>
      <Link className="storage-writeability-banner-action" to="/settings/storage">
        {t("storage.openSettings", "Open storage settings")}
      </Link>
    </div>
  );
}
