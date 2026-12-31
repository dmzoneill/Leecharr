// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaEnrichment;
using NzbDrone.Core.Torrents;

namespace NzbDrone.Core.Notifications;

public interface ICustomScriptService
{
    Task<bool> ExecuteScriptAsync(string scriptPath, Torrent torrent, string eventType, string arguments = null);

    Task<bool> ExecuteScriptAsync(string scriptPath, Torrent torrent, string eventType, IEnumerable<string> arguments, TimeSpan? timeout = null);

    Task<bool> ExecuteScriptAsync(string scriptPath, Torrent torrent, string eventType, string arguments, TimeSpan? timeout);
}

public class CustomScriptService : ICustomScriptService
{
    private readonly IMediaEnrichmentService mediaEnrichmentService;
    private readonly TimeSpan scriptTimeout;
    private readonly TimeSpan streamDrainTimeout;
    private readonly Logger logger = LogManager.GetCurrentClassLogger();
    private static readonly Logger StaticLogger = LogManager.GetCurrentClassLogger();

    public CustomScriptService(
        IMediaEnrichmentService mediaEnrichmentService = null,
        IConfigService configService = null,
        IConfigFileProvider configFileProvider = null,
        TimeSpan? scriptTimeout = null,
        TimeSpan? streamDrainTimeout = null)
    {
        this.mediaEnrichmentService = mediaEnrichmentService;
        var timeoutSec = (configService != null && configService.CustomScriptTimeoutSeconds > 0)
            ? configService.CustomScriptTimeoutSeconds
            : (configFileProvider != null && configFileProvider.CustomScriptTimeoutSeconds > 0
                ? configFileProvider.CustomScriptTimeoutSeconds
                : 60);

        this.scriptTimeout = scriptTimeout ?? TimeSpan.FromSeconds(timeoutSec);
        this.streamDrainTimeout = streamDrainTimeout ?? TimeSpan.FromSeconds(3);
    }

    public TimeSpan ScriptTimeout => this.scriptTimeout;

