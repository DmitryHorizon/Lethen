namespace Lethen.App.Services;

internal sealed record ReleaseCheckResult(ReleaseNotice? Release,DateTimeOffset? RetryAt=null);

// Manual and background checks both call this on the app dispatcher.
internal sealed class ReleaseCheck(Func<CancellationToken,Task<ReleaseNotice?>> fetch,CancellationToken lifetime,
    TimeProvider clock,Action<ReleaseCheckResult>? completed=null)
{
    private Task<ReleaseCheckResult>? _request;
    private int _backoffMinutes=1;
    internal ReleaseCheckResult? LastResult {get;private set;}

    internal Task<ReleaseCheckResult> CheckAsync(CancellationToken waiter)
    {
        waiter.ThrowIfCancellationRequested();
        if(LastResult is {RetryAt:{} retryAt} cached&&retryAt>clock.GetUtcNow())return Task.FromResult(cached);
        if(_request is not {IsCompleted:false})_request=FetchAsync();
        // Closing Settings cancels its wait, while the app can still receive the shared result.
        return _request.WaitAsync(waiter);
    }

    private async Task<ReleaseCheckResult> FetchAsync()
    {
        ReleaseCheckResult result;
        try
        {
            var release=await fetch(lifetime);
            _backoffMinutes=1;
            result=new(release);
        }
        catch(ReleaseRateLimitException limit)
        {
            var now=clock.GetUtcNow();
            DateTimeOffset retryAt;
            if(limit.RetryAt is {} provided&&provided>now)retryAt=provided;
            else
            {
                retryAt=now.AddMinutes(_backoffMinutes);
                _backoffMinutes=Math.Min(_backoffMinutes*2,60);
            }
            result=new(LastResult?.Release,retryAt);
        }
        LastResult=result;
        completed?.Invoke(result);
        return result;
    }
}
