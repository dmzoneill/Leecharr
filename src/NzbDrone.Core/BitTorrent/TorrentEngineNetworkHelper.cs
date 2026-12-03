// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Network.Binding;
using NzbDrone.Core.Network.Vpn;
using NzbDrone.Core.Torrents;

namespace NzbDrone.Core.BitTorrent;

public static class TorrentEngineNetworkHelper
{
    internal static readonly string[] VpnInterfaceCandidates = ["wg0", "tun0", "tun1", "wg1"];

    public static string ResolveBoundIpv4Address(
        bool isHaltedByKillSwitch,
        IVpnKillSwitchService vpnKillSwitchService,
        IConfigService configService,
        INetworkBindingService networkBindingService)
    {
        if (isHaltedByKillSwitch || vpnKillSwitchService?.IsFailClosedActive == true)
        {
            return "127.0.0.1";
        }

        var iface = !string.IsNullOrWhiteSpace(configService?.NetworkInterfaceBinding)
            ? configService.NetworkInterfaceBinding
            : configService?.BindInterface;

        var hasSpecificInterface = !string.IsNullOrWhiteSpace(iface) &&
            !string.Equals(iface, "Any", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(iface, "all", StringComparison.OrdinalIgnoreCase);

        if (!hasSpecificInterface)
        {
            var vpnIp = vpnKillSwitchService?.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork);
            if (vpnIp != null)
            {
                return vpnIp.ToString();
            }

            foreach (var candidate in VpnInterfaceCandidates)
            {
                var vpnCandidateIp = ManagedSocketBindingProvider.GetInterfaceIp(candidate, AddressFamily.InterNetwork);
                if (vpnCandidateIp != null)
                {
                    return vpnCandidateIp.ToString();
                }
            }

            return "0.0.0.0";
        }

        if (IPAddress.TryParse(iface, out var parsedIp) &&
            (parsedIp.AddressFamily == AddressFamily.InterNetwork ||
             parsedIp.AddressFamily == AddressFamily.InterNetworkV6))
        {
            return parsedIp.ToString();
        }

        if (vpnKillSwitchService != null)
        {
            if (vpnKillSwitchService.IsFailClosedActive)
            {
                return "127.0.0.1";
            }

            var vpnIp = vpnKillSwitchService.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork);
            if (vpnIp != null)
            {
                return vpnIp.ToString();
            }
        }

        if (networkBindingService != null)
        {
            if (networkBindingService.CheckVpnKillSwitch(iface))
            {
                return "127.0.0.1";
            }

            if (!networkBindingService.IsInterfaceUp(iface))
            {
                return "127.0.0.1";
            }
        }

        var resolved = ManagedSocketBindingProvider.GetInterfaceIp(iface, AddressFamily.InterNetwork);
        if (resolved != null)
        {
            return resolved.ToString();
        }

