import { useTranslation } from "../../i18n";
import React, { useEffect } from "react";
import { useFocusTrap } from "../../hooks/useFocusTrap";
import { useSettingsDirty } from "./SettingsDirtyContext";

export function SaveFeedback({
  isPending: _isPending,
  isError,
  isSuccess,
  error,
  dirty,
}: {
  isPending: boolean;
  isError: boolean;
  isSuccess: boolean;
  error: Error | null;
  dirty: boolean;
}) {
  const { t } = useTranslation();

  return (
    <>
      {isError && (
        <span
          className="error"
          style={{
            marginLeft: "0.75rem",
            fontSize: "0.85rem",
            color: "var(--danger)",
          }}
        >
          {t("settingsTabs.shared.failedToSave")}
          {error?.message}
        </span>
      )}
      {isSuccess && !dirty && (
        <span
          style={{
            marginLeft: "0.75rem",
            fontSize: "0.85rem",
            color: "var(--success, #27ae60)",
            fontWeight: 600,
          }}
        >
          {t("settingsTabs.shared.changesSaved")}
        </span>
      )}
    </>
  );
}

export function PendingChangesModal({
  onSave,
  onDiscard,
  onCancel,
}: {
  onSave: () => void;
  onDiscard: () => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const trapRef = useFocusTrap<HTMLDivElement>({
    isOpen: true,
    onClose: onCancel,
  });

  return (
    <div
      className="modal-overlay"
      onClick={onCancel}
      role="dialog"
      aria-modal="true"
      aria-labelledby="pending-changes-modal-title"
      aria-describedby="pending-changes-modal-desc"
    >
      <div
        ref={trapRef}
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
          maxWidth: 420,
          borderRadius: "8px",
          boxShadow: "0 16px 40px rgba(0,0,0,0.7)",
          border: "1px solid var(--border)",
        }}
      >
        <h2
          id="pending-changes-modal-title"
          style={{ margin: "0 0 0.75rem", fontSize: "1.2rem" }}
        >
          {t("settingsTabs.shared.unsavedChangesTitle")}
        </h2>
        <p
          id="pending-changes-modal-desc"
          style={{
            margin: "0 0 1.25rem",
            color: "var(--text-muted)",
            fontSize: "0.9rem",
            lineHeight: 1.4,
          }}
        >
          {t("settingsTabs.shared.unsavedChangesDesc")}
        </p>
        <div style={{ display: "flex", gap: 8, justifyContent: "flex-end" }}>
          <button
            className="btn btn-outline btn-small"
            onClick={onCancel}
            type="button"
          >
            {t("settingsTabs.shared.stayOnPage")}
          </button>
          <button
            className="btn btn-danger btn-small"
            onClick={onDiscard}
            type="button"
          >
            {t("settingsTabs.shared.discardChanges")}
          </button>
          <button
            className="btn btn-primary btn-small"
            onClick={onSave}
            type="button"
            autoFocus
          >
            {t("settingsTabs.shared.saveChanges")}
          </button>
        </div>
      </div>
    </div>
  );
}

export function useUnsavedGuard(dirty: boolean) {
  const { setDirty } = useSettingsDirty();

  useEffect(() => {
    setDirty(dirty);
    return () => {
      setDirty(false);
    };
  }, [dirty, setDirty]);

  useEffect(() => {
    if (!dirty) return;
    const handler = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = "";
    };
    window.addEventListener("beforeunload", handler);
    return () => { window.removeEventListener("beforeunload", handler); };
  }, [dirty]);

  return {
    blocked: false,
    dismiss: () => {},
  };
}

export function SaveBar({
  dirty,
  isPending,
  isError,
  isSuccess,
  error,
  onSave,
}: {
  dirty: boolean;
  isPending: boolean;
  isError: boolean;
  isSuccess: boolean;
  error: Error | null;
  onSave: () => void;
}) {
  const { t } = useTranslation();
  const guard = useUnsavedGuard(dirty);

  return (
    <>
      <div
        className="card"
        style={{
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
          flexWrap: "wrap",
          gap: "1rem",
          padding: "0.75rem 1.25rem",
          marginBottom: "1.25rem",
          borderRadius: "8px",
          boxShadow:
            "0 4px 14px rgba(0, 0, 0, 0.32), 0 1px 3px rgba(0, 0, 0, 0.18)",
          border: dirty
            ? "1px solid rgba(200, 168, 78, 0.5)"
            : "1px solid rgba(255, 255, 255, 0.08)",
          backgroundColor: "var(--bg-secondary)",
          transition: "all 0.2s ease",
        }}
      >
        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: "0.75rem",
            flexWrap: "wrap",
          }}
        >
          <button
            className={`btn ${dirty ? "btn-primary" : "btn-outline"}`}
            onClick={onSave}
            disabled={!dirty || isPending}
            style={{ minWidth: "120px" }}
          >
            {isPending
              ? t("settingsTabs.shared.savingChangesBtn")
              : dirty
                ? t("settingsTabs.shared.saveChangesBtn")
                : t("settingsTabs.shared.noChangesBtn")}
          </button>
          <SaveFeedback
            isPending={isPending}
            isError={isError}
            isSuccess={isSuccess}
            error={error}
            dirty={dirty}
          />
        </div>
        {dirty && (
          <span
            className="badge badge-warning"
            style={{ fontSize: "0.75rem", padding: "0.25rem 0.6rem" }}
          >
            {t("settingsTabs.shared.unsavedChangesBadge")}
          </span>
        )}
      </div>
      {guard.blocked && (
        <PendingChangesModal
          onSave={() => {
            onSave();
            guard.dismiss();
          }}
          onDiscard={guard.dismiss}
          onCancel={guard.dismiss}
        />
      )}
    </>
  );
}

