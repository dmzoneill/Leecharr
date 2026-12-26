import { useTranslation } from "../../i18n";
import { useState, useEffect } from "react";
import { useNavigate } from "react-router";
import { useGeneralConfig, useSaveGeneralConfig } from "../../api/hooks";
import { api } from "../../api/client";
import { useToast } from "../../context/ToastContext";
import { useConfirm } from "../../context/ConfirmContext";
import { useEscapeKey } from "../../hooks/useEscapeKey";
import {
  IdentityProviderDefinition,
  IdentityProviderType,
} from "../../api/types";
import {
  TIMEOUT_OPTIONS,
  getStoredIdleTimeout,
  setStoredIdleTimeout,
} from "../../hooks/useIdleTimer";
import {
  SaveBar,
  SectionCard,
  SelectInput,
  TextInput,
  Toggle,
  NumberInput,
} from "./shared";
import {
  useBlocklistStatus,
  useUpdateBlocklistConfig,
  useSyncBlocklist,
  testBlocklistIp,
} from "../../api/blocklist";
import { trackSecurityConfigSave } from "../../utils/analytics";

const PROVIDER_TEMPLATES: Record<
  string,
  Partial<IdentityProviderDefinition>
> = {
  authentik: {
    providerId: "authentik",
    name: "Authentik",
    providerType: 0, // OIDC
    issuerUrl: "https://auth.example.com/application/o/leecharr/",
    scopes: "openid profile email groups",
    buttonText: "Sign in with Authentik",
    roleMappingRules:
      '{"Admin":"^(admin|authentik Admins|infrastructure)$","Operator":"^(operators|media-managers)$"}',
  },
  keycloak: {
    providerId: "keycloak",
    name: "Keycloak",
    providerType: 0, // OIDC
    issuerUrl: "https://keycloak.example.com/realms/master",
    scopes: "openid profile email roles",
    buttonText: "Sign in with Keycloak",
    roleMappingRules:
      '{"Admin":"^(realm-admin|leecharr-admin)$","Operator":"^(leecharr-operator)$"}',
  },
  authelia: {
    providerId: "authelia",
    name: "Authelia",
    providerType: 0, // OIDC
    issuerUrl: "https://auth.example.com",
    scopes: "openid profile email groups",
    buttonText: "Sign in with Authelia",
    roleMappingRules: '{"Admin":"^(admins|devops)$"}',
  },
  google: {
    providerId: "google",
    name: "Google",
    providerType: 2, // Social
    issuerUrl: "https://accounts.google.com",
    scopes: "openid profile email",
    buttonText: "Sign in with Google",
  },
  github: {
    providerId: "github",
    name: "GitHub",
    providerType: 2, // Social
    issuerUrl: "https://github.com",
    scopes: "read:user user:email",
    buttonText: "Sign in with GitHub",
  },
  apple: {
    providerId: "apple",
    name: "Apple",
    providerType: 2, // Social
    issuerUrl: "https://appleid.apple.com",
    scopes: "name email",
    buttonText: "Sign in with Apple",
  },
  facebook: {
    providerId: "facebook",
    name: "Facebook",
    providerType: 2, // Social
    issuerUrl: "https://www.facebook.com",
    scopes: "email public_profile",
    buttonText: "Sign in with Facebook",
  },
  saml: {
    providerId: "enterprise-saml",
    name: "Enterprise SAML 2.0",
    providerType: 1, // SAML
    issuerUrl: "https://idp.example.com/sso/saml",
    metadataUrl: "https://idp.example.com/metadata.xml",
    certificate:
      "-----BEGIN CERTIFICATE-----\nMIICXjCCAcegAwIBAgIJAP9...\n-----END CERTIFICATE-----",
    buttonText: "Single Sign-On (SAML)",
  },
};

const parseAuthRequired = (val: unknown): number => {
  if (typeof val === "number") return val;
  if (typeof val === "string") {
    const lower = val.toLowerCase();
    if (lower === "enabled" || lower === "0") return 0;
    if (lower === "disabledforlocaladdresses" || lower === "1") return 1;
    if (lower === "disabledforlocalhost" || lower === "2") return 2;
  }
  return 1;
};

const BLOCKLIST_INTERVAL_PRESET_HOURS = [24, 72, 168, 336, 720];

