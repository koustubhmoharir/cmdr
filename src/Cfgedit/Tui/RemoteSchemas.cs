using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;

namespace Cfgedit.Tui;

/// <summary>What the window may do with the remote documents of a host.</summary>
internal enum HostPolicy
{
    /// <summary>Neither the settings nor this session decided: the user is asked once.</summary>
    Ask,

    /// <summary>The documents are fetched.</summary>
    Allow,

    /// <summary>The documents are not fetched: the settings say so, or Not now or Never was chosen in this session.</summary>
    Deny,
}

/// <summary>The outcome of a background fetch or revalidation, as the UI thread receives it.</summary>
/// <param name="Uri">The document.</param>
/// <param name="Revalidation">True for a revalidation of a stale cache entry, which is never shown when it fails.</param>
/// <param name="Changed">True when the document's bytes changed, or the document was fetched for the first time.</param>
/// <param name="Failure">Why the document was not fetched or cached, or null.</param>
internal sealed record RemoteOutcome(Uri Uri, bool Revalidation, bool Changed, string? Failure);

/// <summary>
/// The fetches of remote schema documents, run off the UI thread, and the bookkeeping the window keeps about them. At most
/// <see cref="MaxConcurrent"/> run at once. A fetch writes the cache on its own thread (each URI has one work item at a time, and
/// <see cref="SchemaCache"/> writes each entry through <see cref="AtomicFile"/>), then posts its outcome with the post action, which is the
/// application's <c>Invoke</c>. Everything else here is UI-thread only: the members other than the background work are called on the UI thread.
/// The cache's writes go through the shared atomic file writer, which uses a unique temp file per write, so writes for different URIs do not
/// interfere with each other.
/// <para>
/// Document version. A fetch is started for the <see cref="ConfigDocument"/> instance the window held then. When its outcome is handled, that
/// instance is compared with the one the window holds now (<see cref="Finish"/>). A successful fetch is cached whichever document it was started
/// for, and the schema reloads against the document shown when the reload runs. A failure is shown only for the current document; for an older
/// document it is dropped and the document is fetched again for the one shown.
/// </para>
/// </summary>
internal sealed class RemoteSchemas : IDisposable
{
    /// <summary>The most fetches and revalidations that run at once.</summary>
    public const int MaxConcurrent = 4;

    private readonly SchemaFetcher _fetcher;
    private readonly Action<Action> _post;
    private readonly Func<ConfigDocument> _currentDocument;
    private readonly CancellationTokenSource _cancel = new();
    private readonly SemaphoreSlim _gate = new(MaxConcurrent, MaxConcurrent);
    private readonly Dictionary<string, HostPolicy> _sessionPolicy = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Uri> _pending = [];
    private readonly HashSet<Uri> _started = [];
    private readonly Dictionary<Uri, string> _failed = [];
    private readonly HashSet<Uri> _staleChecked = [];

    /// <summary>Creates the fetches over a fetcher and a cache.</summary>
    /// <param name="fetcher">Fetches the documents. Its owner disposes it.</param>
    /// <param name="cache">Where the fetched documents are stored.</param>
    /// <param name="post">Runs an action on the UI thread (the application's <c>Invoke</c>).</param>
    /// <param name="currentDocument">The document the window shows now, read on the UI thread.</param>
    public RemoteSchemas(SchemaFetcher fetcher, SchemaCache cache, Action<Action> post, Func<ConfigDocument> currentDocument)
    {
        _fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
        Cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _post = post ?? throw new ArgumentNullException(nameof(post));
        _currentDocument = currentDocument ?? throw new ArgumentNullException(nameof(currentDocument));
    }

    /// <summary>The cache the fetched documents are stored in.</summary>
    public SchemaCache Cache { get; }

    /// <summary>
    /// Raised on the UI thread when a fetch or revalidation has been handled. The argument is the message to show, or null. A fetch that
    /// succeeded sets <see cref="ReloadPending"/>, so the schema is loaded again when the window is idle.
    /// </summary>
    public event Action<string?>? Settled;

    /// <summary>True when a finished fetch or a changed revalidation asks for the schema to be loaded again.</summary>
    public bool ReloadPending { get; private set; }

    /// <summary>Returns <see cref="ReloadPending"/> and clears it.</summary>
    public bool TakeReloadPending()
    {
        bool pending = ReloadPending;
        ReloadPending = false;
        return pending;
    }

    /// <summary>The number of fetches and revalidations running.</summary>
    public int PendingCount => _pending.Count;

    /// <summary>True while a fetch or revalidation of <paramref name="uri"/> runs.</summary>
    public bool IsPending(Uri uri) => _pending.Contains(uri);

    /// <summary>True when a fetch of <paramref name="uri"/> was started in this session and its result was not dropped.</summary>
    public bool HasStarted(Uri uri) => _started.Contains(uri);

    /// <summary>True when a fetch of <paramref name="uri"/> failed for the document shown, and is not tried again unless <see cref="ForgetFailures"/> runs.</summary>
    public bool HasFailed(Uri uri) => _failed.ContainsKey(uri);