export function SectionCard({
  title,
  description,
  children,
}: {
  title: string;
  description?: string;
  children: React.ReactNode;
}) {
  return (
    <div
      className="card"
      style={{
        padding: "1.25rem",
        marginBottom: "1.25rem",
        borderRadius: "8px",
        boxShadow:
          "0 4px 14px rgba(0, 0, 0, 0.32), 0 1px 3px rgba(0, 0, 0, 0.18)",
        border: "1px solid var(--border-light)",
      }}
    >
      <div
        style={{
          marginBottom: "1.25rem",
          paddingBottom: "0.6rem",
          borderBottom: "1px solid var(--border-light)",
        }}
      >
        <h3
          style={{
            margin: 0,
            fontSize: "1.1rem",
            color: "var(--text-primary)",
            fontWeight: 600,
          }}
        >
          {title}
        </h3>
        {description && (
          <div
            style={{
              fontSize: "0.8rem",
              color: "var(--text-muted)",
              marginTop: "0.25rem",
            }}
          >
            {description}
          </div>
        )}
      </div>
      {children}
    </div>
  );
}

export function NumberInput({
  label,
  value,
  onChange,
  min,
  max,
  step,
  hint,
  helpText,
  suffix,
  disabled,
}: {
  label: string;
  value: number;
  onChange: (v: number) => void;
  min?: number;
  max?: number;
  step?: number;
  hint?: string;
  helpText?: string;
  suffix?: string;
  disabled?: boolean;
}) {
  const displayHint = hint || helpText;
  const inputEl = (
    <input
      type="number"
      className="form-input"
      value={Number.isNaN(value) ? "" : value}
      onChange={(e) => { onChange(
          step && step < 1
            ? Number.parseFloat(e.target.value) || 0
            : Number.parseInt(e.target.value, 10) || 0,
        ); }
      }
      min={min}
      max={max}
      step={step}
      disabled={disabled}
      style={{ borderRadius: suffix ? "6px 0 0 6px" : "6px" }}
    />
  );

  return (
    <div className="form-group">
      <label className="form-label">{label}</label>
      <div className="form-input-wrapper">
        {suffix ? (
          <div className="form-input-with-suffix">
            {inputEl}
            <span className="form-input-suffix">{suffix}</span>
          </div>
        ) : (
          inputEl
        )}
        {displayHint && <span className="form-hint">{displayHint}</span>}
      </div>
    </div>
  );
}

export function TextInput({
  label,
  value,
  onChange,
  onBlur,
  placeholder,
  hint,
  helpText,
  disabled,
  type,
  rightElement,
}: {
  label: string;
  value: string | undefined;
  onChange: (v: string) => void;
  onBlur?: () => void;
  placeholder?: string;
  hint?: string;
  helpText?: string;
  disabled?: boolean;
  type?: string;
  rightElement?: React.ReactNode;
}) {
  const displayHint = hint || helpText;
  return (
    <div className="form-group">
      <label className="form-label">{label}</label>
      <div className="form-input-wrapper">
        {rightElement ? (
          <div
            style={{
              display: "flex",
              gap: "0.5rem",
              alignItems: "center",
              width: "100%",
            }}
          >
            <input
              type={type || "text"}
              className="form-input"
              value={value}
              onChange={(e) => { onChange(e.target.value); }}
              onBlur={onBlur}
              placeholder={placeholder}
              disabled={disabled}
              style={{ borderRadius: "6px", flex: 1, minWidth: 0 }}
            />
            <div style={{ flexShrink: 0 }}>{rightElement}</div>
          </div>
        ) : (
          <input
            type={type || "text"}
            className="form-input"
            value={value ?? ""}
            onChange={(e) => { onChange(e.target.value); }}
            onBlur={onBlur}
            placeholder={placeholder}
            disabled={disabled}
            style={{ borderRadius: "6px" }}
          />
        )}
        {displayHint && <span className="form-hint">{displayHint}</span>}
      </div>
    </div>
  );
}

