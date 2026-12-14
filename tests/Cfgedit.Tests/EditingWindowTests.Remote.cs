using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

/// <summary>
/// Remote schemas in the window (S6): the question for a host with no decision (Fetch, Not now, Never for this host), the fetches off the UI
/// thread and their outcomes posted back, the reload and the marks, the title while a fetch runs, one message for a failure, the retry with
/// Ctrl+K, the question waiting for an idle window, a fetch that finishes after the document changed, a second round for a $ref, the quit
/// while a fetch runs, and the revalidation of a stale cache entry. No test uses the network: the fetcher runs over a fake handler, and the
/// cache and the settings are temp files.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string RemoteHost = "example.test";
    private const string RemoteSchemaUri = "https://example.test/app.schema.json";
    private const string RemoteDocument = "{\n  \"$schema\": \"https://example.test/app.schema.json\",\n  \"port\": 70000\n}";
    private const string FetchQuestion = "Fetch the schema from example.test?";
    private const string NotAllowedMessage = "example.test is not allowed (Ctrl+K to choose another schema)";
    private const string NotFoundMessage = "schema https://example.test/app.schema.json: HTTP 404 Not Found";
    private const string FetchingTitle = "schema: fetching";
    private const string FetchQuestionTitle = MainWindow.FetchQuestionTitle;

    // The schema of the remote document, without the maximum: a port of 70000 is fine under it.
    private const string LooseSchema = "{\"type\":\"object\",\"properties\":{\"port\":{\"type\":\"integer\"}}}";

    private static readonly TimeSpan RemoteWaitLimit = TimeSpan.FromSeconds(10);

    // ----- Fetch on a question -----

    [Fact]
    public void An_unknown_host_is_asked_and_Enter_fetches_the_schema_and_the_marks_and_the_name_appear()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var handler = new FakeHandler(_ => Json(AppSchema));
        RemoteEnv env = RemoteSetup(file);
        string question = string.Empty;

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), v =>
                {
                    question = MessageOf(v);
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                }, null);
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (app, w) =>
            {
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the fetch to finish");
                w.CheckRemoteSchemas();
            });

        Assert.Equal(FetchQuestion, question);
        Assert.Equal(new[] { RemoteSchemaUri }, handler.Requests);
        Assert.Contains("[jsonc] schema: app ✗ 1", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.Equal(RemoteHostDecision.Allow, CfgeditSettings.Load(env.SettingsPath).RemoteHosts[RemoteHost]);

        // The "not in the cache" message from before the fetch is gone once the schema is in.
        Assert.DoesNotContain(
            Enumerable.Range(0, 24).Select(row => session.Screens[^1].Text(row)),
            line => line.Contains("not in the cache", StringComparison.Ordinal));
    }

    [Fact]
    public void While_a_fetch_runs_the_detail_line_says_fetching()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new FakeHandler((_, token) => gate.Task.WaitAsync(token));
        RemoteEnv env = RemoteSetup(file);

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), _ => { }, "Fetch");
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (app, w) =>
            {
                gate.SetResult(Json(AppSchema));
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the fetch to finish");
                w.CheckRemoteSchemas();
            });

        Assert.Contains(FetchingTitle, session.Screens[1].Text(22), StringComparison.Ordinal);
        Assert.Contains("[jsonc] schema: app ✗ 1", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void Never_for_this_host_writes_deny_to_the_settings_and_says_so_and_nothing_is_fetched()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var handler = new FakeHandler(_ => Json(AppSchema));
        RemoteEnv env = RemoteSetup(file);

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), null, "Never for this host");
                w.CheckRemoteSchemas();
                prompt.Finish();
            });

        Assert.Empty(handler.Requests);
        Assert.Equal(NotAllowedMessage, Head(session.Screens[^1].Text(22), NotAllowedMessage));
        Assert.Contains("schema: unavailable", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.Equal(RemoteHostDecision.Deny, CfgeditSettings.Load(env.SettingsPath).RemoteHosts[RemoteHost]);
        Assert.Contains("\"example.test\": \"deny\"", File.ReadAllText(env.SettingsPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Not_now_says_the_host_is_not_allowed_and_does_not_ask_again_this_session()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var handler = new FakeHandler(_ => Json(AppSchema));
        RemoteEnv env = RemoteSetup(file);
        var asked = new List<string>();

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), v => asked.Add(MessageOf(v)), "Not now");
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (app, w) =>
            {
                using var again = new DialogWatch(app, "no second question", IsDialogTitled(FetchQuestionTitle), v => asked.Add(MessageOf(v)), "Not now");
                w.CheckRemoteSchemas();
                again.Finish(expectOpened: false);
            });

        Assert.Single(asked);
        Assert.Empty(handler.Requests);
        Assert.Equal(NotAllowedMessage, Head(session.Screens[1].Text(22), NotAllowedMessage));
        Assert.False(File.Exists(env.SettingsPath), "Not now writes nothing to the settings.");
    }

    [Fact]
    public void A_host_denied_in_the_settings_is_not_fetched_and_is_not_asked_and_is_named_once()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var handler = new FakeHandler(_ => Json(AppSchema));
        RemoteEnv env = RemoteSetup(file, hostDecision: "deny");

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "no question", IsDialogTitled(FetchQuestionTitle), null, null);
                w.CheckRemoteSchemas();
                prompt.Finish(expectOpened: false);
            });

        Assert.Empty(handler.Requests);
        Assert.Equal(NotAllowedMessage, Head(session.Screens[0].Text(22), NotAllowedMessage));
        Assert.Contains("schema: unavailable", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void An_allowed_host_is_fetched_without_a_question()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var handler = new FakeHandler(_ => Json(AppSchema));
        RemoteEnv env = RemoteSetup(file, hostDecision: "allow");

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "no question", IsDialogTitled(FetchQuestionTitle), null, null);
                w.CheckRemoteSchemas();
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the fetch to finish");
                w.CheckRemoteSchemas();
                prompt.Finish(expectOpened: false);
            });

        Assert.Equal(new[] { RemoteSchemaUri }, handler.Requests);
        Assert.Contains("[jsonc] schema: app ✗ 1", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void The_question_waits_while_an_inline_editor_is_open_and_comes_after_it_closes()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var handler = new FakeHandler(_ => Json(AppSchema));
        RemoteEnv env = RemoteSetup(file);
        string question = string.Empty;

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter);
                using var early = new DialogWatch(app, "no question while editing", IsDialogTitled(FetchQuestionTitle), null, "Not now");
                w.CheckRemoteSchemas();
                early.Finish(expectOpened: false);
            },
            (app, w) =>
            {
                Keys(w, Key.Esc);
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), v => question = MessageOf(v), "Not now");
                w.CheckRemoteSchemas();
                prompt.Finish();
            });

        Assert.Equal(FetchQuestion, question);
        Assert.Empty(handler.Requests);
    }

    // ----- Rounds, failures and retries -----

    [Fact]
    public void A_ref_to_a_second_remote_document_is_fetched_in_a_second_round()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        const string portUri = "https://example.test/port.json";
        var handler = new FakeHandler(request => request.RequestUri!.AbsoluteUri == portUri
            ? Json("{\"type\":\"integer\",\"maximum\":65535}")
            : Json("{\"type\":\"object\",\"properties\":{\"port\":{\"$ref\":\"" + portUri + "\"}}}"));
        RemoteEnv env = RemoteSetup(file);

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), null, "Fetch");
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (app, w) =>
            {
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the first fetch to finish");
                w.CheckRemoteSchemas();
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the second fetch to finish");
                w.CheckRemoteSchemas();
            });

        Assert.Equal(new[] { RemoteSchemaUri, portUri }, handler.Requests);
        Assert.Contains("[jsonc] schema: app ✗ 1", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void A_failing_fetch_shows_its_message_once_and_Ctrl_K_tries_it_again()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        RemoteEnv env = RemoteSetup(file);

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), null, "Fetch");
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (app, w) =>
            {
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the fetch to finish");
                w.CheckRemoteSchemas();
            },
            (_, w) => w.CheckRemoteSchemas(),
            (app, w) =>
            {
                using var picker = new DialogWatch(app, "the picker", IsPicker, view => view.NewKeyDownEvent(Key.Esc), null);
                Keys(w, Key.K.WithCtrl);
                picker.Finish();
            },
            (app, w) =>
            {
                // The retry is fetched once the window is idle again, and it fails again: its message is shown again.
                w.CheckRemoteSchemas();
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the retry to finish");
                w.CheckRemoteSchemas();
            });

        Assert.Equal(NotFoundMessage, Head(session.Screens[2].Text(22), NotFoundMessage));
        Assert.Equal(new[] { RemoteSchemaUri, RemoteSchemaUri }, handler.Requests);
        Assert.Equal(NotFoundMessage, Head(session.Screens[^1].Text(22), NotFoundMessage));
        Assert.Contains("schema: unavailable", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void A_fetch_that_finishes_after_the_document_changed_is_cached_and_the_schema_reloads_for_the_document_shown()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new FakeHandler((_, token) => gate.Task.WaitAsync(token));
        RemoteEnv env = RemoteSetup(file);

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), null, "Fetch");
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (_, w) =>
            {
                // The port is changed to 1, which the loose schema accepts: the reload must show no mark.
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "1");
                Keys(w, Key.Enter);
            },
            (app, w) =>
            {
                gate.SetResult(Json(LooseSchema));
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the fetch to finish");
                w.CheckRemoteSchemas();
            });

        Assert.Contains("port: 1", Drawn(session.Screens[^1]), StringComparison.Ordinal);
        Assert.Contains("[jsonc] schema: app", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.DoesNotContain("✗", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.Equal(new[] { RemoteSchemaUri }, handler.Requests);
        Assert.NotNull(env.Cache.TryRead(new Uri(RemoteSchemaUri)));
    }

    [Fact]
    public void A_failure_for_a_document_that_changed_meanwhile_is_not_shown_and_the_document_shown_is_fetched_again()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        var gate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var handler = new FakeHandler((_, token) => Interlocked.Increment(ref calls) == 1
            ? gate.Task.WaitAsync(token)
            : Task.FromResult(Json(LooseSchema)));
        RemoteEnv env = RemoteSetup(file);

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), null, "Fetch");
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (_, w) =>
            {
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "1");
                Keys(w, Key.Enter);
            },
            (app, w) =>
            {
                gate.SetResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the first fetch to finish");
                w.CheckRemoteSchemas();
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the fetch for the document shown to finish");
                w.CheckRemoteSchemas();
            });

        Assert.False(session.Screens.Any(screen => Drawn(screen).Contains("HTTP 404", StringComparison.Ordinal)), "The failure for the old document was shown.");
        Assert.Equal(new[] { RemoteSchemaUri, RemoteSchemaUri }, handler.Requests);
        Assert.Contains("[jsonc] schema: app", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.DoesNotContain("✗", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void Quitting_while_a_fetch_runs_cancels_it_and_does_not_wait_for_it()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        using var cancelled = new ManualResetEventSlim(false);
        var handler = new FakeHandler(async (_, token) =>
        {
            token.Register(() => cancelled.Set());
            await Task.Delay(System.Threading.Timeout.Infinite, token);
            return Json(AppSchema);
        });
        RemoteEnv env = RemoteSetup(file);

        RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the fetch question", IsDialogTitled(FetchQuestionTitle), null, "Fetch");
                w.CheckRemoteSchemas();
                prompt.Finish();
            },
            (_, w) => Keys(w, Key.Q.WithCtrl));

        Assert.True(cancelled.Wait(RemoteWaitLimit), "The pending fetch was not cancelled when the window quit.");
    }

    // ----- Revalidation of a stale cache entry -----

    [Fact]
    public void A_stale_cached_schema_of_an_allowed_host_is_revalidated_and_a_changed_body_reloads_quietly()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        RemoteEnv env = RemoteSetup(file, hostDecision: "allow");
        SeedStale(env, LooseSchema, etag: "\"v1\"");
        var handler = new FakeHandler(_ => Json(AppSchema));

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (_, _) => { },
            (app, w) =>
            {
                w.CheckRemoteSchemas();
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the revalidation to finish");
                w.CheckRemoteSchemas();
            });

        // The stale entry was served first (its schema had no maximum, so no mark), then the changed body reloaded it with the maximum.
        Assert.Contains("[jsonc] schema: app", session.Screens[0].Text(22), StringComparison.Ordinal);
        Assert.DoesNotContain("✗", session.Screens[0].Text(22), StringComparison.Ordinal);
        Assert.Equal(new[] { RemoteSchemaUri }, handler.Requests);
        Assert.Contains("[jsonc] schema: app ✗ 1", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.False(env.Cache.TryRead(new Uri(RemoteSchemaUri))!.IsStale);
    }

    [Fact]
    public void A_stale_cached_schema_answered_304_is_touched_and_is_not_reloaded()
    {
        OpenedFile file = OpenSchema(RemoteDocument);
        RemoteEnv env = RemoteSetup(file, hostDecision: "allow");
        SeedStale(env, LooseSchema, etag: "\"v1\"");
        string? conditional = null;
        var handler = new FakeHandler(request =>
        {
            conditional = request.Headers.TryGetValues("If-None-Match", out IEnumerable<string>? values) ? values.Single() : null;
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });

        Session session = RunRemote(
            file,
            env,
            handler,
            120,
            24,
            (app, w) =>
            {
                w.CheckRemoteSchemas();
                PumpUntil(app, () => w.RemoteFetchesRunning == 0, "the revalidation to finish");
                w.CheckRemoteSchemas();
            });

        Assert.Equal("\"v1\"", conditional);
        Assert.False(env.Cache.TryRead(new Uri(RemoteSchemaUri))!.IsStale);
        Assert.Contains("[jsonc] schema: app", session.Screens[^1].Text(22), StringComparison.Ordinal);
        Assert.DoesNotContain("✗", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    // ----- Helpers -----

    /// <summary>The temp settings, cache and session of a remote test. <paramref name="hostDecision"/> ("allow" or "deny") is written for the host first.</summary>
    private sealed record RemoteEnv(SchemaSession Session, SchemaCache Cache, string SettingsPath, string Folder);

    private RemoteEnv RemoteSetup(OpenedFile file, string? hostDecision = null)
    {
        string folder = Path.GetDirectoryName(file.Path)!;
        string settingsPath = Path.Combine(folder, "settings.json");
        if (hostDecision is not null)
        {
            File.WriteAllText(settingsPath, $"{{\n  \"remoteHosts\": {{\n    \"example.test\": \"{hostDecision}\"\n  }}\n}}", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        var cache = new SchemaCache(Path.Combine(folder, "schema-cache"));
        var session = new SchemaSession(new SchemaOptions(), CfgeditSettings.Load(settingsPath), SchemaSession.DefaultSources(cache));
        return new RemoteEnv(session, cache, settingsPath, folder);
    }

    // Writes a cache entry that is older than the stale age, as an earlier session would have left it. The window's cache reads the real clock.
    private static void SeedStale(RemoteEnv env, string body, string etag)
    {
        var old = new SchemaCache(Path.Combine(env.Folder, "schema-cache"), new FixedClock(DateTimeOffset.UtcNow - TimeSpan.FromDays(30)));
        string? error = old.Write(new Uri(RemoteSchemaUri), Encoding.UTF8.GetBytes(body), etag, null);
        Assert.Null(error);
        Assert.True(env.Cache.TryRead(new Uri(RemoteSchemaUri))!.IsStale, "The seeded entry is not stale.");
    }

    private static Session RunRemote(OpenedFile file, RemoteEnv env, FakeHandler handler, int width, int height, params Action<IApplication, MainWindow>[] steps)
    {
        using var fetcher = new SchemaFetcher(handler);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        // A tab's window is idle only while its session is active, as the host activates it: the remote checks run only then.
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, schema: env.Session, fetcher: fetcher, cache: env.Cache);
        host.Window = window;
        window.ActivateSession();
        return Drive(app, window, width, height, steps);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>
    /// Runs the application's loop, in a nested run of an empty window, until <paramref name="condition"/> holds. Its timer checks the condition on
    /// the UI thread, so the outcomes that the fetches post are applied while it waits. Fails the test after <see cref="RemoteWaitLimit"/>.
    /// </summary>
    private static void PumpUntil(IApplication app, Func<bool> condition, string waitingFor)
    {
        DateTime deadline = DateTime.UtcNow + RemoteWaitLimit;
        Exception? failure = null;
        var pump = new Window { X = 0, Y = 0, Width = 0, Height = 0, BorderStyle = LineStyle.None };
        object? timer = app.AddTimeout(TimeSpan.FromMilliseconds(5), () =>
        {
            try
            {
                if (condition())
                {
                    app.RequestStop(pump);
                    return false;
                }

                if (DateTime.UtcNow < deadline)
                {
                    return true;
                }

                failure = new TimeoutException($"{waitingFor} did not happen within {RemoteWaitLimit.TotalSeconds} seconds");
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            app.RequestStop(pump);
            return false;
        });
        try
        {
            app.Run(pump);
        }
        finally
        {
            if (timer is not null)
            {
                app.RemoveTimeout(timer);
            }

            pump.Dispose();
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>A handler that answers with what the test's function returns, and records the requests it was given.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;
        private readonly object _lock = new();
        private readonly List<string> _requests = [];

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            : this((request, _) => Task.FromResult(respond(request)))
        {
        }

        public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        /// <summary>The addresses requested, in order.</summary>
        public IReadOnlyList<string> Requests
        {
            get
            {
                lock (_lock)
                {
                    return _requests.ToList();
                }
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                _requests.Add(request.RequestUri!.AbsoluteUri);
            }

            return _respond(request, cancellationToken);
        }
    }

    /// <summary>A clock that always reads the same time.</summary>
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
