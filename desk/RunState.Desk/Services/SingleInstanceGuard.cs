using System.IO;
using System.IO.Pipes;

namespace RunState.Desk.Services;

/// <summary>
/// Mutex + named pipe — same pattern as DevBuildRunner / ATRunner.
/// Second launch signals the first instance to activate, then exits.
/// </summary>
internal sealed class SingleInstanceGuard : IDisposable
{
    const string MutexName = @"Local\RunStateDesk_SingleInstance";
    const string PipeName = "RunStateDesk_SingleInstance";

    Mutex? _mutex;
    CancellationTokenSource? _cts;

    public event Action? ActivationRequested;

    public bool TryAcquire()
    {
        _mutex = new Mutex(true, MutexName, out var createdNew);

        if (!createdNew)
        {
            SignalExistingInstance();
            return false;
        }

        StartPipeListener();
        return true;
    }

    static void SignalExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeout: 3000);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.Write("ACTIVATE");
        }
        catch
        {
            // Best effort; peer may be shutting down.
        }
    }

    void StartPipeListener()
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => ListenForActivationAsync(token), token);
    }

    async Task ListenForActivationAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(token).ConfigureAwait(false);

                using var reader = new StreamReader(server);
                var message = await reader.ReadToEndAsync(token).ConfigureAwait(false);

                if (message == "ACTIVATE")
                    ActivationRequested?.Invoke();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(250, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        if (_mutex is not null)
        {
            try { _mutex.ReleaseMutex(); }
            catch { /* already released */ }
            _mutex.Dispose();
            _mutex = null;
        }
    }
}