export function SecuritySettingsTab() {
  const { t } = useTranslation();

  const navigate = useNavigate();
  const toast = useToast();
  const { showToast } = toast;
  const { data: config, isLoading } = useGeneralConfig();
  const saveMutation = useSaveGeneralConfig();

  const [idleTimeout, setIdleTimeout] = useState<number>(() =>
    getStoredIdleTimeout(),
  );

  const handleIdleTimeoutChange = (seconds: number) => {
    setIdleTimeout(seconds);
    setStoredIdleTimeout(seconds);
    showToast(
      t(
        "settingsTabs.security.sessionTimeoutUpdated",
        "Session inactivity lock timeout updated",
      ),
      "info",
    );
  };

  const [form, setForm] = useState({
    authenticationEnabled: false,
    authenticationRequired: 1,
    apiKey: "",
    csrfProtectionEnabled: true,
    hostHeaderValidationEnabled: false,
    allowedHosts: "",
    allowedCorsOrigins: "",
    terminalAccessEnabled: true,
    allowPrivateNetworkRequests: true,
    allowedSsrfHostnames: "",
    allowedSsrfSubnets: "",
  });

  const [providers, setProviders] = useState<IdentityProviderDefinition[]>([]);
  const [loadingProviders, setLoadingProviders] = useState(false);
  const [editingProvider, setEditingProvider] =
    useState<Partial<IdentityProviderDefinition> | null>(null);
  const confirm = useConfirm();
  useEscapeKey(() => {
    setEditingProvider(null);
    setShowSecret(false);
  }, Boolean(editingProvider));
  const [isNewProvider, setIsNewProvider] = useState(false);
  const [testResult, setTestResult] = useState<{
    success: boolean;
    message: string;
  } | null>(null);
  const [testing, setTesting] = useState(false);

  const [copied, setCopied] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [showSecret, setShowSecret] = useState(false);
  const [showApiKey, setShowApiKey] = useState(false);
  const [revealedApiKey, setRevealedApiKey] = useState<string | null>(null);
  const [loadingApiKey, setLoadingApiKey] = useState(false);

  // Peer IP Blocklist state
  const { data: blocklistData } = useBlocklistStatus();
  const updateBlocklistMutation = useUpdateBlocklistConfig();
  const syncBlocklistMutation = useSyncBlocklist();

  const [blocklistForm, setBlocklistForm] = useState({
    enabled: false,
    url: "",
    autoUpdateEnabled: true,
    autoUpdateIntervalHours: 24,
    autoUpdateIntervalDays: 1,
  });
  const [blocklistDirty, setBlocklistDirty] = useState(false);
  const [customInterval, setCustomInterval] = useState(false);

  // IP Diagnostics state
  const [diagnosticsOpen, setDiagnosticsOpen] = useState(false);
  const [testIpInput, setTestIpInput] = useState("");
  const [testingIp, setTestingIp] = useState(false);
  const [ipTestResult, setIpTestResult] = useState<{
    isBlocked: boolean;
    rule: string | null;
  } | null>(null);

  useEffect(() => {
    if (blocklistData) {
      const intervalHours = blocklistData.autoUpdateIntervalHours;
      setBlocklistForm({
        enabled: blocklistData.enabled,
        url: blocklistData.url,
        autoUpdateEnabled: blocklistData.autoUpdateEnabled,
        autoUpdateIntervalHours: intervalHours,
        autoUpdateIntervalDays: blocklistData.autoUpdateIntervalDays,
      });
      const isPreset = BLOCKLIST_INTERVAL_PRESET_HOURS.includes(intervalHours);
      setCustomInterval(!isPreset);
      setBlocklistDirty(false);
    }
  }, [blocklistData]);

  const updateBlocklist = <K extends keyof typeof blocklistForm>(
    key: K,
    val: (typeof blocklistForm)[K],
  ) => {
    setBlocklistForm((prev) => ({ ...prev, [key]: val }));
    setBlocklistDirty(true);
  };

  const handleSaveBlocklist = async () => {
    try {
      await updateBlocklistMutation.mutateAsync(blocklistForm);
      setBlocklistDirty(false);
      showToast("Peer blocklist configuration saved", "success");
    } catch (err: unknown) {
      const errObj = err as Error | null;
      showToast(
        errObj?.message || "Failed to save blocklist configuration",
        "error",
      );
    }
  };

  const handleSyncBlocklist = async () => {
    try {
      const res = await syncBlocklistMutation.mutateAsync();
      if (res.success) {
        showToast(
          `Blocklist synchronized: ${res.ruleCount.toLocaleString()} rules active`,
          "success",
        );
      } else {
        showToast(
          `Blocklist sync warning: ${res.status || res.message}`,
          "info",
        );
      }
    } catch (err: unknown) {
      const errObj = err as Error | null;
      showToast(errObj?.message || "Failed to synchronize blocklist", "error");
    }
  };

  const handleCheckIp = async () => {
    if (!testIpInput.trim()) return;
    try {
      setTestingIp(true);
      setIpTestResult(null);
      const res = await testBlocklistIp(testIpInput.trim());
      setIpTestResult(res);
    } catch (err: unknown) {
      const errObj = err as Error | null;
      showToast(
        errObj?.message || "Failed to verify IP against blocklist",
        "error",
      );
    } finally {
      setTestingIp(false);
    }
  };

  useEffect(() => {
    if (config) {
      setForm({
        authenticationEnabled: config.authenticationEnabled,
        authenticationRequired: parseAuthRequired(
          config.authenticationRequired,
        ),
        apiKey: config.apiKey,
        csrfProtectionEnabled: config.csrfProtectionEnabled ?? true,
        hostHeaderValidationEnabled:
          config.hostHeaderValidationEnabled ?? false,
        allowedHosts: config.allowedHosts ?? "",
        allowedCorsOrigins: config.allowedCorsOrigins ?? "",
        terminalAccessEnabled: config.terminalAccessEnabled ?? true,
        allowPrivateNetworkRequests: config.allowPrivateNetworkRequests ?? true,
        allowedSsrfHostnames: config.allowedSsrfHostnames ?? "",
        allowedSsrfSubnets: config.allowedSsrfSubnets ?? "",
      });

      setDirty(false);
      setRevealedApiKey(null);
      setShowApiKey(false);
    }
  }, [config]);

  useEffect(() => {
    void loadProviders();
  }, []);

  const loadProviders = async () => {
    try {
      setLoadingProviders(true);
      const list = await api.getIdProviders();
      setProviders(list || []);
    } catch {
      // Ignore
    } finally {
      setLoadingProviders(false);
    }
  };

  const update = <K extends keyof typeof form>(
    key: K,
    val: (typeof form)[K],
  ) => {
    setForm((prev) => ({ ...prev, [key]: val }));
    setDirty(true);
  };

  const generateApiKey = () => {
    const bytes = new Uint8Array(16);
    window.crypto.getRandomValues(bytes);
    const key = Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join(
      "",
    );
    setRevealedApiKey(key);
    setShowApiKey(true);
    update("apiKey", key);
  };

  const handleToggleShowApiKey = async () => {
    if (showApiKey) {
      setShowApiKey(false);
      return;
    }

    if (revealedApiKey || (!form.apiKey.includes("*") && form.apiKey)) {
      setShowApiKey(true);
      return;
    }

    try {
      setLoadingApiKey(true);
      const res = await api.getApiKey();
      if (res.apiKey) {
        setRevealedApiKey(res.apiKey);
        setShowApiKey(true);
      }
    } catch {
      toast.showToast(
        t("settingsTabs.batch2.failedToRetrieveUnmaskedApiKey"),
        "error",
      );
    } finally {
      setLoadingApiKey(false);
    }
  };

  const handleCopyApiKey = async () => {
    if (!navigator.clipboard?.writeText) {
      toast?.showToast(
        t("settingsTabs.batch2.clipboardApiNotAvailable"),
        "error",
      );
      return;
    }

    try {
      let keyToCopy = form.apiKey;
      if (revealedApiKey) {
        keyToCopy = revealedApiKey;
      } else if (!keyToCopy || keyToCopy.includes("*")) {
        const res = await api.getApiKey();
        keyToCopy = res.apiKey;
        setRevealedApiKey(res.apiKey);
      }

      if (!keyToCopy || keyToCopy.includes("*")) {
        toast.showToast(t("settingsTabs.batch2.noApiKeyAvailable"), "error");
        return;
      }

      await navigator.clipboard.writeText(keyToCopy);
      setCopied(true);
      setTimeout(() => { setCopied(false); }, 2000);
      toast?.showToast(
        t("settingsTabs.batch2.apiKeyCopiedToClipboard"),
        "success",
      );
    } catch {
      toast.showToast(t("settingsTabs.batch2.failedToCopyApiKey"), "error");
    }
  };

  const handleSave = () => {
    if (!config) return;
    trackSecurityConfigSave({
      auth_type: form.authenticationEnabled ? "forms" : "none",
      has_api_key: Boolean(form.apiKey),
    });
    saveMutation.mutate(
      {
        ...config,
        authenticationEnabled: form.authenticationEnabled,
        authenticationRequired: form.authenticationRequired,
        apiKey: form.apiKey,
        csrfProtectionEnabled: form.csrfProtectionEnabled,
        hostHeaderValidationEnabled: form.hostHeaderValidationEnabled,
        allowedHosts: form.allowedHosts,
        allowedCorsOrigins: form.allowedCorsOrigins,
        terminalAccessEnabled: form.terminalAccessEnabled,
        allowPrivateNetworkRequests: form.allowPrivateNetworkRequests,
        allowedSsrfHostnames: form.allowedSsrfHostnames,
        allowedSsrfSubnets: form.allowedSsrfSubnets,
      },

      {
        onSuccess: () => { setDirty(false); },
      },
    );
  };

  const handleOpenAdd = (templateKey = "authentik") => {
    const template =
      Object.entries(PROVIDER_TEMPLATES).find(
        ([key]) => key === templateKey,
      )?.[1] || PROVIDER_TEMPLATES.authentik;
    setEditingProvider({
      ...template,
      isEnabled: true,
      clientId: "",
      clientSecret: "",
    });
    setIsNewProvider(true);
    setTestResult(null);
    setShowSecret(false);
  };

  const handleOpenEdit = (p: IdentityProviderDefinition) => {
    setEditingProvider({ ...p });
    setIsNewProvider(false);
    setTestResult(null);
    setShowSecret(false);
  };

  const handleSaveProvider = async () => {
    if (
      !editingProvider ||
      !editingProvider.providerId ||
      !editingProvider.name
    )
      return;

    try {
      if (isNewProvider) {
        await api.createIdProvider(editingProvider);
      } else if (editingProvider.id) {
        await api.updateIdProvider(editingProvider.id, editingProvider);
      }
      setEditingProvider(null);
      setShowSecret(false);
      await loadProviders();
      showToast(
        t("settingsTabs.batch2.identityProviderSavedSuccessfully"),
        "success",
      );
    } catch (err: unknown) {
      const errObj = err as Error | null;
      showToast(
        errObj?.message ||
          t("settingsTabs.batch2.failedToSaveIdentityProvider"),
        "error",
      );
    }
  };

  const handleDeleteProvider = async (id: number) => {
    const ok = await confirm({
      title: t("settingsTabs.batch2.removeIdentityProvider"),
      message: t("settingsTabs.batch2.areYouSureRemoveIdp"),
      danger: true,
      confirmText: t("settingsTabs.batch2.remove"),
    });
    if (!ok) return;

    try {
      await api.deleteIdProvider(id);
      await loadProviders();
      showToast(t("settingsTabs.batch2.identityProviderRemoved"), "success");
    } catch (err: unknown) {
      const errObj = err as Error | null;
      showToast(
        errObj?.message ||
          t("settingsTabs.batch2.failedToDeleteIdentityProvider"),
        "error",
      );
    }
  };

  const handleTestConnection = async () => {
    if (!editingProvider) return;
    try {
      setTesting(true);
      setTestResult(null);
      const res = await api.testIdProvider(editingProvider);
      setTestResult(res);
    } catch (err: unknown) {
      const errObj = err as Error | null;
      setTestResult({
        success: false,
        message:
          errObj?.message || t("settingsTabs.notifications.connectionFailed"),
      });
    } finally {
      setTesting(false);
    }
  };

  if (isLoading) {
    return (
      <div className="loading" style={{ padding: "2rem" }}>
        {t("settingsTabs.batch2.loadingSecurityParameters")}
      </div>
    );
  }

  return (
    <div>
      <SaveBar
        dirty={dirty}
        isPending={saveMutation.isPending}
        isError={saveMutation.isError}
        isSuccess={saveMutation.isSuccess}
        error={saveMutation.error as Error | null}
        onSave={handleSave}
      />

      <SectionCard
        title={t("settingsTabs.batch2.authenticationAndAccessGate")}
        description={t("settingsTabs.batch2.configureUserLoginProtection")}
      >
        <div style={{ display: "flex", flexDirection: "column", gap: "1rem" }}>
          <Toggle
            label={t("settingsTabs.batch2.enableWebUiAuthentication")}
            checked={form.authenticationEnabled}
            onChange={(v) => { update("authenticationEnabled", v); }}
            hint={t("settingsTabs.batch2.requireLoginBeforeAccessingWebUi")}
          />

          {form.authenticationEnabled && (
            <SelectInput
              label="Authentication Requirement"
              value={String(form.authenticationRequired)}
              onChange={(v) => { update("authenticationRequired", Number(v)); }}
              options={[
                {
                  value: "1",
                  label:
                    "Disabled for Local Addresses (LAN & localhost bypass)",
                },
                {
                  value: "0",
                  label: "Enabled (Required for all connections)",
                },
                {
                  value: "2",
                  label: "Disabled for Localhost (Only localhost bypasses)",
                },
              ]}
              hint="Controls which clients bypass login challenges. 'Disabled for Local Addresses' permits LAN clients and companion apps to access Leecharr without authentication."
            />
          )}

          <SelectInput
            label="Session Inactivity Lock Timeout"
            value={String(idleTimeout)}
            onChange={(v) => { handleIdleTimeoutChange(Number(v)); }}
            options={TIMEOUT_OPTIONS.map((opt) => ({
              value: String(opt.value),
              label: opt.label,
            }))}
            hint="Automatically lock screen and require password/PIN re-entry after inactivity without discarding active form state"
          />

          {form.authenticationEnabled && (
            <div
              style={{
                backgroundColor: "var(--bg-primary)",
                padding: "1rem",
                borderRadius: "6px",
                border: "1px solid var(--border)",
              }}
            >
              <div
                style={{ fontSize: "0.85rem", color: "var(--text-secondary)" }}
              >
                {form.authenticationRequired === 1 && (
                  <span>
                    Authentication is enabled for external connections. Clients
                    connecting from local or private networks (LAN) and
                    localhost bypass authentication.
                  </span>
                )}
                {form.authenticationRequired === 2 && (
                  <span>
                    Authentication is enabled. Clients connecting from localhost
                    (127.0.0.1 / ::1) bypass authentication, while LAN and
                    external clients must authenticate.
                  </span>
                )}
                {form.authenticationRequired === 0 && (
                  <span>
                    Authentication is enabled for all connections. All clients
                    (LAN, local, and external) must authenticate using local
                    credentials or configured SSO / Identity Providers below.
                  </span>
                )}
              </div>
            </div>
          )}
        </div>
      </SectionCard>

      <SectionCard
        title={t("settingsTabs.batch2.webUiSecurityAndRequestOriginProtection")}
        description={t("settingsTabs.batch2.preventCsrfAndDnsRebindingAttacks")}
      >
        <div style={{ display: "flex", flexDirection: "column", gap: "1rem" }}>
          <Toggle
            label={t("settingsTabs.batch2.enableCsrfProtection")}
            checked={form.csrfProtectionEnabled}
            onChange={(v) => { update("csrfProtectionEnabled", v); }}
            hint={t("settingsTabs.batch2.enforcesStrictOriginRefererChecks")}
          />

          <Toggle
            label={t("settingsTabs.batch2.enableStrictHostHeaderValidation")}
            checked={form.hostHeaderValidationEnabled}
            onChange={(v) => { update("hostHeaderValidationEnabled", v); }}
            hint={t("settingsTabs.batch2.preventsDnsRebindingAttacks")}
          />

          <Toggle
            label={t("terminal.title")}
            checked={form.terminalAccessEnabled}
            onChange={(v) => { update("terminalAccessEnabled", v); }}
            hint={t("terminal.executeCommands")}
          />

          <Toggle
            label="Allow Private / LAN Network Requests"
            checked={form.allowPrivateNetworkRequests}
            onChange={(v) => { update("allowPrivateNetworkRequests", v); }}
            hint="Permits connections to local and private IP addresses (localhost, Prowlarr, Sonarr, Radarr, LAN). Cloud metadata endpoints remain strictly blocked."
          />

          {!form.allowPrivateNetworkRequests && (
            <>
              <TextInput
                label="Allowed SSRF Hostnames"
                value={form.allowedSsrfHostnames}
                onChange={(v) => { update("allowedSsrfHostnames", v); }}
                hint="Comma-separated hostnames or wildcards permitted when private network requests are restricted (e.g. prowlarr, *.local, sonarr.lan)."
              />
              <TextInput
                label="Allowed SSRF Subnets"
                value={form.allowedSsrfSubnets}
                onChange={(v) => { update("allowedSsrfSubnets", v); }}
                hint="Comma-separated IP addresses or CIDR blocks permitted when private network requests are restricted (e.g. 192.168.1.0/24, 10.0.0.5)."
              />
            </>
          )}

          {form.hostHeaderValidationEnabled && (
            <TextInput
              label={t("settingsTabs.batch2.allowedHostHeadersWhitelist")}
              value={form.allowedHosts}
              onChange={(v) => { update("allowedHosts", v); }}
              hint={t(
                "settingsTabs.batch2.commaSeparatedListOfAllowedHostnames",
              )}
            />
          )}

          <TextInput
            label="Allowed CORS Origins"
            value={form.allowedCorsOrigins}
            onChange={(v) => { update("allowedCorsOrigins", v); }}
            hint="Comma-separated list of allowed CORS origins (e.g. http://localhost:3000, https://dashboard.lan)."
          />
        </div>
      </SectionCard>

      <SectionCard
        title={t("settingsTabs.batch2.identityProvidersAndSso")}
        description={t("settingsTabs.batch2.integrateSelfHostedIdps")}
      >
        <div
          style={{ display: "flex", flexDirection: "column", gap: "1.25rem" }}
        >
          <div
            style={{
              display: "flex",
              justifyContent: "space-between",
              alignItems: "center",
              flexWrap: "wrap",
              gap: "0.5rem",
            }}
          >
            <div
              style={{ fontSize: "0.85rem", color: "var(--text-secondary)" }}
            >
              {t("settingsTabs.batch2.configuredIdentityProviders")} (
              {providers.length})
            </div>
            <div style={{ display: "flex", gap: "0.5rem", flexWrap: "wrap" }}>
              <button
                type="button"
                className="btn btn-outline"
                onClick={() => { handleOpenAdd("authentik"); }}
                style={{ fontSize: "0.8rem", padding: "4px 10px" }}
              >
                + Authentik
              </button>
              <button
                type="button"
                className="btn btn-outline"
                onClick={() => { handleOpenAdd("keycloak"); }}
                style={{ fontSize: "0.8rem", padding: "4px 10px" }}
              >
                + Keycloak
              </button>
              <button
                type="button"
                className="btn btn-outline"
                onClick={() => { handleOpenAdd("authelia"); }}
                style={{ fontSize: "0.8rem", padding: "4px 10px" }}
              >
                + Authelia
              </button>
              <button
                type="button"
                className="btn btn-outline"
                onClick={() => { handleOpenAdd("google"); }}
                style={{ fontSize: "0.8rem", padding: "4px 10px" }}
              >
                + Google
              </button>
              <button
                type="button"
                className="btn btn-outline"
                onClick={() => { handleOpenAdd("github"); }}
                style={{ fontSize: "0.8rem", padding: "4px 10px" }}
              >
                + GitHub
              </button>
              <button
                type="button"
                className="btn btn-outline"
                onClick={() => { handleOpenAdd("apple"); }}
                style={{ fontSize: "0.8rem", padding: "4px 10px" }}
              >
                + Apple
              </button>
              <button
                type="button"
                className="btn btn-outline"
                onClick={() => { handleOpenAdd("saml"); }}
                style={{ fontSize: "0.8rem", padding: "4px 10px" }}
              >
                + SAML 2.0
              </button>
            </div>
          </div>

          {loadingProviders ? (
            <div
              style={{ fontSize: "0.85rem", color: "var(--text-secondary)" }}
            >
              {t("settingsTabs.batch2.loadingProviders")}
            </div>
          ) : providers.length === 0 ? (
            <div
              style={{
                backgroundColor: "var(--bg-primary)",
                padding: "1.5rem",
                borderRadius: "6px",
                border: "1px dashed var(--border)",
                textAlign: "center",
                color: "var(--text-secondary)",
                fontSize: "0.9rem",
              }}
            >
              {t("settingsTabs.security.noIdpConfigured")}
            </div>
          ) : (
            <div
              style={{
                display: "flex",
                flexDirection: "column",
                gap: "0.75rem",
              }}
            >
              {providers.map((p) => (
                <div
                  key={p.id}
                  style={{
                    display: "flex",
                    alignItems: "center",
                    justifyContent: "space-between",
                    padding: "12px 16px",
                    backgroundColor: "var(--bg-primary)",
                    borderRadius: "6px",
                    border: "1px solid var(--border)",
                  }}
                >
                  <div
                    style={{
                      display: "flex",
                      alignItems: "center",
                      gap: "12px",
                    }}
                  >
                    <div
                      style={{
                        width: "10px",
                        height: "10px",
                        borderRadius: "50%",
                        backgroundColor: p.isEnabled ? "#10B981" : "#6B7280",
                      }}
                    />
                    <div>
                      <div
                        style={{
                          color: "var(--text-primary)",
                          fontWeight: 600,
                          fontSize: "0.95rem",
                        }}
                      >
                        {p.name}
                      </div>
                      <div
                        style={{
                          color: "var(--text-secondary)",
                          fontSize: "0.8rem",
                        }}
                      >
                        {t("settingsTabs.batch2.type")}:{" "}
                        {p.providerType === 0
                          ? t("settingsTabs.batch2.oidc")
                          : p.providerType === 1
                            ? t("settingsTabs.batch2.saml20")
                            : p.providerType === 2
                              ? t("settingsTabs.batch2.social")
                              : t("settingsTabs.batch2.forwardAuth")}{" "}
                        | ID: {p.providerId}{" "}
                        {p.issuerUrl ? `| ${p.issuerUrl}` : ""}
                      </div>
                    </div>
                  </div>
                  <div style={{ display: "flex", gap: "0.5rem" }}>
                    <button
                      type="button"
                      className="btn btn-outline"
                      onClick={() => { handleOpenEdit(p); }}
                      style={{ fontSize: "0.8rem", padding: "4px 10px" }}
                    >
                      ✏️ {t("settingsTabs.batch2.edit")}
                    </button>
                    <button
                      type="button"
                      className="btn btn-danger"
                      onClick={() => { void handleDeleteProvider(p.id); }}
                      style={{ fontSize: "0.8rem", padding: "4px 10px" }}
                    >
                      🗑️ {t("settingsTabs.batch2.delete")}
                    </button>
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      </SectionCard>

      <SectionCard
        title={t("settingsTabs.batch2.restApiKeySecurity")}
        description={t(
          "settingsTabs.batch2.masterApiAuthenticationTokenRequired",
        )}
      >
        <div style={{ display: "flex", flexDirection: "column", gap: "1rem" }}>
          <div
            style={{ display: "flex", gap: "0.5rem", alignItems: "flex-end" }}
          >
            <div style={{ flex: 1 }}>
              <TextInput
                label={t("settingsTabs.batch2.apiKey")}
                type={showApiKey ? "text" : "password"}
                value={
                  showApiKey
                    ? revealedApiKey ||
                      (form.apiKey.includes("*") ? "" : form.apiKey)
                    : revealedApiKey || form.apiKey
                }
                onChange={(v) => {
                  setRevealedApiKey(null);
                  update("apiKey", v);
                }}
                hint={t("settingsTabs.batch2.passThisKeyInXApiKeyHttpHeader")}
                rightElement={
                  <button
                    type="button"
                    className="btn btn-outline"
                    onClick={(...args: Parameters<typeof handleToggleShowApiKey>) => { void handleToggleShowApiKey(...args); }}
                    style={{
                      whiteSpace: "nowrap",
                      height: "36px",
                      padding: "0 0.75rem",
                    }}
                    title={
                      showApiKey
                        ? t("settingsTabs.batch2.hideApiKey")
                        : t("settingsTabs.batch2.showUnmaskedApiKey")
                    }
                    aria-label={
                      showApiKey
                        ? t("settingsTabs.batch2.hideApiKey")
                        : t("settingsTabs.batch2.showUnmaskedApiKey")
                    }
                    disabled={loadingApiKey}
                  >
                    {loadingApiKey ? "..." : showApiKey ? "🙈 Hide" : "👁️ Show"}
                  </button>
                }
              />
            </div>
            <button
              type="button"
              className="btn btn-outline"
              onClick={(...args: Parameters<typeof handleCopyApiKey>) => { void handleCopyApiKey(...args); }}
              style={{ marginBottom: "0.25rem", whiteSpace: "nowrap" }}
            >
              {copied
                ? t("settingsTabs.batch2.copied")
                : t("settingsTabs.batch2.copy")}
            </button>
            <button
              type="button"
              className="btn btn-outline"
              onClick={generateApiKey}
              style={{ marginBottom: "0.25rem", whiteSpace: "nowrap" }}
            >
              🔄 {t("settingsTabs.batch2.regenerate")}
            </button>
            <button
              type="button"
              className="btn btn-primary"
              onClick={() => { void navigate("/system/api"); }}
              style={{ marginBottom: "0.25rem", whiteSpace: "nowrap" }}
            >
              📖 {t("settingsTabs.batch2.apiDocs")}
            </button>
          </div>
        </div>
      </SectionCard>

      {/* Card 5: Peer IP Blocklist */}
      <SectionCard
        title="Peer IP Blocklist"
        description="Block incoming and outgoing BitTorrent peer connections from known hostile IP ranges, monitoring agencies, and corrupt peers"
      >
        <div
          style={{ display: "flex", flexDirection: "column", gap: "1.25rem" }}
        >
          {/* Live Status Summary Banner */}
          <div
            style={{
              display: "flex",
              flexWrap: "wrap",
              alignItems: "center",
              justifyContent: "space-between",
              gap: "0.75rem",
              padding: "0.75rem 1rem",
              backgroundColor: "var(--bg-primary)",
              borderRadius: "6px",
              border: "1px solid var(--border)",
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
              <span
                style={{
                  display: "inline-flex",
                  alignItems: "center",
                  padding: "3px 8px",
                  borderRadius: "12px",
                  fontSize: "0.75rem",
                  fontWeight: 600,
                  backgroundColor: blocklistForm.enabled
                    ? "rgba(16, 185, 129, 0.15)"
                    : "rgba(107, 114, 128, 0.15)",
                  color: blocklistForm.enabled
                    ? "var(--success, #10B981)"
                    : "var(--text-muted, #9CA3AF)",
                  border: `1px solid ${blocklistForm.enabled ? "rgba(16, 185, 129, 0.3)" : "rgba(107, 114, 128, 0.3)"}`,
                }}
              >
                {blocklistForm.enabled ? "● Enforced" : "○ Disabled"}
              </span>

              <span
                style={{
                  fontSize: "0.85rem",
                  color: "var(--text-primary)",
                  fontWeight: 500,
                }}
              >
                {blocklistData
                  ? `${blocklistData.totalRuleCount.toLocaleString()} rules active (${blocklistData.ipv4RuleCount.toLocaleString()} IPv4 / ${blocklistData.ipv6RuleCount.toLocaleString()} IPv6)`
                  : "0 rules active"}
              </span>

              <span style={{ fontSize: "0.8rem", color: "var(--text-muted)" }}>
                | Last updated:{" "}
                {blocklistData?.lastUpdatedUtc
                  ? new Date(blocklistData.lastUpdatedUtc).toLocaleString()
                  : "Never"}
              </span>

              {blocklistData?.lastSyncStatus && (
                <span
                  style={{
                    fontSize: "0.75rem",
                    padding: "2px 6px",
                    borderRadius: "4px",
                    backgroundColor:
                      blocklistData.lastSyncStatus === "Success" ||
                      blocklistData.lastSyncStatus.includes("Not Modified")
                        ? "rgba(16, 185, 129, 0.1)"
                        : "rgba(239, 68, 68, 0.1)",
                    color:
                      blocklistData.lastSyncStatus === "Success" ||
                      blocklistData.lastSyncStatus.includes("Not Modified")
                        ? "var(--success, #10B981)"
                        : "var(--danger, #EF4444)",
                  }}
                >
                  Status: {blocklistData.lastSyncStatus}
                </span>
              )}
            </div>

            <button
              type="button"
              className="btn btn-outline"
              onClick={(...args: Parameters<typeof handleSyncBlocklist>) => { void handleSyncBlocklist(...args); }}
              disabled={syncBlocklistMutation.isPending}
              style={{
                fontSize: "0.8rem",
                padding: "4px 12px",
                whiteSpace: "nowrap",
              }}
            >
              {syncBlocklistMutation.isPending
                ? "⏳ Syncing..."
                : "🔄 Sync Now"}
            </button>
          </div>

          {/* Form Settings */}
          <Toggle
            label="Enable Peer Blocklist"
            checked={blocklistForm.enabled}
            onChange={(v) => { updateBlocklist("enabled", v); }}
            hint="Filter BitTorrent peer connections against the downloaded IP blocklist ruleset"
          />

          <TextInput
            label="Blocklist Feed URL"
            value={blocklistForm.url}
            onChange={(v) => { updateBlocklist("url", v); }}
            placeholder="https://example.com/blocklist.gz"
            hint="Supports gzip (.gz), zip (.zip), P2P plaintext, and DAT blocklists (e.g., Bluetack, I-Blocklist, PeerGuardian format)"
          />

          <Toggle
            label="Automatic Updates"
            checked={blocklistForm.autoUpdateEnabled}
            onChange={(v) => { updateBlocklist("autoUpdateEnabled", v); }}
            hint="Automatically refresh blocklist rules in the background using HTTP ETag and Last-Modified caching"
          />

          {blocklistForm.autoUpdateEnabled && (
            <div
              style={{
                display: "flex",
                gap: "1rem",
                alignItems: "flex-end",
                flexWrap: "wrap",
              }}
            >
              <div style={{ flex: 1, minWidth: "220px" }}>
                <SelectInput
                  label="Update Interval"
                  value={
                    customInterval
                      ? "custom"
                      : String(blocklistForm.autoUpdateIntervalDays)
                  }
                  options={[
                    { value: "1", label: "Daily (Every 24 hours)" },
                    { value: "3", label: "Every 3 days" },
                    { value: "7", label: "Weekly (Every 7 days)" },
                    { value: "14", label: "Bi-weekly (Every 14 days)" },
                    { value: "30", label: "Monthly (Every 30 days)" },
                    { value: "custom", label: "Custom interval..." },
                  ]}
                  onChange={(v) => {
                    if (v === "custom") {
                      setCustomInterval(true);
                    } else {
                      setCustomInterval(false);
                      const days = Number(v);
                      setBlocklistForm((prev) => ({
                        ...prev,
                        autoUpdateIntervalDays: days,
                        autoUpdateIntervalHours: days * 24,
                      }));
                      setBlocklistDirty(true);
                    }
                  }}
                  hint="Frequency at which upstream blocklist changes are checked"
                />
              </div>

              {customInterval && (
                <div style={{ width: "160px" }}>
                  <NumberInput
                    label="Days"
                    value={blocklistForm.autoUpdateIntervalDays}
                    min={1}
                    max={365}
                    onChange={(v) => {
                      setBlocklistForm((prev) => ({
                        ...prev,
                        autoUpdateIntervalDays: v,
                        autoUpdateIntervalHours: v * 24,
                      }));
                      setBlocklistDirty(true);
                    }}
                    suffix="days"
                  />
                </div>
              )}
            </div>
          )}

          {/* Save blocklist settings bar if dirty */}
          <div
            style={{
              display: "flex",
              justifyContent: "flex-end",
              gap: "0.5rem",
            }}
          >
            <button
              type="button"
              className={`btn ${blocklistDirty ? "btn-primary" : "btn-outline"}`}
              onClick={(...args: Parameters<typeof handleSaveBlocklist>) => { void handleSaveBlocklist(...args); }}
              disabled={!blocklistDirty || updateBlocklistMutation.isPending}
              style={{ fontSize: "0.85rem", padding: "6px 14px" }}
            >
              {updateBlocklistMutation.isPending
                ? "Saving..."
                : blocklistDirty
                  ? "💾 Save Blocklist Settings"
                  : "✓ Settings Saved"}
            </button>
          </div>

          {/* Collapsible IP Diagnostics Utility */}
          <div
            style={{
              marginTop: "0.5rem",
              borderTop: "1px solid var(--border)",
              paddingTop: "1rem",
            }}
          >
            <button
              type="button"
              onClick={() => { setDiagnosticsOpen((prev) => !prev); }}
              style={{
                background: "none",
                border: "none",
                color: "var(--text-primary)",
                cursor: "pointer",
                padding: 0,
                display: "flex",
                alignItems: "center",
                gap: "6px",
                fontSize: "0.9rem",
                fontWeight: 600,
              }}
            >
              <span>{diagnosticsOpen ? "▼" : "▶"}</span>
              <span>🔍 Test IP Diagnostics Utility</span>
            </button>

            {diagnosticsOpen && (
              <div
                style={{
                  marginTop: "0.75rem",
                  padding: "1rem",
                  backgroundColor: "var(--bg-primary)",
                  borderRadius: "6px",
                  border: "1px solid var(--border)",
                  display: "flex",
                  flexDirection: "column",
                  gap: "0.75rem",
                }}
              >
                <div
                  style={{
                    fontSize: "0.85rem",
                    color: "var(--text-secondary)",
                  }}
                >
                  Verify whether a specific IPv4 or IPv6 peer address is blocked
                  by the active ruleset:
                </div>
                <div
                  style={{
                    display: "flex",
                    gap: "0.5rem",
                    alignItems: "flex-end",
                  }}
                >
                  <div style={{ flex: 1 }}>
                    <TextInput
                      label="Peer IP Address"
                      value={testIpInput}
                      onChange={(v) => {
                        setTestIpInput(v);
                        setIpTestResult(null);
                      }}
                      placeholder="e.g. 198.51.100.1 or 2001:db8::1"
                    />
                  </div>
                  <button
                    type="button"
                    className="btn btn-primary"
                    onClick={(...args: Parameters<typeof handleCheckIp>) => { void handleCheckIp(...args); }}
                    disabled={testingIp || !testIpInput.trim()}
                    style={{
                      marginBottom: "0.25rem",
                      whiteSpace: "nowrap",
                      height: "36px",
                    }}
                  >
                    {testingIp ? "Checking..." : "Check IP"}
                  </button>
                </div>

                {ipTestResult && (
                  <div
                    style={{
                      padding: "10px 14px",
                      borderRadius: "6px",
                      fontSize: "13px",
                      backgroundColor: ipTestResult.isBlocked
                        ? "rgba(239, 68, 68, 0.12)"
                        : "rgba(16, 185, 129, 0.12)",
                      border: `1px solid ${
                        ipTestResult.isBlocked
                          ? "rgba(239, 68, 68, 0.3)"
                          : "rgba(16, 185, 129, 0.3)"
                      }`,
                      color: ipTestResult.isBlocked
                        ? "var(--danger, #EF4444)"
                        : "var(--success, #10B981)",
                    }}
                  >
                    <div
                      style={{
                        fontWeight: 600,
                        display: "flex",
                        alignItems: "center",
                        gap: "6px",
                      }}
                    >
                      <span>
                        {ipTestResult.isBlocked ? "🚫 BLOCKED" : "✓ ALLOWED"}
                      </span>
                      <span>—</span>
                      <span>
                        {ipTestResult.isBlocked
                          ? "Peer connection will be dropped."
                          : "Peer is allowed to connect."}
                      </span>
                    </div>
                    {ipTestResult.rule && (
                      <div
                        style={{
                          marginTop: "4px",
                          fontSize: "0.8rem",
                          fontFamily: "monospace",
                          color: "var(--text-secondary)",
                        }}
                      >
                        Matched Rule: {ipTestResult.rule}
                      </div>
                    )}
                  </div>
                )}
              </div>
            )}
          </div>
        </div>
      </SectionCard>

      {/* Provider Edit Modal */}
      {editingProvider && (
        <div
          style={{
            position: "fixed",
            inset: 0,
            backgroundColor: "rgba(0, 0, 0, 0.75)",
            display: "flex",
            alignItems: "center",
            justifyContent: "center",
            zIndex: 1000,
            padding: "20px",
          }}
        >
          <div
            style={{
              width: "100%",
              maxWidth: "600px",
              maxHeight: "90vh",
              overflowY: "auto",
              backgroundColor: "#171B35",
              border: "1px solid var(--border)",
              borderRadius: "12px",
              padding: "28px 24px",
              boxShadow: "0 20px 40px rgba(0, 0, 0, 0.5)",
            }}
          >
            <h2
              style={{
                color: "#F8F4ED",
                fontSize: "1.25rem",
                fontWeight: 700,
                margin: "0 0 16px 0",
              }}
            >
              {isNewProvider
                ? t("settingsTabs.batch2.addIdentityProvider")
                : t("settingsTabs.security.editProviderTitle", {
                    name: editingProvider.name,
                  })}
            </h2>

            <div
              style={{ display: "flex", flexDirection: "column", gap: "14px" }}
            >
              <Toggle
                label={t("settingsTabs.batch2.enableProvider")}
                checked={editingProvider.isEnabled ?? true}
                onChange={(v) => { setEditingProvider((prev) => ({ ...prev, isEnabled: v })); }
                }
                hint={t(
                  "settingsTabs.batch2.allowUsersToLogInWithThisProvider",
                )}
              />

              <TextInput
                label={t("settingsTabs.batch2.providerName")}
                value={editingProvider.name || ""}
                onChange={(v) => { setEditingProvider((prev) => ({ ...prev, name: v })); }
                }
                hint={t("settingsTabs.batch2.displayNameExample")}
              />

              <TextInput
                label={t("settingsTabs.batch2.providerIdentifier")}
                value={editingProvider.providerId || ""}
                onChange={(v) => { setEditingProvider((prev) => ({ ...prev, providerId: v })); }
                }
                hint={t("settingsTabs.batch2.uniqueUrlSafeIdentifier")}
              />

              <SelectInput
                label={t("settingsTabs.batch2.providerType")}
                value={String(editingProvider.providerType ?? 0)}
                options={[
                  {
                    value: "0",
                    label: t("settingsTabs.batch2.openIdConnectOidc"),
                  },
                  {
                    value: "1",
                    label: t("settingsTabs.batch2.enterpriseSaml20"),
                  },
                  { value: "2", label: t("settingsTabs.batch2.socialOauth20") },
                  {
                    value: "3",
                    label: t("settingsTabs.batch2.forwardAuthReverseProxy"),
                  },
                ]}
                onChange={(v) => { setEditingProvider((prev) => ({
                    ...prev,
                    providerType: Number(v) as IdentityProviderType,
                  })); }
                }
              />

              <TextInput
                label={t("settingsTabs.batch2.issuerUrlAuthority")}
                value={editingProvider.issuerUrl || ""}
                onChange={(v) => { setEditingProvider((prev) => ({ ...prev, issuerUrl: v })); }
                }
                hint={
                  editingProvider.providerType === 1
                    ? "Identity Provider Single Sign-On Service URL (e.g. https://idp.example.com/sso/saml)"
                    : t("settingsTabs.batch2.baseUrlOfIdp")
                }
              />

              {editingProvider.providerType !== 1 && (
                <>
                  <TextInput
                    label={t("settingsTabs.batch2.clientId")}
                    value={editingProvider.clientId || ""}
                    onChange={(v) => { setEditingProvider((prev) => ({ ...prev, clientId: v })); }
                    }
                  />

                  <TextInput
                    label={t("settingsTabs.batch2.clientSecret")}
                    type={showSecret ? "text" : "password"}
                    value={editingProvider.clientSecret || ""}
                    onChange={(v) => { setEditingProvider((prev) => ({
                        ...prev,
                        clientSecret: v,
                      })); }
                    }
                    hint={t(
                      "settingsTabs.batch2.leaveBlankOrMaskedToKeepCurrentSecret",
                    )}
                    rightElement={
                      <button
                        type="button"
                        className="btn btn-outline"
                        onClick={() => { setShowSecret((prev) => !prev); }}
                        style={{
                          whiteSpace: "nowrap",
                          height: "36px",
                          padding: "0 0.75rem",
                        }}
                        title={
                          showSecret
                            ? t("settingsTabs.security.hideClientSecret")
                            : t("settingsTabs.security.showClientSecret")
                        }
                        aria-label={
                          showSecret
                            ? t("settingsTabs.security.hideClientSecret")
                            : t("settingsTabs.security.showClientSecret")
                        }
                      >
                        {showSecret
                          ? `🙈 ${t("settingsTabs.batch2.hide")}`
                          : `👁️ ${t("settingsTabs.batch2.show")}`}
                      </button>
                    }
                  />

                  <TextInput
                    label={t("settings.oAuthScopes")}
                    value={editingProvider.scopes || "openid profile email"}
                    onChange={(v) => { setEditingProvider((prev) => ({ ...prev, scopes: v })); }
                    }
                    hint={t("settingsTabs.security.oauthScopesHint")}
                  />
                </>
              )}

              {editingProvider.providerType === 1 && (
                <>
                  <TextInput
                    label="X.509 Public Signing Certificate (PEM / Base64)"
                    value={editingProvider.certificate || ""}
                    onChange={(v) => { setEditingProvider((prev) => ({
                        ...prev,
                        certificate: v,
                      })); }
                    }
                    hint="IdP public certificate used to verify SAML response digital signatures"
                  />

                  <TextInput
                    label={t("settings.idPMetadataURLXMLEndpoin")}
                    value={editingProvider.metadataUrl || ""}
                    onChange={(v) => { setEditingProvider((prev) => ({
                        ...prev,
                        metadataUrl: v,
                      })); }
                    }
                    hint={t("settingsTabs.security.metadataUrlHint")}
                  />
                </>
              )}

              <TextInput
                label={t("settings.roleMappingRulesJSON")}
                value={editingProvider.roleMappingRules || ""}
                onChange={(v) => { setEditingProvider((prev) => ({
                    ...prev,
                    roleMappingRules: v,
                  })); }
                }
                hint={t("settingsTabs.security.roleMappingRulesHint")}
              />

              <TextInput
                label={t("settings.buttonText")}
                value={editingProvider.buttonText || ""}
                onChange={(v) => { setEditingProvider((prev) => ({ ...prev, buttonText: v })); }
                }
                hint={t("settingsTabs.security.buttonTextHint")}
              />

              {/* Test Result Message */}
              {testResult && (
                <div
                  style={{
                    padding: "10px 14px",
                    borderRadius: "6px",
                    fontSize: "13px",
                    backgroundColor: testResult.success
                      ? "rgba(16, 185, 129, 0.15)"
                      : "rgba(239, 68, 68, 0.15)",
                    border: `1px solid ${testResult.success ? "rgba(16, 185, 129, 0.3)" : "rgba(239, 68, 68, 0.3)"}`,
                    color: testResult.success ? "#6EE7B7" : "#FCA5A5",
                  }}
                >
                  {testResult.success ? "✓ " : "✕ "} {testResult.message}
                </div>
              )}
            </div>

            <div
              style={{
                display: "flex",
                justifyContent: "space-between",
                alignItems: "center",
                marginTop: "24px",
              }}
            >
              <button
                type="button"
                className="btn btn-outline"
                onClick={(...args: Parameters<typeof handleTestConnection>) => { void handleTestConnection(...args); }}
                disabled={testing}
                style={{ fontSize: "0.85rem" }}
              >
                {testing
                  ? t("settingsTabs.notifications.testing")
                  : t("settingsTabs.security.testConnection")}
              </button>
              <div style={{ display: "flex", gap: "8px" }}>
                <button
                  type="button"
                  className="btn btn-outline"
                  onClick={() => {
                    setEditingProvider(null);
                    setShowSecret(false);
                  }}
                >
                  {t("settingsTabs.categories.modal.cancel")}
                </button>
                <button
                  type="button"
                  className="btn btn-primary"
                  onClick={(...args: Parameters<typeof handleSaveProvider>) => { void handleSaveProvider(...args); }}
                >
                  {t("settingsTabs.security.saveProvider")}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

export default SecuritySettingsTab;
