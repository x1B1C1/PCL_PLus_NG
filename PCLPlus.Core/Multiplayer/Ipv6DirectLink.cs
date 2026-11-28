using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using PCLPlus.Core.Diagnostics;

namespace PCLPlus.Core.Multiplayer;

/// <summary>一条联机通道的运行状态。</summary>
public enum MultiplayerState
{
    /// <summary>组件缺失或网络不具备条件，暂不可用。</summary>
    NotInstalled,

    /// <summary>条件具备，可以启动。</summary>
    Ready,

    /// <summary>正在运行，等待或已接入对端。</summary>
    Running,

    /// <summary>运行异常，需要修复。</summary>
    Broken
}

/// <summary>
/// IPv6 直连会话：在本机公网 IPv6 上监听一个端口，把 [地址]:端口 交给对端直连。
/// 不依赖中转服务器，与陶瓦联机是两套独立实现；生命周期、异常与状态都由本类自行维护。
/// </summary>
public sealed class Ipv6DirectLink : IDisposable
{
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<TcpClient, byte> _clients = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cancellation;

    /// <summary>状态变化通知，UI 只订阅这一个事件刷新卡片。</summary>
    public event Action? Changed;

    public MultiplayerState State { get; private set; } = MultiplayerState.Ready;

    /// <summary>运行时的直连地址，形如 [2408:...]:25566。</summary>
    public string? Endpoint { get; private set; }

    public int Port { get; private set; }

    public int PeerCount => _clients.Count;

    public Ipv6Availability Availability { get; private set; } = new(false, null, "尚未检测网络。");

    /// <summary>供卡片直接展示的一行中文状态。</summary>
    public string StatusText => State switch
    {
        MultiplayerState.Running => PeerCount > 0
            ? $"正在运行 · {PeerCount} 个连接 · {Endpoint}"
            : $"正在运行 · 等待连接 · {Endpoint}",
        MultiplayerState.Broken => "运行异常，请停止后重新启动。",
        MultiplayerState.NotInstalled => Availability.Detail,
        _ => Availability.Available ? "已就绪，可以开始联机" : Availability.Detail
    };

    public Ipv6Availability RefreshAvailability()
    {
        Availability = Ipv6Probe.Probe();
        if (State != MultiplayerState.Running)
            State = Availability.Available ? MultiplayerState.Ready : MultiplayerState.NotInstalled;

        RaiseChanged();
        return Availability;
    }

    /// <summary>在指定端口启动 IPv6 直连。失败时抛出带中文说明的异常，由调用方展示。</summary>
    public Task<string> StartAsync(int port, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_listener is not null && Endpoint is not null)
                return Task.FromResult(Endpoint);

            Availability = Ipv6Probe.Probe();
            if (!Availability.Available)
            {
                State = MultiplayerState.NotInstalled;
                RaiseChanged();
                throw new InvalidOperationException(Availability.Detail);
            }

            if (port is < 1024 or > 65535)
                throw new ArgumentOutOfRangeException(nameof(port), "端口需在 1024 到 65535 之间。");

            TcpListener listener = new(IPAddress.IPv6Any, port);
            try
            {
                listener.Server.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, true);
                listener.Start();
            }
            catch (SocketException ex)
            {
                listener.Stop();
                State = MultiplayerState.Broken;
                RaiseChanged();
                throw new InvalidOperationException($"无法在端口 {port} 上启动 IPv6 直连，端口可能已被占用。", ex);
            }

            _listener = listener;
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Endpoint = $"[{Availability.Address}]:{Port}";
            State = MultiplayerState.Running;

            _ = Task.Run(() => AcceptLoopAsync(listener, _cancellation.Token));
            PlusLog.Success("联机", $"IPv6 直连已启动：{Endpoint}");
            RaiseChanged();
            return Task.FromResult(Endpoint);
        }
    }

    /// <summary>停止监听并断开所有对端，状态回到就绪或不可用。</summary>
    public Task StopAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? cancellation;
        lock (_gate)
        {
            listener = _listener;
            cancellation = _cancellation;
            _listener = null;
            _cancellation = null;
        }

        if (listener is null) return Task.CompletedTask;

        try
        {
            cancellation?.Cancel();
            listener.Stop();
        }
        catch (Exception ex)
        {
            PlusLog.Debug("联机", "停止监听时出现异常：" + ex.Message);
        }

        foreach (TcpClient client in _clients.Keys)
        {
            try
            {
                client.Dispose();
            }
            catch
            {
                // 断开阶段的异常无需向上抛出。
            }
        }

        _clients.Clear();
        cancellation?.Dispose();

        lock (_gate)
        {
            Endpoint = null;
            State = Availability.Available ? MultiplayerState.Ready : MultiplayerState.NotInstalled;
        }

        PlusLog.Info("联机", "IPv6 直连已停止。");
        RaiseChanged();
        return Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                if (token.IsCancellationRequested) break;
                PlusLog.Warning("联机", "接入连接失败：" + ex.SocketErrorCode);
                continue;
            }

            _clients.TryAdd(client, 0);
            PlusLog.Info("联机", "有对端接入 IPv6 直连。");
            RaiseChanged();
            _ = Task.Run(() => MonitorAsync(client, token), CancellationToken.None);
        }
    }

    private async Task MonitorAsync(TcpClient client, CancellationToken token)
    {
        byte[] buffer = new byte[256];
        try
        {
            NetworkStream stream = client.GetStream();
            while (!token.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read <= 0) break;
            }
        }
        catch (Exception ex)
        {
            PlusLog.Debug("联机", "连接已断开：" + ex.GetType().Name);
        }
        finally
        {
            _clients.TryRemove(client, out _);
            client.Dispose();
            RaiseChanged();
        }
    }

    private void RaiseChanged() => Changed?.Invoke();

    public void Dispose()
    {
        StopAsync().GetAwaiter().GetResult();
    }
}
