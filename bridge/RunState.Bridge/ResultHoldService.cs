namespace RunState.Bridge;

/// <summary>
/// After OK or Fail, return the lamp to Idle after a hold period so the
/// result is visible but does not stick forever until the next run.
/// </summary>
public sealed class ResultHoldService : IDisposable
{
    readonly StatusLock _lock;
    readonly SerialDevice _device;
    readonly int _holdMs;
    readonly object _gate = new();
    CancellationTokenSource? _cts;

    public ResultHoldService(StatusLock statusLock, SerialDevice device, int holdSeconds)
    {
        _lock = statusLock;
        _device = device;
        _holdMs = Math.Max(1, holdSeconds) * 1000;
    }

    public int HoldSeconds => _holdMs / 1000;

    /// <summary>Call after a successful /status apply (ok/fail arms the timer; other states clear it).</summary>
    public void OnStateApplied(string state)
    {
        lock (_gate)
        {
            CancelUnlocked();
            if (state is not ("ok" or "fail"))
                return;

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => HoldThenIdleAsync(token));
        }
    }

    /// <summary>
    /// Re-arm if Bridge still shows ok/fail with no live timer (e.g. after a failed
    /// serial send cancelled the previous hold, or after reconnect).
    /// </summary>
    public void EnsureArmed()
    {
        lock (_gate)
        {
            if (_cts is not null)
                return;
            if (_lock.State is not ("ok" or "fail"))
                return;

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => HoldThenIdleAsync(token));
        }
    }

    async Task HoldThenIdleAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(_holdMs, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested)
            return;

        // Do not hold _gate across serial I/O (deadlock with /status TrySend).
        string? applied = null;
        lock (_gate)
        {
            if (token.IsCancellationRequested)
                return;
            if (_lock.State is not ("ok" or "fail"))
                return;
            if (!_lock.TryApply("bridge", "idle"))
                return;
            _device.ReplayState = "idle";
            applied = "idle";
            // Drop CTS so EnsureArmed can re-arm if IDLE send fails and state is restored.
            _cts?.Dispose();
            _cts = null;
        }

        if (applied is null)
            return;

        if (!_device.TrySend(SerialDevice.ToSerial("idle")))
        {
            // ESP did not get IDLE — keep Bridge state in sync with lamp if still disconnected;
            // when link returns, ReplayState (idle) is pushed on open.
        }
    }

    public void Cancel()
    {
        lock (_gate) CancelUnlocked();
    }

    void CancelUnlocked()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose() => Cancel();
}
