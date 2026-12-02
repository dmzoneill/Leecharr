// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Leecharr.Http;
using Leecharr.Http.Security;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Ai;
using NzbDrone.Core.BitTorrent.Tracker;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Security;
using NzbDrone.SignalR;

namespace Leecharr.Api.V1.Config;

[V1ApiController("config/general")]
public class GeneralConfigController : ConfigController<GeneralConfigResource>
{
    private readonly IConfigFileProvider configFileProvider;
    private readonly ICertificateManager certificateManager;

    public GeneralConfigController(
        IConfigService configService,
        IConfigFileProvider configFileProvider,
        ICertificateManager certificateManager)
        : base(configService)
    {
        this.configFileProvider = configFileProvider;
        this.certificateManager = certificateManager;

        this.SharedValidator.RuleFor(c => c.WatchFolderScanIntervalSeconds)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.Port)
            .InclusiveBetween(1, 65535);

        this.SharedValidator.RuleFor(c => c.SslPort)
            .InclusiveBetween(1, 65535);

        this.SharedValidator.RuleFor(c => c.SslPort)
            .NotEqual(c => c.Port)
            .When(c => c.EnableSsl)
            .WithMessage("SSL Port cannot be the same as HTTP Port.");
    }

    public override async Task<ActionResult<GeneralConfigResource>> SaveConfig([FromBody] GeneralConfigResource resource)
    {
        if (resource == null)
        {
            return this.BadRequest("Request body cannot be empty.");
        }

        var previousApiKey = this.configFileProvider.ApiKey;
        var previousAuthEnabled = this.configFileProvider.AuthenticationEnabled;
        var previousAuthRequired = this.configFileProvider.AuthenticationRequired;

        if (resource.ApiKey != null &&
            GeneralConfigResourceMapper.IsMaskedApiKey(resource.ApiKey, this.configFileProvider.ApiKey))
        {
            resource.ApiKey = this.configFileProvider.ApiKey;
        }

        if (resource.SslCertPassword != null &&
            resource.SslCertPassword == GeneralConfigResourceMapper.MaskedSslCertSecretPlaceholder)
        {
            resource.SslCertPassword = this.configFileProvider.SslCertPassword;
        }

        if (resource.UrlBase != null)
        {
            var sanitizedUrlBase = resource.UrlBase.Trim().TrimEnd('/');
            if (!string.IsNullOrEmpty(sanitizedUrlBase) && !sanitizedUrlBase.StartsWith('/'))
            {
                sanitizedUrlBase = "/" + sanitizedUrlBase;
            }

            resource.UrlBase = sanitizedUrlBase;
        }

        if (resource.Branch != null)
        {
            resource.Branch = resource.Branch.Trim();
        }

        if (string.IsNullOrWhiteSpace(resource.Branch))
        {
            resource.Branch = "main";
        }

        var validationResult = this.SharedValidator.Validate(resource);
        if (!validationResult.IsValid)
        {
            return this.BadRequest(validationResult.Errors);
        }

        var fileUpdates = new Dictionary<string, object>
        {
            ["Port"] = resource.Port,
            ["BindAddress"] = resource.BindAddress,
            ["UrlBase"] = resource.UrlBase,
            ["Branch"] = resource.Branch,
            ["AuthenticationEnabled"] = resource.AuthenticationEnabled,
            ["AuthenticationRequired"] = resource.AuthenticationRequired,
            ["ApiKey"] = resource.ApiKey,
            ["EnableSsl"] = resource.EnableSsl,
            ["SslPort"] = resource.SslPort,
            ["SslCertPath"] = resource.SslCertPath ?? string.Empty,
            ["SslKeyPath"] = resource.SslKeyPath ?? string.Empty,
            ["SslCertPassword"] = resource.SslCertPassword ?? string.Empty,
            ["RedirectHttpToHttps"] = resource.RedirectHttpToHttps,
            ["TerminalAccessEnabled"] = resource.TerminalAccessEnabled,
            ["AllowPrivateNetworkRequests"] = resource.AllowPrivateNetworkRequests,
            ["AllowedSsrfHostnames"] = resource.AllowedSsrfHostnames ?? string.Empty,
            ["AllowedSsrfSubnets"] = resource.AllowedSsrfSubnets ?? string.Empty,
            ["AllowedCorsOrigins"] = resource.AllowedCorsOrigins ?? string.Empty,
        };

        this.configFileProvider.SaveConfigDictionary(fileUpdates);

        var saveResult = await base.SaveConfig(resource);
        if (saveResult.Result is BadRequestObjectResult ||
            (saveResult.Result is ObjectResult errorResult && errorResult.StatusCode is >= 400))
        {
            return saveResult;
        }

        if (!string.Equals(previousApiKey, resource.ApiKey, StringComparison.Ordinal) ||
            previousAuthEnabled != resource.AuthenticationEnabled ||
            previousAuthRequired != resource.AuthenticationRequired)
        {
            RpcSessionStore.InvalidateAllSessions();
            MessageHub.DisconnectAllConnections();
        }

        return saveResult;
    }

    [HttpGet("api-key")]
    [Produces("application/json")]
    public ActionResult<ApiKeyResource> GetApiKey()
    {
        var user = this.HttpContext?.User;
        if (user != null && user.Identity != null && user.Identity.IsAuthenticated)
        {
            if (!user.IsInRole("Admin") && !user.HasClaim(global::System.Security.Claims.ClaimTypes.Role, "Admin"))
            {
                return this.Forbid();
            }
        }

        return this.Ok(new ApiKeyResource { ApiKey = this.configFileProvider.ApiKey ?? string.Empty });
    }

    [HttpPost("test-ssl")]
    public async Task<ActionResult<SslCertificateValidationResult>> TestSsl([FromBody] SslTestRequest request)
    {
        if (request == null)
        {
            return this.BadRequest();
        }

        var password = request.SslCertPassword;
        if (password != null &&
            password == GeneralConfigResourceMapper.MaskedSslCertSecretPlaceholder)
        {
            password = this.configFileProvider.SslCertPassword;
        }

        var result = await this.certificateManager.ValidateCertificateAsync(
            request.SslCertPath,
            request.SslKeyPath,
            password,
            request.BindAddress,
            request.SslPort,
            testTlsHandshake: true);

        return this.Ok(result);
    }

    protected override GeneralConfigResource ToResource(IConfigService model)
    {
        return GeneralConfigResourceMapper.ToResource(model, this.configFileProvider);
    }
}

