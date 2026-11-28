// 新しい版の確認: 本物の取得元の要求の形(URL・ヘッダー・時間切れ・大きさの上限)と、進め役の動き。
// 通信は作り物の HttpMessageHandler と作り物の取得元だけ(本物の GitHub へは要求を出さない)。
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using RigSight.App.Net;
using RigSight.App.Pages.Settings;
using RigSight.App.Services;
using RigSight.Core.Model;
using RigSight.Core.Settings;
using RigSight.Core.Update;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace RigSight.App.Tests.Update;

public sealed class GitHubReleaseFeedTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return respond(request, cancellationToken);
        }
    }

    private static FakeHandler Returning(HttpStatusCode code, string body) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) }));

    [Fact]
    public async Task Fetch_Request_IsGetToReleasesWithOnlyUserAgentAndAccept()
    {
        var handler = Returning(HttpStatusCode.OK, "[]");
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0, 0), handler);

        Assert.Equal("[]", await feed.FetchReleasesJsonAsync(CancellationToken.None));

        var r = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, r.Method);
        Assert.Equal("https://api.github.com/repos/takosasi-dev/rigsight/releases?per_page=10", r.RequestUri!.AbsoluteUri);
        Assert.Null(r.Content);
        Assert.Equal(["Accept", "User-Agent"], r.Headers.Select(h => h.Key).Order(StringComparer.Ordinal));
        Assert.Equal("RigSight/0.2.0", r.Headers.UserAgent.ToString());
        Assert.Equal("application/vnd.github+json", r.Headers.Accept.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Fetch_NotSuccess_ThrowsHttpRequestException(HttpStatusCode code)
    {
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0), Returning(code, "{\"message\":\"API rate limit exceeded\"}"));

        await Assert.ThrowsAsync<HttpRequestException>(() => feed.FetchReleasesJsonAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Fetch_BodyAtLimit_IsRead()
    {
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0), Returning(HttpStatusCode.OK, new string(' ', ReleaseCheck.MaxBytes)));

        Assert.Equal(ReleaseCheck.MaxBytes, (await feed.FetchReleasesJsonAsync(CancellationToken.None)).Length);
    }

    [Fact]
    public async Task Fetch_BodyOverLimit_ThrowsHttpRequestException()
    {
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0), Returning(HttpStatusCode.OK, new string(' ', ReleaseCheck.MaxBytes + 1)));

        await Assert.ThrowsAsync<HttpRequestException>(() => feed.FetchReleasesJsonAsync(CancellationToken.None));
    }

    /// <summary>長さを宣言しない本文(本物の応答で起こる)。</summary>
    private sealed class UnknownLengthContent(int length) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(new byte[length]).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Theory]
    [InlineData(ReleaseCheck.MaxBytes, true)]
    [InlineData(ReleaseCheck.MaxBytes + 1, false)]
    public async Task Fetch_UndeclaredLength_StopsAboveLimit(int length, bool ok)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnknownLengthContent(length) }));
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0), handler);

        if (ok)
        {
            Assert.Equal(length, (await feed.FetchReleasesJsonAsync(CancellationToken.None)).Length);
        }
        else
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => feed.FetchReleasesJsonAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task Fetch_UnknownCharset_ReadsAsUtf8WithoutThrowing()
    {
        var content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("[\"版\"]"));
        content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=bogus");
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0), handler);

        Assert.Equal("[\"版\"]", await feed.FetchReleasesJsonAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Fetch_NoAnswerWithinTimeout_ThrowsTaskCanceled()
    {
        var handler = new FakeHandler(async (_, cancel) =>
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0), handler, TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<TaskCanceledException>(() => feed.FetchReleasesJsonAsync(CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Fetch_NetworkFails_PassesHttpRequestExceptionWithoutRetry()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException("回線なし"));
        using var feed = new GitHubReleaseFeed(new Version(0, 2, 0), handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => feed.FetchReleasesJsonAsync(CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void DefaultTimeout_IsTenSeconds() => Assert.Equal(TimeSpan.FromSeconds(10), GitHubReleaseFeed.DefaultTimeout);
}

public sealed class UpdateCheckerTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    private static CancellationToken T => TestContext.Current.CancellationToken;

    private sealed class Clock : IClock
    {
        public DateTime UtcNow { get; set; } = Now;
    }

    private sealed class Notifier : INotifier
    {
        public List<(string Title, string Body, Action? OnClick)> Sent { get; } = [];
        public void Notify(string title, string body, Action? onClick = null) => Sent.Add((title, body, onClick));
    }

    private sealed class Sink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private sealed class Feed(Func<Task<string>> fetch) : IReleaseFeed
    {
        public int Calls;
        public Task<string> FetchReleasesJsonAsync(CancellationToken cancel)
        {
            Interlocked.Increment(ref Calls);
            return fetch();
        }
    }

    private sealed class Rig
    {
        public UpdateSettings Settings { get; } = new();
        public Clock Clock { get; } = new();
        public Notifier Notifier { get; } = new();
        public Sink Sink { get; } = new();
        public int Saves;
        public bool SaveOk = true;

        public UpdateChecker Make(IReleaseFeed feed) =>
            new(feed, new Version(0, 2, 0, 0), Clock, new LoggerConfiguration().WriteTo.Sink(Sink).CreateLogger(), a => a(), () => Settings,
                () =>
                {
                    Saves++;
                    return SaveOk;
                }, Notifier);
    }

    private static Feed Json(string json) => new(() => Task.FromResult(json));

    private const string Newer = """[{"tag_name":"v0.4.0","draft":false,"prerelease":true,"html_url":"https://github.com/takosasi-dev/rigsight/releases/tag/v0.4.0"}]""";
    private const string Same = """[{"tag_name":"v0.2.0","draft":false,"prerelease":true,"html_url":"https://github.com/takosasi-dev/rigsight/releases/tag/v0.2.0"}]""";

    [Fact]
    public async Task Run_AutomaticFindsNewer_NotifiesOncePerVersion()
    {
        var rig = new Rig();
        using var checker = rig.Make(Json(Newer));

        await checker.RunAsync(automatic: true, T);
        await checker.RunAsync(automatic: true, T);

        var n = Assert.Single(rig.Notifier.Sent);
        Assert.Equal("RigSight 新しい版", n.Title);
        Assert.Equal("新しい版があります: v0.4.0", n.Body);
        Assert.NotNull(n.OnClick);
        Assert.Equal("v0.4.0", rig.Settings.NotifiedVersion);
        Assert.Equal(Now, rig.Settings.LastCheckedUtc);
        Assert.Equal(UpdateStatus.NewerAvailable, checker.Last!.Status);
        Assert.Equal(2, rig.Saves);
    }

    [Fact]
    public async Task Run_ManualFindsNewer_ShowsOnScreenWithoutTrayNotice()
    {
        var rig = new Rig();
        using var checker = rig.Make(Json(Newer));

        await checker.RunAsync(automatic: false, T);

        Assert.Empty(rig.Notifier.Sent);
        Assert.Null(rig.Settings.NotifiedVersion);
        Assert.Equal("v0.4.0", checker.Last!.LatestTag);
        Assert.Equal(Now, rig.Settings.LastCheckedUtc);
    }

    [Fact]
    public async Task Run_SameVersion_IsUpToDateWithoutNotice()
    {
        var rig = new Rig();
        using var checker = rig.Make(Json(Same));

        await checker.RunAsync(automatic: true, T);

        Assert.Equal(UpdateStatus.UpToDate, checker.Last!.Status);
        Assert.Empty(rig.Notifier.Sent);
    }

    public static TheoryData<Exception> Failures => new()
    {
        new HttpRequestException("Response status code does not indicate success: 403 (rate limit exceeded)."),
        new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout"),
        new IOException("接続が切れました"),
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Run_FeedFails_UnknownOneLogLineAndNoRetry(Exception error)
    {
        var rig = new Rig();
        var feed = new Feed(() => Task.FromException<string>(error));
        using var checker = rig.Make(feed);

        await checker.RunAsync(automatic: true, T);

        Assert.Equal(UpdateStatus.Unknown, checker.Last!.Status);
        Assert.False(checker.Checking);
        Assert.Equal(Now, rig.Settings.LastCheckedUtc);
        Assert.Equal(1, feed.Calls);
        var e = Assert.Single(rig.Sink.Events);
        Assert.Equal(LogEventLevel.Warning, e.Level);
        Assert.Null(e.Exception);
        Assert.DoesNotContain('\n', e.RenderMessage());
        Assert.Empty(rig.Notifier.Sent);
    }

    [Fact]
    public async Task Run_BrokenJson_UnknownWithOneLogLine()
    {
        var rig = new Rig();
        using var checker = rig.Make(Json("{not json"));

        await checker.RunAsync(automatic: false, T);

        Assert.Equal(UpdateStatus.Unknown, checker.Last!.Status);
        Assert.Single(rig.Sink.Events);
    }

    [Fact]
    public async Task Run_UnexpectedException_StillClearsChecking()
    {
        var rig = new Rig();
        using var checker = rig.Make(new Feed(() => throw new InvalidOperationException("想定外")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => checker.RunAsync(automatic: false, T));

        Assert.False(checker.Checking);
        Assert.Equal(UpdateStatus.Unknown, checker.Last!.Status);
    }

    [Fact]
    public async Task CheckNow_PressedTwiceWhileChecking_FetchesOnce()
    {
        var rig = new Rig();
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var feed = new Feed(() => gate.Task);
        using var checker = rig.Make(feed);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        checker.Changed += () =>
        {
            if (!checker.Checking)
            {
                done.TrySetResult();
            }
        };

        checker.CheckNow();
        checker.CheckNow();
        Assert.True(checker.Checking);
        gate.SetResult(Same);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10), T);

        Assert.Equal(1, feed.Calls);
        Assert.Equal(UpdateStatus.UpToDate, checker.Last!.Status);
    }

    [Fact]
    public async Task Run_AfterDispose_DoesNotTouchSettings()
    {
        var rig = new Rig();
        var checker = rig.Make(Json(Newer));
        checker.Dispose();

        await checker.RunAsync(automatic: true, T);

        Assert.Null(checker.Last);
        Assert.Null(rig.Settings.LastCheckedUtc);
        Assert.Empty(rig.Notifier.Sent);
        Assert.Equal(0, rig.Saves);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void SetCheckDaily_SaveResult_KeepsOrRevertsValue(bool on, bool saveOk, bool expected)
    {
        var rig = new Rig { SaveOk = saveOk };
        using var checker = rig.Make(Json(Same));

        Assert.Equal(saveOk, checker.SetCheckDaily(on));

        Assert.Equal(expected, rig.Settings.CheckDaily);
        Assert.Equal(expected, checker.CheckDaily);
    }
}

public sealed class AboutViewUpdateTests
{
    [Theory]
    [InlineData(true, null, null, "確認しています")]
    [InlineData(false, null, null, "")]
    [InlineData(false, UpdateStatus.NewerAvailable, "v0.4.0", "新しい版があります: v0.4.0")]
    [InlineData(false, UpdateStatus.UpToDate, "v0.2.0", "最新です")]
    [InlineData(false, UpdateStatus.Unknown, null, "確認できませんでした")]
    [InlineData(true, UpdateStatus.UpToDate, "v0.2.0", "確認しています")]
    public void StatusText_EachState_UsesTheFixedWords(bool checking, UpdateStatus? status, string? tag, string expected)
    {
        var last = status is { } s ? new ReleaseCheckResult(s, tag, ReleaseCheck.ReleasesPage) : null;

        Assert.Equal(expected, AboutView.StatusText(checking, last).Text);
    }

    private static bool Has(DependencyObject root, string automationId) =>
        System.Windows.Automation.AutomationProperties.GetAutomationId(root) == automationId
        || LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Any(c => Has(c, automationId));

    [Fact]
    public void AboutView_NoFeed_ShowsNoUpdateControls()
    {
        Sta.Run(() =>
        {
            var view = new AboutView(null);

            Assert.True(Has(view, "Settings.Version"));
            Assert.False(Has(view, "Settings.UpdateDaily"));
            Assert.False(Has(view, "Settings.UpdateCheck"));
        });
    }

    [Fact]
    public void AboutView_WithFeed_ShowsSwitchButtonsAndResult()
    {
        Sta.Run(() =>
        {
            var settings = new UpdateSettings();
            var feed = new NeverFeed();
            using var checker = new UpdateChecker(feed, new Version(0, 2, 0), new FixedClock(), Logger.None, a => a(), () => settings, () => true, new NoNotifier());

            var view = new AboutView(checker);

            Assert.True(Has(view, "Settings.UpdateDaily"));
            Assert.True(Has(view, "Settings.UpdateCheck"));
            Assert.True(Has(view, "Settings.UpdateOpen"));
            Assert.True(Has(view, "Settings.UpdateStatus"));
            Assert.Equal(0, feed.Calls);
        });
    }

    private sealed class NeverFeed : IReleaseFeed
    {
        public int Calls;
        public Task<string> FetchReleasesJsonAsync(CancellationToken cancel)
        {
            Calls++;
            return Task.FromResult("[]");
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow => new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    }

    private sealed class NoNotifier : INotifier
    {
        public void Notify(string title, string body, Action? onClick = null)
        {
        }
    }
}
