namespace PCLPlus.Core.Multiplayer;

/// <summary>
/// 联机互斥闸门：同一时间只允许一套联机方案运行，避免陶瓦联机与 IPv6 直连同时占端口互相打架。
/// 只负责占用标记，不关心具体实现。
/// </summary>
public sealed class MultiplayerGate
{
    private readonly object _gate = new();
    private string? _owner;

    /// <summary>当前占用方名称；空闲时为 null。</summary>
    public string? Owner
    {
        get
        {
            lock (_gate) return _owner;
        }
    }

    public bool IsBusy => Owner is not null;

    /// <summary>尝试占用。被其他方案占用时返回 false，并给出可直接展示的中文原因。</summary>
    public bool TryAcquire(string owner, out string message)
    {
        lock (_gate)
        {
            if (_owner is null || string.Equals(_owner, owner, StringComparison.Ordinal))
            {
                _owner = owner;
                message = string.Empty;
                return true;
            }

            message = $"{_owner}正在运行，请先停止后再启动{owner}。";
            return false;
        }
    }

    /// <summary>释放占用；只有占用方自己可以释放。</summary>
    public void Release(string owner)
    {
        lock (_gate)
        {
            if (string.Equals(_owner, owner, StringComparison.Ordinal)) _owner = null;
        }
    }
}