[V1ApiController("config/seeding")]
public class SeedingConfigController : ConfigController<SeedingConfigResource>
{
    public SeedingConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.MaxUploadSpeedKbps)
            .GreaterThanOrEqualTo(0);

        this.SharedValidator.RuleFor(c => c.MaxDownloadSpeedKbps)
            .GreaterThanOrEqualTo(0);

        this.SharedValidator.RuleFor(c => c.AltUploadSpeedKbps)
            .GreaterThanOrEqualTo(-1);

        this.SharedValidator.RuleFor(c => c.AltDownloadSpeedKbps)
            .GreaterThanOrEqualTo(-1);

        this.SharedValidator.RuleFor(c => c.GlobalSeedRatioLimit)
            .GreaterThanOrEqualTo(0);

        this.SharedValidator.RuleFor(c => c.UploadDistributionSpreadPercentage)
            .InclusiveBetween(0, 100);

        this.SharedValidator.RuleFor(c => c.DownloadDistributionSpreadPercentage)
            .InclusiveBetween(0, 100);
    }

    protected override SeedingConfigResource ToResource(IConfigService model)
    {
        return SeedingConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/network")]
public class NetworkConfigController : ConfigController<NetworkConfigResource>
{
    public NetworkConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.ListeningPort)
            .InclusiveBetween(1, 65535);

        this.SharedValidator.RuleFor(c => c.MaxGlobalConnections)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.MaxPerTorrentConnections)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.MaxUploadSlots)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.ProxyPort)
            .InclusiveBetween(1, 65535);
    }

    public override async Task<ActionResult<NetworkConfigResource>> SaveConfig([FromBody] NetworkConfigResource resource)
    {
        if (resource == null)
        {
            return this.BadRequest("Request body cannot be empty.");
        }

        if (resource.ProxyPassword == "********")
        {
            resource.ProxyPassword = this.configService.ProxyPassword;
        }

        var iface = BindInterfaceConfigHelper.GetEffectiveBindInterface(
            resource.BindInterface,
            resource.NetworkInterfaceBinding);
        resource.BindInterface = iface;
        resource.NetworkInterfaceBinding = iface;

        return await base.SaveConfig(resource);
    }

    protected override NetworkConfigResource ToResource(IConfigService model)
    {
        return NetworkConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/bittorrent")]
public class BitTorrentConfigController : ConfigController<BitTorrentConfigResource>
{
    public BitTorrentConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.AnnounceIntervalSeconds)
            .GreaterThanOrEqualTo(60);

        this.SharedValidator.RuleFor(c => c.MinAnnounceIntervalSeconds)
            .GreaterThanOrEqualTo(30);

        this.SharedValidator.RuleFor(c => c.ScrapeIntervalSeconds)
            .GreaterThanOrEqualTo(60);

        this.SharedValidator.RuleFor(c => c.QueueOrderMode)
            .Must(v => string.IsNullOrWhiteSpace(v)
                || v.Equals("Automatic", StringComparison.OrdinalIgnoreCase)
                || v.Equals("Manual", StringComparison.OrdinalIgnoreCase))
            .WithMessage("QueueOrderMode must be Automatic or Manual.");
    }

    public override async Task<ActionResult<BitTorrentConfigResource>> SaveConfig([FromBody] BitTorrentConfigResource resource)
    {
        if (resource == null)
        {
            return this.BadRequest("Request body cannot be empty.");
        }

        return await base.SaveConfig(resource);
    }

    protected override BitTorrentConfigResource ToResource(IConfigService model)
    {
        return BitTorrentConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/peerprotocol")]
public class PeerProtocolConfigController : ConfigController<PeerProtocolConfigResource>
{
    public PeerProtocolConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.HandshakeTimeoutSeconds)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.MessageReadTimeoutSeconds)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.KeepAliveIntervalSeconds)
            .GreaterThanOrEqualTo(30);

        this.SharedValidator.RuleFor(c => c.PeerRequestCount)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.SeederUploadActivityProbability)
            .InclusiveBetween(0.0, 1.0);

        this.SharedValidator.RuleFor(c => c.PeerIdleChance)
            .InclusiveBetween(0.0, 1.0);

        this.SharedValidator.RuleFor(c => c.PeerDropoutProbability)
            .InclusiveBetween(0.0, 1.0);

        this.SharedValidator.RuleFor(c => c.ConnectionRotationPercentage)
            .InclusiveBetween(0.0, 1.0);
    }

    protected override PeerProtocolConfigResource ToResource(IConfigService model)
    {
        return PeerProtocolConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/protocols")]
public class ProtocolsConfigController : ConfigController<ProtocolsConfigResource>
{
    public ProtocolsConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.TransportConnectionTimeoutSeconds)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.PexInterval)
            .GreaterThanOrEqualTo(10);

        this.SharedValidator.RuleFor(c => c.PexMaxPeersPerMessage)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.FailoverMaxConsecutiveFailures)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.DhtBucketSize)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.DhtMaxQueriesPerSecond)
            .GreaterThanOrEqualTo(1);
    }

    protected override ProtocolsConfigResource ToResource(IConfigService model)
    {
        return ProtocolsConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/simulation")]
public class SimulationConfigController : ConfigController<SimulationConfigResource>
{
    public SimulationConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.BehaviorVariation)
            .InclusiveBetween(0.0, 1.0);

        this.SharedValidator.RuleFor(c => c.SwitchClientProbability)
            .InclusiveBetween(0.0, 1.0);

        this.SharedValidator.RuleFor(c => c.SwarmAdaptationRate)
            .InclusiveBetween(0.0, 1.0);

        this.SharedValidator.RuleFor(c => c.SwarmPeerAnalysisDepth)
            .GreaterThanOrEqualTo(1);
    }

    protected override SimulationConfigResource ToResource(IConfigService model)
    {
        return SimulationConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/trackerserver")]
public class TrackerServerConfigController : ConfigController<TrackerServerConfigResource>
{
    private readonly IUdpTrackerService udpTrackerService;
    private readonly IHttpTrackerService httpTrackerService;

    public TrackerServerConfigController(
        IConfigService configService,
        IUdpTrackerService udpTrackerService = null,
        IHttpTrackerService httpTrackerService = null)
        : base(configService)
    {
        this.udpTrackerService = udpTrackerService;
        this.httpTrackerService = httpTrackerService;

        this.SharedValidator.RuleFor(c => c.TrackerHttpPort)
            .InclusiveBetween(1, 65535);

        this.SharedValidator.RuleFor(c => c.TrackerUdpPort)
            .InclusiveBetween(1, 65535);

        this.SharedValidator.RuleFor(c => c.TrackerAnnounceInterval)
            .GreaterThanOrEqualTo(60);

        this.SharedValidator.RuleFor(c => c.TrackerMaxPeersPerAnnounce)
            .GreaterThanOrEqualTo(1);

        this.SharedValidator.RuleFor(c => c.TrackerRateLimitPerMinute)
            .GreaterThanOrEqualTo(1);
    }

    public override async Task<ActionResult<TrackerServerConfigResource>> SaveConfig([FromBody] TrackerServerConfigResource resource)
    {
        if (resource == null)
        {
            return this.BadRequest("Request body cannot be empty.");
        }

        var result = await base.SaveConfig(resource);

        if (result.Result is AcceptedResult)
        {
            if (this.udpTrackerService != null)
            {
                if (resource.TrackerServerEnabled && resource.TrackerUdpEnabled)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await this.udpTrackerService.RestartAsync();
                        }
                        catch (Exception ex)
                        {
                            this.logger.Error(ex, "Failed to restart UDP tracker service");
                        }
                    }, CancellationToken.None);
                }
                else
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await this.udpTrackerService.StopAsync();
                        }
                        catch (Exception ex)
                        {
                            this.logger.Error(ex, "Failed to stop UDP tracker service");
                        }
                    }, CancellationToken.None);
                }
            }

            if (this.httpTrackerService != null)
            {
                if (resource.TrackerServerEnabled && resource.TrackerHttpEnabled)
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await this.httpTrackerService.RestartAsync();
                        }
                        catch (Exception ex)
                        {
                            this.logger.Error(ex, "Failed to restart HTTP tracker service");
                        }
                    }, CancellationToken.None);
                }
                else
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await this.httpTrackerService.StopAsync();
                        }
                        catch (Exception ex)
                        {
                            this.logger.Error(ex, "Failed to stop HTTP tracker service");
                        }
                    }, CancellationToken.None);
                }
            }
        }

        return result;
    }

    protected override TrackerServerConfigResource ToResource(IConfigService model)
    {
        return TrackerServerConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/scheduler")]
public class SchedulerConfigController : ConfigController<SchedulerConfigResource>
{
    public SchedulerConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.SchedulerStartHour)
            .InclusiveBetween(0, 23);

        this.SharedValidator.RuleFor(c => c.SchedulerStartMinute)
            .InclusiveBetween(0, 59);

        this.SharedValidator.RuleFor(c => c.SchedulerEndHour)
            .InclusiveBetween(0, 23);

        this.SharedValidator.RuleFor(c => c.SchedulerEndMinute)
            .InclusiveBetween(0, 59);
    }

    protected override SchedulerConfigResource ToResource(IConfigService model)
    {
        return SchedulerConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/advanced")]
public class AdvancedConfigController : ConfigController<AdvancedConfigResource>
{
    public AdvancedConfigController(IConfigService configService)
        : base(configService)
    {
        this.SharedValidator.RuleFor(c => c.UiRefreshRateSec)
            .GreaterThanOrEqualTo(1);
    }

    protected override AdvancedConfigResource ToResource(IConfigService model)
    {
        return AdvancedConfigResourceMapper.ToResource(model);
    }
}

[V1ApiController("config/ai")]
public class AiConfigController : ConfigController<AiConfigResource>
{
    private readonly IAiManager aiManager;

    public AiConfigController(IConfigService configService, IAiManager aiManager = null)
        : base(configService)
    {
        this.aiManager = aiManager;
    }

    public override async Task<ActionResult<AiConfigResource>> SaveConfig([FromBody] AiConfigResource resource)
    {
        if (resource == null)
        {
            return this.BadRequest("Request body cannot be empty.");
        }

        var currentResource = this.ToResource(this.configService);

        if (!string.IsNullOrEmpty(resource.GeminiApiKey) &&
            (resource.GeminiApiKey == currentResource.GeminiApiKey || resource.GeminiApiKey == "********"))
        {
            resource.GeminiApiKey = this.configService.GeminiApiKey;
        }

        if (this.SharedValidator != null)
        {
            var validation = this.SharedValidator.Validate(resource);
            if (!validation.IsValid)
            {
                return this.BadRequest(validation.Errors);
            }
        }

        var currentActiveProvider = this.aiManager?.ActiveProviderId ?? this.configService.ActiveAiProvider ?? "RuleHeuristic";
        var targetProvider = resource.ActiveAiProvider;

        var isSwitchingProvider = this.aiManager != null &&
                                    !string.IsNullOrWhiteSpace(targetProvider) &&
                                    !string.Equals(currentActiveProvider, targetProvider, StringComparison.OrdinalIgnoreCase);

        if (isSwitchingProvider)
        {
            // Persist credentials and non-provider settings first so target provider can use updated config during probe
            var previousProvider = currentActiveProvider;
            resource.ActiveAiProvider = previousProvider;
            await base.SaveConfig(resource);

            var switchSucceeded = await this.aiManager.SwitchProviderAsync(targetProvider);
            if (!switchSucceeded)
            {
                var probe = await this.aiManager.ProbeProviderAsync(targetProvider);
                var failureReason = !string.IsNullOrWhiteSpace(probe?.StatusMessage)
                    ? probe.StatusMessage
                    : $"Failed to switch AI provider to '{targetProvider}'.";

                return this.BadRequest(failureReason);
            }

            var response = this.ToResource(this.configService);
            response.Id = resource.Id > 0 ? resource.Id : 1;
            response.ActiveAiProvider = this.aiManager.ActiveProviderId;
            return this.Accepted(response);
        }

        return await base.SaveConfig(resource);
    }

    protected override AiConfigResource ToResource(IConfigService model)
    {
        return AiConfigResourceMapper.ToResource(model);
    }
}