export function Toggle({
  label,
  checked,
  onChange,
  hint,
  helpText,
  disabled,
  id,
}: {
  label: string;
  checked: boolean;
  onChange: (v: boolean) => void;
  hint?: string;
  helpText?: string;
  disabled?: boolean;
  id?: string;
}) {
  const displayHint = hint || helpText;
  const inputId =
    id || `toggle-${label.toLowerCase().replace(/[^a-z0-9]+/g, "-")}`;
  return (
    <div className="form-group form-group-toggle">
      <div
        style={{
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          gap: "1rem",
          width: "100%",
        }}
      >
        <span
          id={`${inputId}-text`}
          className="form-label"
          role="button"
          tabIndex={0}
          style={{
            cursor: disabled ? "not-allowed" : "pointer",
            userSelect: "none",
            flex: 1,
          }}
          onClick={() => { if (!disabled) onChange(!checked); }}
          onKeyDown={(e) => {
            if (e.key === "Enter" || e.key === " ") {
              e.preventDefault();
              if (!disabled) {
                onChange(!checked);
              }
            }
          }}
        >
          {label}
        </span>
        <label
          htmlFor={inputId}
          className="toggle-switch"
          aria-label={label}
          style={{ flexShrink: 0, margin: 0 }}
        >
          <input
            id={inputId}
            type="checkbox"
            checked={checked}
            disabled={disabled}
            aria-label={label}
            onChange={(e) => { onChange(e.target.checked); }}
          />
          <span className="toggle-slider" />
        </label>
      </div>
      {displayHint && (
        <span className="form-hint" style={{ marginTop: "0.15rem" }}>
          {displayHint}
        </span>
      )}
    </div>
  );
}

export function SelectInput({
  label,
  value,
  onChange,
  options,
  hint,
  helpText,
  disabled,
}: {
  label: string;
  value: string | null | undefined;
  onChange: (v: string) => void;
  options: { value: string; label: string }[];
  hint?: string;
  helpText?: string;
  disabled?: boolean;
}) {
  const displayHint = hint || helpText;
  return (
    <div className="form-group">
      <label className="form-label">{label}</label>
      <div className="form-input-wrapper">
        <select
          className="form-select"
          value={value ?? ""}
          onChange={(e) => { onChange(e.target.value); }}
          disabled={disabled}
          style={{ borderRadius: "6px" }}
        >
          {options.map((o) => (
            <option key={o.value} value={o.value}>
              {o.label}
            </option>
          ))}
        </select>
        {displayHint && <span className="form-hint">{displayHint}</span>}
      </div>
    </div>
  );
}

export function SectionTitle({ children }: { children: React.ReactNode }) {
  return (
    <div
      className="form-section-title"
      style={{
        fontSize: "1.05rem",
        fontWeight: 600,
        color: "var(--accent, #c8a84e)",
        padding: "0.75rem 0 0.5rem",
        marginTop: "1rem",
        marginBottom: "0.5rem",
        borderBottom: "1px solid var(--border-light)",
      }}
    >
      {children}
    </div>
  );
}

export function ModalTestResultBanner({
  result,
  successTitle,
  failedTitle,
}: {
  result: { success: boolean; message?: string } | null;
  successTitle?: string;
  failedTitle?: string;
}) {
  const { t } = useTranslation();
  if (!result) return null;

  return (
    <div
      style={{
        marginTop: "1rem",
        padding: "0.75rem 1rem",
        borderRadius: "6px",
        fontSize: "0.875rem",
        lineHeight: "1.4",
        display: "flex",
        alignItems: "flex-start",
        gap: "0.65rem",
        backgroundColor: result.success
          ? "rgba(40, 167, 69, 0.15)"
          : "rgba(220, 53, 69, 0.15)",
        color: result.success
          ? "var(--success, #28a745)"
          : "var(--danger, #dc3545)",
        border: `1px solid ${
          result.success
            ? "rgba(40, 167, 69, 0.35)"
            : "rgba(220, 53, 69, 0.35)"
        }`,
      }}
    >
      <span
        style={{
          fontWeight: "bold",
          fontSize: "1.1rem",
          lineHeight: "1",
        }}
      >
        {result.success ? "✓" : "✕"}
      </span>
      <div style={{ flex: 1 }}>
        <div style={{ fontWeight: 600 }}>
          {result.success
            ? (successTitle ?? t("settingsTabs.indexers.connectionSuccessful"))
            : (failedTitle ?? t("settingsTabs.indexers.connectionFailedModal"))}
        </div>
        {result.message && (
          <div
            style={{
              marginTop: "0.25rem",
              opacity: 0.95,
              wordBreak: "break-word",
            }}
          >
            {result.message}
          </div>
        )}
      </div>
    </div>
  );
}
