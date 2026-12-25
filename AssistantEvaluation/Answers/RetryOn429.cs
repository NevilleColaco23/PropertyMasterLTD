using PropertyMaster.Application.Assistant;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>How long to wait after a 429: the server's Retry-After when it gives one, else 5 s doubling to at most 60 s.</summary>
public static class RetryDelay
{
    public const int MaxRetries = 5;
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(90);

    public static TimeSpan For(int retry, TimeSpan? serverSays)
    {
        if (serverSays is { } s && s > TimeSpan.Zero) return s > Longest ? Longest : s;
        return TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Max(0, retry))));
    }
}

/// <summary>
/// Under the chat and judge HTTP clients: counts every request sent to Azure, and on a 429 waits and sends the request
/// again (up to <see cref="RetryDelay.MaxRetries"/> times). Each attempt gets its own timeout, so the waits do not count.
/// </summary>
public sealed class RetryOn429Handler : DelegatingHandler
{
    private readonly string _name;
    private readonly TimeSpan _attemptTimeout;
    private readonly Action<string> _log;
    private int _requests, _retries;

    public RetryOn429Handler(string name, TimeSpan attemptTimeout, Action<string> log) : base(new HttpClientHandler())
    {
        _name = name;
        _attemptTimeout = attemptTimeout;
        _log = log;
    }

    public int Requests => _requests;
    public int Retries => _retries;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // A request message can be sent only once, so keep the body to build a fresh copy for each retry
        var body = request.Content == null ? null : await request.Content.ReadAsByteArrayAsync(ct);
        for (var retry = 0; ; retry++)
        {
            var message = retry == 0 ? WithBody(request, body) : Copy(request, body);
            Interlocked.Increment(ref _requests);
            HttpResponseMessage response;
            using (var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                attempt.CancelAfter(_attemptTimeout);
                try { response = await base.SendAsync(message, attempt.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"{_name}: no answer from Azure within {_attemptTimeout.TotalSeconds:0} s."); }
            }
            if ((int)response.StatusCode != 429 || retry >= RetryDelay.MaxRetries) return response;

            var wait = RetryDelay.For(retry, ServerDelay(response));
            response.Dispose();
            Interlocked.Increment(ref _retries);
            _log($"  {_name}: Azure said 429 (too many requests), waiting {wait.TotalSeconds:0} s, retry {retry + 1} of {RetryDelay.MaxRetries}");
            await Task.Delay(wait, ct);
        }
    }

    private static TimeSpan? ServerDelay(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("retry-after-ms", out var ms) && double.TryParse(ms.FirstOrDefault(), out var millis))
            return TimeSpan.FromMilliseconds(millis);
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta) return delta;
        if (retryAfter?.Date is { } date) return date - DateTimeOffset.UtcNow;
        return null;
    }

    private static HttpRequestMessage WithBody(HttpRequestMessage request, byte[]? body)
    {
        if (body != null) request.Content = CopyContent(request.Content!, body);
        return request;
    }

    private static HttpRequestMessage Copy(HttpRequestMessage request, byte[]? body)
    {
        var copy = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version, VersionPolicy = request.VersionPolicy };
        foreach (var h in request.Headers) copy.Headers.TryAddWithoutValidation(h.Key, h.Value);
        if (body != null) copy.Content = CopyContent(request.Content!, body);
        return copy;
    }

    private static HttpContent CopyContent(HttpContent original, byte[] body)
    {
        var content = new ByteArrayContent(body);
        foreach (var h in original.Headers) content.Headers.TryAddWithoutValidation(h.Key, h.Value);
        return content;
    }
}

/// <summary>
/// Wraps the real embedding service (which builds its own Azure client): counts requests, and when Azure stays busy (429)
/// after the SDK's own retries, waits and tries again instead of failing the question.
/// </summary>
public sealed class RetryingEmbeddingService : IEmbeddingService
{
    private readonly IEmbeddingService _inner;
    private readonly Action<string> _log;
    private int _requests, _retries;

    public RetryingEmbeddingService(IEmbeddingService inner, Action<string> log)
    {
        _inner = inner;
        _log = log;
    }

    public int Requests => _requests;
    public int Retries => _retries;
    public bool IsConfigured => _inner.IsConfigured;
    public string NotConfiguredReason => _inner.NotConfiguredReason;
    public string ModelName => _inner.ModelName;

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        for (var retry = 0; ; retry++)
        {
            Interlocked.Increment(ref _requests);
            try
            {
                return await _inner.EmbedAsync(texts, ct);
            }
            catch (AssistantProviderException ex) when (ex.Failure == AssistantProviderFailure.Busy && retry < RetryDelay.MaxRetries)
            {
                var wait = RetryDelay.For(retry + 1, null);
                Interlocked.Increment(ref _retries);
                _log($"  embeddings: Azure said 429 (too many requests), waiting {wait.TotalSeconds:0} s, retry {retry + 1} of {RetryDelay.MaxRetries}");
                await Task.Delay(wait, ct);
            }
        }
    }
}
