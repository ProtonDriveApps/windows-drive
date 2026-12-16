namespace Proton.Drive.Shared.Threading;

public class CancellationHandle
{
    private volatile CancellationTokenSource _tokenSource = new();

    public CancellationToken Token => _tokenSource.Token;

    public void Cancel()
    {
        // Not disposed: a concurrent Token read may still reach it, and once cancelled it holds nothing that needs disposing.
        Interlocked.Exchange(ref _tokenSource, new CancellationTokenSource()).Cancel();
    }
}
