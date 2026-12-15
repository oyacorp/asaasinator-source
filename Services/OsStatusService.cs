// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (C) 2026 asaasinator contributors

namespace asaasinator.Services;

public sealed record BatteryStatus(int? Percent, string State, bool Present);
public sealed record NetworkStatus(bool Online, string Interface, string Type, int? WifiSignal, string Address);
public sealed record OsStatus(BatteryStatus Battery, NetworkStatus Network);

/// <summary>
/// Live OS indicators from /sys and /proc only - no extra packages required.
/// Optional tools (nmcli/iw) are not needed for the basic state.
/// </summary>
public static class OsStatusService
{
    public static OsStatus Read() => new(ReadBattery(), ReadNetwork());

    private static BatteryStatus ReadBattery()
    {
        try
        {
            if (Directory.Exists("/sys/class/power_supply"))
            {
                foreach (string dir in Directory.GetDirectories("/sys/class/power_supply").OrderBy(d => d))
                {
                    string type = Read(Path.Combine(dir, "type")) ?? string.Empty;
                    if (!type.Contains("Battery", StringComparison.OrdinalIgnoreCase)) continue;
                    int? capacity = int.TryParse(Read(Path.Combine(dir, "capacity")), out int value) ? value : null;
                    string state = Read(Path.Combine(dir, "status")) ?? "Unknown";
                    bool present = (Read(Path.Combine(dir, "present")) ?? "1") != "0";
                    return new BatteryStatus(capacity, state, present);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new BatteryStatus(null, "Unknown", false);
    }

    private static NetworkStatus ReadNetwork()
    {
        try
        {
            string iface = string.Empty;
            if (File.Exists("/proc/net/route"))
            {
                foreach (string line in File.ReadAllLines("/proc/net/route").Skip(1))
                {
                    string[] parts = line.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && parts[1] == "00000000") { iface = parts[0]; break; }
                }
            }
            if (iface.Length == 0 && Directory.Exists("/sys/class/net"))
                iface = Directory.GetDirectories("/sys/class/net").Select(Path.GetFileName)
                    .FirstOrDefault(n => n is not null && n != "lo") ?? string.Empty;

            bool online = iface.Length > 0 &&
                string.Equals(Read(Path.Combine("/sys/class/net", iface, "operstate")), "up", StringComparison.OrdinalIgnoreCase);
            bool wifi = iface.Length > 0 && Directory.Exists(Path.Combine("/sys/class/net", iface, "wireless"));

            int? signal = null;
            if (wifi && File.Exists("/proc/net/wireless"))
            {
                foreach (string line in File.ReadAllLines("/proc/net/wireless").Skip(2))
                {
                    string[] parts = line.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3 && parts[0].TrimEnd(':') == iface &&
                        int.TryParse(parts[2].TrimEnd('.'), out int quality))
                        signal = Math.Min(100, quality * 100 / 70);
                }
            }

            string address = string.Empty;
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.Name != iface) continue;
                    address = ni.GetIPProperties().UnicastAddresses
                        .FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        ?.Address.ToString() ?? string.Empty;
                }
            }
            catch (Exception) { /* address is optional */ }

            return new NetworkStatus(online, iface, wifi ? "wifi" : iface.Length > 0 ? "ethernet" : "none", signal, address);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new NetworkStatus(false, string.Empty, "none", null, string.Empty);
    }

    private static string? Read(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
