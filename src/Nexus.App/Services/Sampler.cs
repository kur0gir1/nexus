using Microsoft.UI.Dispatching;
using Nexus.App.Interop;

namespace Nexus.App.Services;

// Await delivery to bound the queue even when the UI is busy.
internal sealed class Sampler(DispatcherQueue dispatcher, Preferences preferences,
    Action<SystemSample?, string?> deliver)
{
    private readonly CancellationTokenSource stop = new();
    private Task? worker;
    public bool Background { get; set; }

    public void Start() => worker ??= Task.Run(async () =>
    {
        var token = stop.Token;
        try
        {
            using var engine = new NativeEngine();
            int failures = 0;
            while (!token.IsCancellationRequested)
            {
                var began = Environment.TickCount64;
                SystemSample? sample = null;
                string? error = null;
                try
                {
                    sample = engine.Sample();
                    failures = 0;
                }
                catch (Exception ex)
                {
                    failures = Math.Min(5, failures + 1);
                    error = ex is InvalidOperationException ? ex.Message : "System readings unavailable. Retrying…";
                }
                var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!dispatcher.TryEnqueue(() =>
                {
                    if (!token.IsCancellationRequested) deliver(sample, error);
                    delivered.TrySetResult();
                })) break;
                await delivered.Task.WaitAsync(token);
                int seconds = Math.Max(Background ? 15 : preferences.RefreshSeconds, 1 << failures);
                var elapsed = Environment.TickCount64 - began;
                await Task.Delay((int)Math.Max(100, seconds * 1000 - elapsed), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            dispatcher.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested)
                    deliver(null, ex is InvalidOperationException ? ex.Message : "Native engine unavailable. Reinstall NEXUS.");
            });
        }
    });

    public async Task StopAsync()
    {
        stop.Cancel();
        if (worker is not null) await worker;
        stop.Dispose();
    }
}
