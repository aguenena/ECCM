namespace Eccm.Web.Services;

/// <summary>The bottom toast of the mockup ("Sent for verification ...").</summary>
public sealed class Toaster
{
    public string? Message { get; private set; }
    public bool IsError { get; private set; }
    public event Action? Changed;
    private CancellationTokenSource? _cts;

    public void Show(string message, bool error = false)
    {
        Message = message;
        IsError = error;
        Changed?.Invoke();
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Delay(error ? 6000 : 3600, token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            Message = null;
            Changed?.Invoke();
        }, TaskScheduler.Default);
    }
}
