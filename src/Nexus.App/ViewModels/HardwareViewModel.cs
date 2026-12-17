using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nexus.App.ViewModels;

public abstract class HardwareViewModel : ObservableObject
{
    private string status = "Reading Windows hardware…";
    private CancellationTokenSource? read;
    private Task? pending;
    public string Status { get => status; protected set => SetProperty(ref status, value); }
    public IAsyncRelayCommand Refresh { get; }

    protected HardwareViewModel() => Refresh = new AsyncRelayCommand(RefreshAsync);

    protected abstract Task ReadAsync(CancellationToken token);

    public void Stop() => read?.Cancel();

    public async Task RefreshAsync()
    {
        Stop();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        read = cancel;
        try
        {
            Status = "Reading Windows hardware…";
            // A native call may outlast cancellation. Never queue unlimited retries behind it.
            if (pending is { IsCompleted: false })
                await pending.WaitAsync(cancel.Token).ConfigureAwait(
                    ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            cancel.Token.ThrowIfCancellationRequested();
            pending = ReadAsync(cancel.Token);
            await pending.WaitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            if (read == cancel) Status = "Refresh stopped or timed out. Previous readings may be stale.";
        }
        catch (Exception ex)
        {
            if (read == cancel) Status = ex is UnauthorizedAccessException
                ? "Windows denied access. Previous readings may be stale."
                : "Unable to refresh. Previous readings may be stale. Try again.";
        }
        finally
        {
            if (read == cancel) read = null;
        }
    }
}