    /// <summary>The decision the user made for a host in this session, or null when there is none.</summary>
    public HostPolicy? SessionPolicy(string host) => _sessionPolicy.TryGetValue(host, out HostPolicy policy) ? policy : null;

    /// <summary>Records the decision the user made for a host, for the rest of the session.</summary>
    public void SetSessionPolicy(string host, HostPolicy policy) => _sessionPolicy[host] = policy;

    /// <summary>Lets the failed fetches be tried again (the picker does this, so that the user can retry with Ctrl+K).</summary>
    public void ForgetFailures()
    {
        foreach (Uri uri in _failed.Keys)
        {
            _started.Remove(uri);
        }

        _failed.Clear();
    }

    /// <summary>True the first time it is asked for <paramref name="root"/>: the stale check of a cached schema runs once per session.</summary>
    public bool FirstStaleCheck(Uri root) => _staleChecked.Add(root);

    /// <summary>Starts the fetch of a document that is not in the cache, for the document the window shows.</summary>
    /// <param name="uri">The document.</param>
    /// <param name="started">The document the window shows now.</param>
    public void StartFetch(Uri uri, ConfigDocument started)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(started);
        _started.Add(uri);
        Start(uri, stale: null, started);
    }

    /// <summary>Starts the revalidation of a stale cache entry: a conditional request whose answer may be the same entry.</summary>
    /// <param name="uri">The document.</param>
    /// <param name="stale">The cache entry, which is stale.</param>
    public void StartRevalidation(Uri uri, CachedEntry stale)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(stale);
        Start(uri, stale, _currentDocument());
    }

    /// <summary>Cancels every fetch that runs: their outcomes are not posted. Called when the window stops.</summary>
    public void Cancel() => _cancel.Cancel();

    /// <summary>Cancels the fetches that run.</summary>
    public void Dispose() => _cancel.Cancel();

    private void Start(Uri uri, CachedEntry? stale, ConfigDocument started)
    {
        _pending.Add(uri);
        CancellationToken token = _cancel.Token;
        _ = Task.Run(() => RunAsync(uri, stale, started, token));
    }

    // The background half of a fetch: the fetch, then the cache write (or the touch of a 304), then the post. Never throws; a cancelled
    // fetch posts nothing.
    private async Task RunAsync(Uri uri, CachedEntry? stale, ConfigDocument started, CancellationToken token)
    {
        RemoteOutcome outcome;
        try
        {
            await _gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                FetchResult result = await _fetcher.FetchAsync(uri, stale, token).ConfigureAwait(false);
                outcome = Settle(uri, stale, result);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // The fetcher reports network problems as a failure, so this is a bug or an I/O error: it is shown, not left pending.
            outcome = new RemoteOutcome(uri, stale is not null, false, $"the schema cannot be fetched: {ex.Message}");
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            _post(() => Finish(uri, outcome, started));
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // The application stopped while the outcome was being posted: nothing is shown any more.
        }
    }

    // Writes the cache for a fetched document (background thread). A 304 touches the entry; a failed touch leaves it stale, which is harmless.
    private RemoteOutcome Settle(Uri uri, CachedEntry? stale, FetchResult result)
    {
        bool revalidation = stale is not null;
        switch (result)
        {
            case FetchResult.Fetched fetched:
            {
                bool changed = stale is null || !fetched.Body.AsSpan().SequenceEqual(stale.Bytes);
                string? error = Cache.Write(uri, fetched.Body, fetched.ETag, fetched.LastModified);
                return new RemoteOutcome(uri, revalidation, changed, error);
            }

            case FetchResult.NotModified:
                Cache.Touch(uri);
                return new RemoteOutcome(uri, Revalidation: true, Changed: false, Failure: null);

            case FetchResult.Failed failed:
                return new RemoteOutcome(uri, revalidation, Changed: false, failed.Message);

            default:
                throw new InvalidOperationException("Unknown fetch result: " + result.GetType().Name);
        }
    }

    // The UI thread's half: the bookkeeping, then the message (a failure for the current document only) through Settled.
    private void Finish(Uri uri, RemoteOutcome outcome, ConfigDocument started)
    {
        _pending.Remove(uri);
        if (outcome.Revalidation)
        {
            if (outcome.Changed)
            {
                ReloadPending = true;
            }

            Settled?.Invoke(null);
            return;
        }

        if (outcome.Failure is null)
        {
            ReloadPending = true;
            Settled?.Invoke(null);
            return;
        }

        if (ReferenceEquals(started, _currentDocument()))
        {
            _failed[uri] = outcome.Failure;
            Settled?.Invoke($"schema {uri.AbsoluteUri}: {outcome.Failure}");
            return;
        }

        // A failure for a document that is no longer shown: dropped. The document is fetched again for the one shown.
        _started.Remove(uri);
        Settled?.Invoke(null);
    }
}
