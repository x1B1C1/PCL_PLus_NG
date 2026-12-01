// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Plus contributors.
#nullable enable
using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Multiplayer;

public enum PlusLinkRole
{
    None = 0,
    Host = 1,
    Guest = 2
}

/// <summary>
/// Plus 原生 IPv6 直连联机的会话封装。
/// 房间能力密钥由 <see cref="PlusLink.Ipv6HostSession"/> 生成并编码进 BSK 邀请码，
/// 不进入 UDP 链路；房客的回执码用于房主侧完成认证。
/// </summary>
public sealed class PlusLinkCoordinator : IDisposable
{
    private readonly object _sync = new();
    private PlusLink.Ipv6HostSession? _host;
    private PlusLink.Ipv6GuestSession? _guest;

    public PlusLinkRole Role { get; private set; }
    public string? InviteCode => _host?.InviteCode;
    /// <summary>对外的 D- 回执码：去掉协议前缀，便于在界面上展示与复制。</summary>
    public string? DisplayCode => InviteCode is { Length: > 6 } code
        ? "D-" + code[PlusLink.InviteCodeCodec.HostPrefix.Length..]
        : InviteCode;
    public string? AckCode => _guest?.AckCode;
    public int ProxyPort => _guest?.LocalProxyPort ?? 0;
    public bool IsConnected => _guest?.IsConnected == true;
    public int PeerCount => _host?.GetPeers().Count ?? (_guest?.IsConnected == true ? 1 : 0);

    public event Action? Changed;

    public string StatusText
    {
        get
        {
            if (Role == PlusLinkRole.Host)
                return _host is null ? "房间未启动。" : $"房间已创建，等待好友加入 · 已连接 {PeerCount} 人";
            if (Role == PlusLinkRole.Guest)
            {
                if (_guest is null) return "尚未加入房间。";
                return IsConnected
                    ? $"已连接房主 · 本地代理 127.0.0.1:{ProxyPort}"
                    : "正在连接房主…";
            }
            return "尚未启动 Plus 联机。";
        }
    }

    public bool StartHost(string publicIpv6, int mcPort, out string message)
    {
        lock (_sync)
        {
            StopCore();
            if (!TryParseIpv6(publicIpv6, out var address, out message)) return false;
            try
            {
                _host = PlusLink.Ipv6HostSession.Start(address, mcPort);
                _host.StateChanged += RaiseChanged;
                Role = PlusLinkRole.Host;
                message = $"房间已创建。把邀请码发给好友：{_host.InviteCode}";
                PlusLog.Info("联机", $"Plus 联机房间已创建，目标 MC 端口 {mcPort}。");
                RaiseChanged();
                return true;
            }
            catch (Exception error)
            {
                message = $"创建 Plus 联机房间失败：{error.Message}";
                PlusLog.Warning("联机", message);
                StopCore();
                return false;
            }
        }
    }

    public bool Join(string inviteCode, string publicIpv6, out string message)
    {
        lock (_sync)
        {
            StopCore();
            inviteCode = NormalizeDisplayCode(inviteCode);
            if (!PlusLink.InviteCodeCodec.TryDecode(inviteCode, out var payload, out var error))
            {
                message = error;
                return false;
            }
            if (payload.Kind != PlusLink.InviteKind.HostInvite || payload.Secret is null)
            {
                message = "请填写房主生成的 D- 回执码，而不是好友回执。";
                return false;
            }
            if (!TryParseIpv6(publicIpv6, out var address, out message)) return false;
            try
            {
                _guest = PlusLink.Ipv6GuestSession.Start(address, payload);
                _guest.StateChanged += RaiseChanged;
                Role = PlusLinkRole.Guest;
                message = "已发起连接，正在与房主建立直连…";
                PlusLog.Info("联机", "Plus 联机房客已启动，回执码控制包已自动发送。");
                RaiseChanged();
                return true;
            }
            catch (Exception ex)
            {
                message = $"加入 Plus 联机房间失败：{ex.Message}";
                PlusLog.Warning("联机", message);
                StopCore();
                return false;
            }
        }
    }

    public bool AcceptAck(string ackCode, out string message)
    {
        var host = _host;
        if (host is null)
        {
            message = "请先创建房间，再粘贴好友的回执码。";
            return false;
        }
        var accepted = host.TryAcceptGuestAck(ackCode, out message);
        if (accepted) RaiseChanged();
        return accepted;
    }

    public void Stop()
    {
        lock (_sync) StopCore();
        RaiseChanged();
    }

    private void StopCore()
    {
        if (_host is not null)
        {
            _host.StateChanged -= RaiseChanged;
            try { _host.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); } catch { }
            _host = null;
        }
        if (_guest is not null)
        {
            _guest.StateChanged -= RaiseChanged;
            try { _guest.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); } catch { }
            _guest = null;
        }
        Role = PlusLinkRole.None;
    }

    public static string NormalizeDisplayCode(string code)
    {
        code = (code ?? "").Trim();
        return code.StartsWith("D-", StringComparison.OrdinalIgnoreCase)
            ? PlusLink.InviteCodeCodec.HostPrefix + code[2..]
            : code;
    }

    private static bool TryParseIpv6(string text, out IPAddress address, out string message)
    {
        if (!IPAddress.TryParse(text, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetworkV6)
        {
            address = IPAddress.IPv6None;
            message = "当前没有可用的公网 IPv6 地址，Plus 联机暂不可用。";
            return false;
        }
        address = parsed;
        message = "";
        return true;
    }

    private void RaiseChanged() => Changed?.Invoke();

    public void Dispose()
    {
        lock (_sync) StopCore();
        Changed = null;
    }
}
