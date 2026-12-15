namespace RunState.Bridge;

/// <summary>
/// Exclusive lock for /status. No I/O — only who owns the device while running.
/// Rule: free → anyone; running takes lock; owner ok/fail/idle releases;
/// manual/bridge + idle always releases; other source while busy → reject.
/// Thread-safe (HTTP + result-hold timer).
/// </summary>
public class StatusLock
{
    readonly object _gate = new();
    string? _owner;
    string _state = "idle";

    public string? Owner
    {
        get { lock (_gate) return _owner; }
    }

    public string State
    {
        get { lock (_gate) return _state; }
    }

    public bool Busy
    {
        get { lock (_gate) return _owner != null; }
    }

    /// <returns>true = allow (204), false = busy (409)</returns>
    public bool TryApply(string source, string state)
    {
        lock (_gate)
        {
            if (_owner is null)
            {
                if (state == "running")
                    _owner = source;
                _state = state;
                return true;
            }

            if (source == _owner)
            {
                if (state is "ok" or "fail" or "idle")
                    _owner = null;
                _state = state;
                return true;
            }

            // Operator / Bridge auto-idle override
            if ((source == "manual" || source == "bridge") && state == "idle")
            {
                _owner = null;
                _state = "idle";
                return true;
            }

            return false;
        }
    }
}
