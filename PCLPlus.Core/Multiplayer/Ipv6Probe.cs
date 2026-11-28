using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PCLPlus.Core.Multiplayer;

/// <summary>公网 IPv6 探测结果。</summary>
public sealed record Ipv6Availability(bool Available, string? Address, string Detail);

/// <summary>
/// 公网 IPv6 探测：只认全局单播地址，链路本地、唯一本地地址（fc00::/7）与回环地址都不算可用。
/// 与陶瓦联机不同，IPv6 直连不依赖任何中转服务器。
/// </summary>
public static class Ipv6Probe
{
    public static Ipv6Availability Probe()
    {
        try
        {
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (UnicastIPAddressInformation unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    IPAddress address = unicast.Address;
                    if (address.AddressFamily != AddressFamily.InterNetworkV6) continue;
                    if (!IsPublic(address)) continue;

                    return new Ipv6Availability(true, address.ToString(), $"已检测到公网 IPv6：{address}（{adapter.Name}）");
                }
            }

            return new Ipv6Availability(false, null, "当前网络没有可用的公网 IPv6 地址，IPv6 直连不可用。");
        }
        catch (Exception ex)
        {
            Diagnostics.PlusLog.Debug("联机", "探测 IPv6 失败：" + ex.Message);
            return new Ipv6Availability(false, null, "检测网络状态失败，请检查网卡后重试。");
        }
    }

    /// <summary>判断是否为可直连的公网 IPv6 地址。</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return false;
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6Multicast) return false;

        byte[] bytes = address.GetAddressBytes();
        // 唯一本地地址 fc00::/7 只在组织内部可路由，公网直连不可用。
        if ((bytes[0] & 0xFE) == 0xFC) return false;
        // IPv4 映射地址与全零地址同样跳过。
        if (address.IsIPv4MappedToIPv6 || address.Equals(IPAddress.IPv6Any)) return false;

        return true;
    }
}
