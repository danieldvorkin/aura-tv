using System.Net.NetworkInformation;

namespace AuraTV.Services;

public sealed class NetworkStatus
{
    public bool IsOnline { get; set; } = true;
    public string Type { get; set; } = "ethernet"; // "ethernet" | "wifi" | "offline"
    public string AdapterName { get; set; } = "";
}

public sealed class NetworkService : IDisposable
{
    private readonly System.Threading.Timer _debounceTimer;
    private NetworkStatus _current;
    private bool _disposed;

    public event Action<NetworkStatus, bool>? StatusChanged; // (newStatus, availabilityFlipped)
    public NetworkStatus Current => _current;

    public NetworkService()
    {
        _current = Probe();
        _debounceTimer = new System.Threading.Timer(_ => RefreshNow(), null, Timeout.Infinite, Timeout.Infinite);
        NetworkChange.NetworkAvailabilityChanged += OnNetworkEvent;
        NetworkChange.NetworkAddressChanged += OnNetworkEvent;
    }

    private void OnNetworkEvent(object? sender, EventArgs e)
    {
        if (_disposed) return;
        try { _debounceTimer.Change(450, Timeout.Infinite); } catch { }
    }

    private void RefreshNow()
    {
        if (_disposed) return;
        var next = Probe();
        bool changed = next.IsOnline != _current.IsOnline ||
                       !string.Equals(next.Type, _current.Type, StringComparison.OrdinalIgnoreCase) ||
                       !string.Equals(next.AdapterName, _current.AdapterName, StringComparison.OrdinalIgnoreCase);
        bool flipped = next.IsOnline != _current.IsOnline;
        _current = next;
        if (changed)
            StatusChanged?.Invoke(next, flipped);
    }

    public static NetworkStatus Probe()
    {
        try
        {
            if (!NetworkInterface.GetIsNetworkAvailable())
                return new NetworkStatus { IsOnline = false, Type = "offline", AdapterName = "No Network" };

            NetworkInterface? bestWifi = null;
            NetworkInterface? bestEth = null;

            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                string desc = (ni.Description ?? "") + " " + (ni.Name ?? "");
                if (desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("vEthernet", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("WSL", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Tailscale", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                IPInterfaceProperties props;
                try { props = ni.GetIPProperties(); }
                catch { continue; }

                if (props.GatewayAddresses == null || props.GatewayAddresses.Count == 0) continue;

                if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                    bestWifi ??= ni;
                else
                    bestEth ??= ni;
            }

            if (bestEth != null)
                return new NetworkStatus { IsOnline = true, Type = "ethernet", AdapterName = bestEth.Name ?? "Ethernet" };
            if (bestWifi != null)
                return new NetworkStatus { IsOnline = true, Type = "wifi", AdapterName = bestWifi.Name ?? "Wi-Fi" };

            // No physical adapter with a default gateway is up (avoids WSL/Hyper-V/Tailscale virtual NIC false positives)
            return new NetworkStatus { IsOnline = false, Type = "offline", AdapterName = "No Network" };
        }
        catch
        {
            return new NetworkStatus { IsOnline = true, Type = "ethernet", AdapterName = "Connected" };
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkEvent;
        NetworkChange.NetworkAddressChanged -= OnNetworkEvent;
        _debounceTimer.Dispose();
    }
}