        // When a specific interface binding is active but cannot be resolved or is down, fail closed.
        return "127.0.0.1";
    }

    public static string ResolveOutgoingInterfaces(string boundIp, IConfigService configService)
    {
        if (string.IsNullOrWhiteSpace(boundIp) || boundIp is "0.0.0.0" or "::")
        {
            return string.Empty;
        }

        var iface = !string.IsNullOrWhiteSpace(configService?.NetworkInterfaceBinding)
            ? configService.NetworkInterfaceBinding
            : configService?.BindInterface;

        if (string.IsNullOrWhiteSpace(iface) ||
            string.Equals(iface, "Any", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(iface, "all", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(iface, out _) ||
            string.Equals(iface, boundIp, StringComparison.OrdinalIgnoreCase))
        {
            return boundIp;
        }

        // Keep both the device and its current address when an explicit
        // interface is configured. The address prevents libtorrent from
        // selecting another local address, while the device preserves the
        // VPN routing boundary across interface changes.
        return $"{iface},{boundIp}";
    }

    public static void HaltActiveTorrents<TTask>(
        IEnumerable<TTask> tasks,
        HashSet<int> haltedIds,
        Func<TTask, int> getTorrentId,
        Func<TTask, TorrentStatus> getStatus,
        Action<TTask, TorrentStatus> setStatus)
    {
        ArgumentNullException.ThrowIfNull(haltedIds);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(getStatus);
        ArgumentNullException.ThrowIfNull(setStatus);
        ArgumentNullException.ThrowIfNull(getTorrentId);

        lock (haltedIds)
        {
            haltedIds.Clear();
            var activeTasks = tasks.Where(t =>
            {
                var status = getStatus(t);
                return status == TorrentStatus.Downloading || status == TorrentStatus.Seeding;
            });

            foreach (var task in activeTasks)
            {
                haltedIds.Add(getTorrentId(task));
                setStatus(task, TorrentStatus.Paused);
            }
        }
    }

    public static void ResumeHaltedTorrents<TTask>(
        ConcurrentDictionary<int, TTask> tasks,
        HashSet<int> haltedIds,
        Func<TTask, TorrentStatus> getStatus,
        Action<TTask, TorrentStatus> setStatus,
        Func<TTask, double> getProgress,
        Action<int> resumeTorrentAction)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(haltedIds);
        ArgumentNullException.ThrowIfNull(getStatus);
        ArgumentNullException.ThrowIfNull(setStatus);
        ArgumentNullException.ThrowIfNull(getProgress);
        ArgumentNullException.ThrowIfNull(resumeTorrentAction);

        lock (haltedIds)
        {
            var pausedIds = haltedIds
                .Where(id => tasks.ContainsKey(id))
                .ToList();

            foreach (var torrentId in pausedIds)
            {
                if (tasks.TryGetValue(torrentId, out var task))
                {
                    setStatus(task, getProgress(task) >= 1.0 ? TorrentStatus.Seeding : TorrentStatus.Downloading);
                    resumeTorrentAction(torrentId);
                }
            }

            haltedIds.Clear();
        }
    }

    public static IReadOnlyList<int> PrepareHaltedTorrentsForRestore<TTask>(
        ConcurrentDictionary<int, TTask> tasks,
        HashSet<int> haltedIds,
        Action<TTask, TorrentStatus> setStatus,
        Func<TTask, double> getProgress)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(haltedIds);
        ArgumentNullException.ThrowIfNull(setStatus);
        ArgumentNullException.ThrowIfNull(getProgress);

        lock (haltedIds)
        {
            var resumeIds = haltedIds
                .Where(id => tasks.ContainsKey(id))
                .ToList();

            foreach (var torrentId in resumeIds)
            {
                if (tasks.TryGetValue(torrentId, out var task))
                {
                    setStatus(task, getProgress(task) >= 1.0 ? TorrentStatus.Seeding : TorrentStatus.Downloading);
                }
            }

            haltedIds.Clear();
            return resumeIds;
        }
    }

    public static string NormalizePeerIp(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip))
        {
            return string.Empty;
        }

        var trimmed = ip.Trim();
        if (IPEndPoint.TryParse(trimmed, out var endpoint))
        {
            return endpoint.Address.ToString();
        }

        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            trimmed = trimmed[1..^1].Trim();
        }

        if (IPAddress.TryParse(trimmed, out var address))
        {
            return address.ToString();
        }

        var colonCount = trimmed.Count(c => c == ':');
        if (colonCount == 1)
        {
            var hostPart = trimmed.Substring(0, trimmed.IndexOf(':'));
            if (IPAddress.TryParse(hostPart, out var ipv4))
            {
                return ipv4.ToString();
            }
        }

        return trimmed;
    }

    public static bool PeerAddressesMatch(string requestedIp, string peerIp)
    {
        var left = NormalizePeerIp(requestedIp);
        var right = NormalizePeerIp(peerIp);
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
