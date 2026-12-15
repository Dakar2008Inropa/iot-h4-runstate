using System.Management;

namespace RunState.Bridge;

/// <summary>
/// Thin PnP create/delete watcher. Callback must only wake the reconnect loop —
/// do not open serial ports here.
/// </summary>
public sealed class UsbArrivalWatcher : IDisposable
{
    readonly Action _onChange;
    ManagementEventWatcher? _create;
    ManagementEventWatcher? _delete;

    public UsbArrivalWatcher(Action onChange) => _onChange = onChange;

    public void Start()
    {
        try
        {
            // Device arrival/removal (covers USB COM attach/detach on most systems).
            _create = new ManagementEventWatcher(
                new WqlEventQuery("SELECT * FROM __InstanceCreationEvent WITHIN 2 WHERE TargetInstance ISA 'Win32_PnPEntity'"));
            _delete = new ManagementEventWatcher(
                new WqlEventQuery("SELECT * FROM __InstanceDeletionEvent WITHIN 2 WHERE TargetInstance ISA 'Win32_PnPEntity'"));
            _create.EventArrived += (_, _) => _onChange();
            _delete.EventArrived += (_, _) => _onChange();
            _create.Start();
            _delete.Start();
        }
        catch
        {
            DisposeWatchers();
            // Fallback: SerialDevice 5 s loop still runs.
        }
    }

    public void Dispose() => DisposeWatchers();

    void DisposeWatchers()
    {
        try { _create?.Stop(); } catch { /* ignore */ }
        try { _delete?.Stop(); } catch { /* ignore */ }
        _create?.Dispose();
        _delete?.Dispose();
        _create = null;
        _delete = null;
    }
}
