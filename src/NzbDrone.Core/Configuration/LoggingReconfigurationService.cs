// Copyright (c) FeedItOut. All rights reserved.

using NLog;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Configuration;

public class LoggingReconfigurationService :
    IHandle<ApplicationStartedEvent>,
    IHandle<ConfigSavedEvent>,
    IHandle<ConfigFileSavedEvent>
{
    private readonly IConfigService _configService;
    private readonly Logger _logger;

    public LoggingReconfigurationService(IConfigService configService)
    {
        _configService = configService;
        _logger = LogManager.GetCurrentClassLogger();
    }

    public void Handle(ApplicationStartedEvent message) => ApplyLoggingConfiguration();

    public void Handle(ConfigSavedEvent message) => ApplyLoggingConfiguration();

    public void Handle(ConfigFileSavedEvent message) => ApplyLoggingConfiguration();

    private void ApplyLoggingConfiguration()
    {
        var level = _configService.FileLogLevel;
        if (string.IsNullOrWhiteSpace(level))
        {
            level = "Info";
        }

        var fileLevel = _configService.LogToFile ? level : "Off";
        NzbDroneLogger.Reconfigure(level, fileLevel);
        _logger.Debug("Logging reconfigured: level={0}, fileLevel={1}", level, fileLevel);
    }
}
