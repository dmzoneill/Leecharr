using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.HealthCheck.Checks;

public class DownloadStoragePermissionsCheck : IHealthCheck
{
    public string Source => "DownloadStoragePermissions";

    private readonly IConfigService configService;
    private readonly Func<string, bool> isWritableCheck;

    public DownloadStoragePermissionsCheck(
        IConfigService configService,
        Func<string, bool> isWritableCheck = null)
    {
        this.configService = configService;
        this.isWritableCheck = isWritableCheck;
    }

    public Task<HealthCheckResult> CheckAsync(CancellationToken ct = default)
    {
        var downloadDir = string.IsNullOrWhiteSpace(this.configService?.DownloadDir)
            ? "/downloads"
            : this.configService.DownloadDir;
        var incompleteDir = string.IsNullOrWhiteSpace(this.configService?.IncompleteDownloadDir)
            ? Path.Combine(downloadDir, "incomplete")
            : this.configService.IncompleteDownloadDir;

        var failures = new List<string>();
        foreach (var path in new[] { downloadDir, incompleteDir }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!this.CheckFolderWritable(path, out var error))
            {
                failures.Add($"'{path}' ({error})");
            }
        }

        if (failures.Count > 0)
        {
            return Task.FromResult(HealthCheckResult.Error(
                this.Source,
                $"Download storage is not writable: {string.Join(", ", failures)}. Torrent payloads cannot be written until the volume permissions are corrected."));
        }

        return Task.FromResult(HealthCheckResult.Ok(this.Source));
    }

    private bool CheckFolderWritable(string folderPath, out string error)
    {
        error = null;

        if (this.isWritableCheck != null)
        {
            try
            {
                if (this.isWritableCheck(folderPath))
                {
                    return true;
                }

                error = "permission denied";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        var testFile = string.Empty;
        try
        {
            Directory.CreateDirectory(folderPath);
            testFile = Path.Combine(folderPath, $".leecharr_write_test_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(testFile, "write_test");
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (IOException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(testFile))
            {
                try
                {
                    if (File.Exists(testFile))
                    {
                        File.Delete(testFile);
                    }
                }
                catch
                {
                    // The write check already captured the useful failure.
                }
            }
        }
    }
}