    internal static List<string> TokenizeArguments(string arguments)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return result;
        }

        var inQuotes = false;
        var quoteChar = '\0';
        var current = new System.Text.StringBuilder();

        var i = 0;
        while (i < arguments.Length)
        {
            var c = arguments[i];

            if (c == '\\' && i + 1 < arguments.Length && (arguments[i + 1] == '"' || arguments[i + 1] == '\'' || arguments[i + 1] == '\\'))
            {
                current.Append(arguments[i + 1]);
                i += 2;
                continue;
            }

            if ((c == '"' || c == '\'') && !inQuotes)
            {
                inQuotes = true;
                quoteChar = c;
            }
            else if (inQuotes && c == quoteChar)
            {
                inQuotes = false;
                quoteChar = '\0';
            }
            else if (!inQuotes && char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }

            i++;
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    internal static (string FileName, List<string> PrefixArguments) ParseShebangLine(string shebangLine)
    {
        if (string.IsNullOrWhiteSpace(shebangLine) || !shebangLine.StartsWith("#!", StringComparison.Ordinal))
        {
            return (null, null);
        }

        var payload = shebangLine.Substring(2).Trim();
        if (string.IsNullOrWhiteSpace(payload))
        {
            return (null, null);
        }

        var parts = payload.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return (null, null);
        }

        var interpreter = parts[0];
        var prefixArgs = parts.Length > 1 ? parts.Skip(1).ToList() : new List<string>();

        if (interpreter.EndsWith("env", StringComparison.Ordinal) && prefixArgs.Count > 0)
        {
            interpreter = prefixArgs[0];
            prefixArgs = prefixArgs.Skip(1).ToList();
        }

        return (interpreter, prefixArgs);
    }

    internal static (string FileName, List<string> PrefixArguments) ReadShebang(string scriptPath)
    {
        if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
        {
            return (null, null);
        }

        try
        {
            using var reader = new StreamReader(scriptPath);
            var firstLine = reader.ReadLine();
            return ParseShebangLine(firstLine);
        }
        catch (Exception ex)
        {
            StaticLogger.Trace(ex, "Failed to read shebang from script: {0}", scriptPath);
            return (null, null);
        }
    }

    internal static (string FileName, List<string> Arguments) ResolveUnixShellScript(string scriptPath, List<string> argsList)
    {
        var cleanPath = scriptPath?.Trim()?.Trim('"', '\'') ?? string.Empty;
        var (interpreter, prefixArgs) = ReadShebang(cleanPath);
        if (string.IsNullOrWhiteSpace(interpreter))
        {
            interpreter = "/bin/sh";
            prefixArgs = new List<string>();
        }
        else if (prefixArgs == null)
        {
            prefixArgs = new List<string>();
        }

        var shArgs = new List<string>(prefixArgs);
        shArgs.Add(cleanPath);
        shArgs.AddRange(argsList);
        return (interpreter, shArgs);
    }

    internal static (string FileName, List<string> Arguments) ResolveInterpreter(string scriptPath, IEnumerable<string> arguments)
    {
        var cleanPath = scriptPath?.Trim()?.Trim('"', '\'') ?? string.Empty;
        var ext = Path.GetExtension(cleanPath).ToLowerInvariant();
        var argsList = arguments?.Where(a => a != null).ToList() ?? new List<string>();

        if (OperatingSystem.IsWindows())
        {
            switch (ext)
            {
                case ".bat":
                case ".cmd":
                    var cmdArgs = new List<string> { "/c", cleanPath };
                    cmdArgs.AddRange(argsList);
                    return ("cmd.exe", cmdArgs);

                case ".py":
                case ".pyw":
                    var pyArgs = new List<string> { cleanPath };
                    pyArgs.AddRange(argsList);
                    return ("python", pyArgs);

                case ".ps1":
                    var psArgs = new List<string> { "-ExecutionPolicy", "Bypass", "-File", cleanPath };
                    psArgs.AddRange(argsList);
                    return ("powershell.exe", psArgs);

                case ".rb":
                    var rbArgs = new List<string> { cleanPath };
                    rbArgs.AddRange(argsList);
                    return ("ruby", rbArgs);

                case ".pl":
                    var plArgs = new List<string> { cleanPath };
                    plArgs.AddRange(argsList);
                    return ("perl", plArgs);

                case ".js":
                    var jsArgs = new List<string> { cleanPath };
                    jsArgs.AddRange(argsList);
                    return ("node", jsArgs);

                case ".php":
                    var phpArgs = new List<string> { cleanPath };
                    phpArgs.AddRange(argsList);
                    return ("php", phpArgs);

                default:
                    return (cleanPath, argsList);
            }
        }
        else
        {
            switch (ext)
            {
                case ".sh":
                    return ResolveUnixShellScript(cleanPath, argsList);

                case ".bash":
                    var bashArgs = new List<string> { cleanPath };
                    bashArgs.AddRange(argsList);
                    return ("/bin/bash", bashArgs);

                case ".py":
                case ".pyw":
                    var pyArgs = new List<string> { cleanPath };
                    pyArgs.AddRange(argsList);
                    return ("python3", pyArgs);

                case ".ps1":
                    var psArgs = new List<string> { "-File", cleanPath };
                    psArgs.AddRange(argsList);
                    return ("pwsh", psArgs);

                case ".rb":
                    var rbArgs = new List<string> { cleanPath };
                    rbArgs.AddRange(argsList);
                    return ("ruby", rbArgs);

                case ".pl":
                    var plArgs = new List<string> { cleanPath };
                    plArgs.AddRange(argsList);
                    return ("perl", plArgs);

                case ".js":
                    var jsArgs = new List<string> { cleanPath };
                    jsArgs.AddRange(argsList);
                    return ("node", jsArgs);

                case ".php":
                    var phpArgs = new List<string> { cleanPath };
                    phpArgs.AddRange(argsList);
                    return ("php", phpArgs);

                default:
                    return (cleanPath, argsList);
            }
        }
    }

    internal static (string FileName, string Arguments) ResolveInterpreter(string scriptPath, string arguments)
    {
        var cleanPath = scriptPath?.Trim()?.Trim('"', '\'') ?? string.Empty;
        var ext = Path.GetExtension(cleanPath).ToLowerInvariant();
        var args = arguments?.Trim() ?? string.Empty;

        if (OperatingSystem.IsWindows())
        {
            switch (ext)
            {
                case ".bat":
                case ".cmd":
                    return ("cmd.exe", $"/c \"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".py":
                case ".pyw":
                    return ("python", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".ps1":
                    return ("powershell.exe", $"-ExecutionPolicy Bypass -File \"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".rb":
                    return ("ruby", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".pl":
                    return ("perl", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".js":
                    return ("node", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".php":
                    return ("php", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                default:
                    return (cleanPath, args);
            }
        }
        else
        {
            switch (ext)
            {
                case ".sh":
                    {
                        var (shFile, shArgList) = ResolveUnixShellScript(cleanPath, TokenizeArguments(args));
                        var shArgsString = string.Join(" ", shArgList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
                        return (shFile, shArgsString.TrimEnd());
                    }

                case ".bash":
                    return ("/bin/bash", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".py":
                case ".pyw":
                    return ("python3", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".ps1":
                    return ("pwsh", $"-File \"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".rb":
                    return ("ruby", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".pl":
                    return ("perl", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".js":
                    return ("node", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                case ".php":
                    return ("php", $"\"{cleanPath}\" {(string.IsNullOrWhiteSpace(args) ? string.Empty : args)}".TrimEnd());
                default:
                    return (cleanPath, args);
            }
        }
    }

    internal static void SanitizeEnvironment(System.Collections.Specialized.StringDictionary environmentVariables)
    {
        var keysToRemove = new List<string>();
        foreach (string key in environmentVariables.Keys)
        {
            if (IsSensitiveEnvironmentVariable(key))
            {
                keysToRemove.Add(key);
            }
        }

        foreach (var key in keysToRemove)
        {
            environmentVariables.Remove(key);
        }
    }

    internal static bool IsSensitiveEnvironmentVariable(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        if (key.StartsWith("LEECHARR_TORRENT_", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("LEECHARR_MEDIA_", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("LEECHARR_EVENT_TYPE", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("LEECHARR_EVENTTYPE", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("TR_", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("TORRENT_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var upper = key.ToUpperInvariant();

        if (upper.StartsWith("LEECHARR__") ||
            upper.StartsWith("DATABASE_") ||
            upper.StartsWith("POSTGRES_") ||
            upper.StartsWith("DB_") ||
            upper.StartsWith("REDIS_") ||
            upper.StartsWith("SECRET_") ||
            upper.StartsWith("API_KEY") ||
            upper.StartsWith("PROXY_"))
        {
            return true;
        }

        var sensitiveKeywords = new[]
        {
            "PASSWORD", "PASSWD", "SECRET", "API_KEY", "APIKEY", "TOKEN", "CREDENTIAL", "AUTH",
            "CONNECTIONSTRING", "PRIVATE_KEY",
        };

        return sensitiveKeywords.Any(k => upper.Contains(k));
    }

    internal static Dictionary<string, string> BuildEnvironmentVariables(string eventType, Torrent torrent, TorrentMediaMetadata meta = null)
    {
        var env = new Dictionary<string, string>
        {
            ["LEECHARR_EVENT_TYPE"] = eventType ?? string.Empty,
            ["LEECHARR_EVENTTYPE"] = eventType ?? string.Empty,
        };

        if (torrent != null)
        {
            env["TORRENT_ID"] = torrent.Id.ToString(CultureInfo.InvariantCulture);
            env["TORRENT_NAME"] = torrent.Name ?? string.Empty;
            env["TORRENT_INFOHASH"] = torrent.InfoHash ?? string.Empty;
            env["TORRENT_CATEGORY"] = torrent.Category ?? string.Empty;
            env["TORRENT_PATH"] = torrent.SavePath ?? string.Empty;
            env["TORRENT_SAVEPATH"] = torrent.SavePath ?? string.Empty;
            env["TORRENT_SIZE"] = torrent.TotalSize.ToString(CultureInfo.InvariantCulture);
            env["TORRENT_SIZE_BYTES"] = torrent.TotalSize.ToString(CultureInfo.InvariantCulture);
            env["TORRENT_RATIO"] = torrent.Ratio.ToString("F2", CultureInfo.InvariantCulture);
            env["TORRENT_STATUS"] = torrent.Status.ToString();

            if (torrent.TagIds != null && torrent.TagIds.Count > 0)
            {
                env["TORRENT_TAGS"] = string.Join(",", torrent.TagIds);
                env["LEECHARR_TORRENT_TAGS"] = string.Join(",", torrent.TagIds);
            }

            env["LEECHARR_TORRENT_ID"] = torrent.Id.ToString(CultureInfo.InvariantCulture);
            env["LEECHARR_TORRENT_NAME"] = torrent.Name ?? string.Empty;
            env["LEECHARR_TORRENT_INFOHASH"] = torrent.InfoHash ?? string.Empty;
            env["LEECHARR_TORRENT_CATEGORY"] = torrent.Category ?? string.Empty;
            env["LEECHARR_TORRENT_PATH"] = torrent.SavePath ?? string.Empty;
            env["LEECHARR_TORRENT_SAVEPATH"] = torrent.SavePath ?? string.Empty;
            env["LEECHARR_TORRENT_SIZE"] = torrent.TotalSize.ToString(CultureInfo.InvariantCulture);
            env["LEECHARR_TORRENT_SIZE_BYTES"] = torrent.TotalSize.ToString(CultureInfo.InvariantCulture);
            env["LEECHARR_TORRENT_RATIO"] = torrent.Ratio.ToString("F2", CultureInfo.InvariantCulture);
            env["LEECHARR_TORRENT_STATUS"] = torrent.Status.ToString();

            // Transmission compatibility environment variables
            env["TR_TORRENT_DIR"] = torrent.SavePath ?? string.Empty;
            env["TR_TORRENT_NAME"] = torrent.Name ?? string.Empty;
            env["TR_TORRENT_HASH"] = torrent.InfoHash ?? string.Empty;
            env["TR_TORRENT_ID"] = torrent.Id.ToString(CultureInfo.InvariantCulture);
            env["TR_TIME_LOCALTIME"] = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
            env["TR_APP_VERSION"] = BuildInfo.Version?.ToString() ?? "1.0.0";

            if (meta != null)
            {
                env["LEECHARR_MEDIA_TITLE"] = meta.Title ?? string.Empty;
                env["LEECHARR_MEDIA_YEAR"] = meta.Year > 0 ? meta.Year.ToString(CultureInfo.InvariantCulture) : string.Empty;
                env["LEECHARR_MEDIA_OVERVIEW"] = meta.Overview ?? string.Empty;
                env["LEECHARR_MEDIA_GENRES"] = meta.Genres ?? string.Empty;
                env["LEECHARR_MEDIA_RATING"] = meta.Rating > 0 ? meta.Rating.ToString("F1", CultureInfo.InvariantCulture) : string.Empty;
                env["LEECHARR_MEDIA_IMDB_ID"] = meta.ImdbId ?? string.Empty;
            }
        }

        return env;
    }

    public static (string ScriptPath, string Arguments) ParseSettings(string settings)
    {
        if (string.IsNullOrWhiteSpace(settings))
        {
            return (string.Empty, null);
        }

        var trimmed = settings.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(trimmed);
                var root = doc.RootElement;
                string path = null;
                string arguments = null;

                var pathProps = new[] { "path", "Path", "scriptPath", "ScriptPath", "script", "Script", "filename", "Filename" };
                foreach (var prop in pathProps)
                {
                    if (root.TryGetProperty(prop, out var val))
                    {
                        path = val.GetString() ?? val.ToString();
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            break;
                        }
                    }
                }

                var argProps = new[] { "arguments", "Arguments", "args", "Args", "extraArguments", "ExtraArguments" };
                foreach (var prop in argProps)
                {
                    if (root.TryGetProperty(prop, out var val))
                    {
                        arguments = val.GetString() ?? val.ToString();
                        if (!string.IsNullOrWhiteSpace(arguments))
                        {
                            break;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(path))
                {
                    var cleanPath = path.Trim().Trim('"', '\'');
                    return (cleanPath, string.IsNullOrWhiteSpace(arguments) ? null : arguments.Trim());
                }
            }
            catch (Exception ex)
            {
                StaticLogger.Trace(ex, "Failed to parse script settings as JSON, falling back to query string");
            }
        }

        if (trimmed.Contains("path=", StringComparison.OrdinalIgnoreCase))
        {
            var matchPath = System.Text.RegularExpressions.Regex.Match(trimmed, @"path=([^&]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
            if (matchPath.Success)
            {
                var path = Uri.UnescapeDataString(matchPath.Groups[1].Value).Trim().Trim('"', '\'');
                string args = null;
                var matchArgs = System.Text.RegularExpressions.Regex.Match(trimmed, @"arguments=([^&]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
                if (matchArgs.Success)
                {
                    args = Uri.UnescapeDataString(matchArgs.Groups[1].Value).Trim();
                }

                return (path, string.IsNullOrWhiteSpace(args) ? null : args);
            }
        }

        return (trimmed.Trim('"', '\''), null);
    }

    public Task<bool> ExecuteScriptAsync(string scriptPath, Torrent torrent, string eventType, string arguments = null)
    {
        return this.ExecuteScriptAsync(scriptPath, torrent, eventType, arguments, null);
    }

    public Task<bool> ExecuteScriptAsync(string scriptPath, Torrent torrent, string eventType, string arguments, TimeSpan? timeout)
    {
        var (resolvedScriptPath, parsedArgs) = ParseJsonIfPresent(scriptPath, arguments);
        var argList = TokenizeArguments(parsedArgs);
        return this.ExecuteScriptInternalAsync(resolvedScriptPath, torrent, eventType, argList, timeout);
    }

    public Task<bool> ExecuteScriptAsync(string scriptPath, Torrent torrent, string eventType, IEnumerable<string> arguments, TimeSpan? timeout = null)
    {
        var (resolvedScriptPath, parsedArgs) = ParseJsonIfPresent(scriptPath, null);
        List<string> argList;
        if (arguments != null)
        {
            argList = arguments.Where(a => a != null).ToList();
        }
        else
        {
            argList = TokenizeArguments(parsedArgs);
        }

        return this.ExecuteScriptInternalAsync(resolvedScriptPath, torrent, eventType, argList, timeout);
    }

    private static (string Path, string Arguments) ParseJsonIfPresent(string scriptPath, string arguments)
    {
        var resolvedScriptPath = scriptPath?.Trim()?.Trim('"', '\'');
        var resolvedArguments = arguments;

        if (!string.IsNullOrWhiteSpace(scriptPath) && scriptPath.TrimStart().StartsWith('{'))
        {
            var (parsedPath, parsedArgs) = ParseSettings(scriptPath);
            if (!string.IsNullOrWhiteSpace(parsedPath))
            {
                resolvedScriptPath = parsedPath;
                if (string.IsNullOrWhiteSpace(resolvedArguments))
                {
                    resolvedArguments = parsedArgs;
                }
            }
        }

        return (resolvedScriptPath, resolvedArguments);
    }

    private async Task<bool> ExecuteScriptInternalAsync(
        string resolvedScriptPath,
        Torrent torrent,
        string eventType,
        List<string> argList,
        TimeSpan? timeout)
    {
        if (string.IsNullOrWhiteSpace(resolvedScriptPath) || !File.Exists(resolvedScriptPath))
        {
            this.logger.Warn("Custom script path does not exist: {0}", resolvedScriptPath);
            return false;
        }

        try
        {
            var workingDir = !string.IsNullOrWhiteSpace(torrent?.SavePath) && Directory.Exists(torrent.SavePath)
                ? torrent.SavePath
                : (Path.GetDirectoryName(resolvedScriptPath) ?? Environment.CurrentDirectory);

            var (resolvedFileName, resolvedArgs) = ResolveInterpreter(resolvedScriptPath, argList);

            var startInfo = new ProcessStartInfo
            {
                FileName = resolvedFileName, /* cmd-safe: fixed/admin-configured binary, args via ProcessStartInfo, no shell */ // nosemgrep
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            foreach (var arg in resolvedArgs)
            {
                startInfo.ArgumentList.Add(arg);
            }

            // Sanitize inherited environment variables
            SanitizeEnvironment(startInfo.EnvironmentVariables);

            // Inject Servarr / Leecharr standard environment variables
            var meta = torrent != null ? this.mediaEnrichmentService?.GetMetadata(torrent.Id) : null;
            var envVars = BuildEnvironmentVariables(eventType, torrent, meta);
            foreach (var kvp in envVars)
            {
                startInfo.EnvironmentVariables[kvp.Key] = kvp.Value;
            }

            this.logger.Info("Executing custom script '{0}' for event '{1}' in working directory '{2}'...", resolvedScriptPath, eventType, workingDir);

            using var process = new Process { StartInfo = startInfo };
            process.Start();

            var effectiveTimeout = timeout.HasValue && timeout.Value > TimeSpan.Zero
                ? timeout.Value
                : this.scriptTimeout;

            using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                this.logger.Error("Custom script timed out after {0}s: {1}", effectiveTimeout.TotalSeconds, resolvedScriptPath);
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(true);
                        using var reapCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await process.WaitForExitAsync(reapCts.Token);
                    }
                }
                catch (Exception ex)
                {
                    this.logger.Trace(ex, "Failed to kill process during execution timeout");
                }

                return false;
            }

            var stdout = string.Empty;
            var stderr = string.Empty;

            try
            {
                using var drainCts = new CancellationTokenSource(this.streamDrainTimeout);
                using var linkedDrainCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, drainCts.Token);

                try
                {
                    await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(linkedDrainCts.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
                {
                    this.logger.Debug("Custom script stream draining timed out after process exit: {0}", resolvedScriptPath);
                }

                if (stdoutTask.IsCompletedSuccessfully)
                {
                    stdout = stdoutTask.Result;
                }

                if (stderrTask.IsCompletedSuccessfully)
                {
                    stderr = stderrTask.Result;
                }
            }
            catch (Exception ex)
            {
                this.logger.Debug(ex, "Exception while draining custom script streams: {0}", resolvedScriptPath);
            }

            if (!string.IsNullOrWhiteSpace(stdout))
            {
                this.logger.Debug("Custom script stdout: {0}", stdout.Trim());
            }

            if (!string.IsNullOrWhiteSpace(stderr))
            {
                this.logger.Warn("Custom script stderr: {0}", stderr.Trim());
            }

            if (process.ExitCode == 0)
            {
                this.logger.Info("Custom script '{0}' completed successfully", resolvedScriptPath);
            }
            else
            {
                this.logger.Error("Custom script '{0}' failed with exit code: {1}", resolvedScriptPath, process.ExitCode);
            }

            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            this.logger.Error(ex, "Failed to execute custom script: {0}", resolvedScriptPath);
            return false;
        }
    }
}
