// 新しい版の確認の判定: タグの読み取り・最大の版・URL の検査・確認の時・通知・設定の読み込み。
// JSON は作り物(GitHub の応答の形: tag_name・draft・prerelease・html_url)。通信はしない。
using RigSight.Core.Settings;
using RigSight.Core.Update;

namespace RigSight.Core.Tests.Update;

public sealed class ReleaseCheckTests
{
    private static readonly Version Current = new(0, 2, 0, 0);

    private static string Release(string tag, bool draft = false, bool prerelease = true, string? url = null) =>
        $$"""{"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(prerelease ? "true" : "false")}},"html_url":"{{url ?? ReleaseCheck.UrlPrefix + "releases/tag/" + tag}}"}""";

    private static string Array(params string[] items) => "[" + string.Join(',', items) + "]";

    // ---- タグ ----

    [Theory]
    [InlineData("v0.2.0", true, 0, 2, 0)]
    [InlineData("v0.10.0", true, 0, 10, 0)]
    [InlineData("v12.345.6789", true, 12, 345, 6789)]
    [InlineData("0.2.0", false, 0, 0, 0)]
    [InlineData("V0.2.0", false, 0, 0, 0)]
    [InlineData("v0.2", false, 0, 0, 0)]
    [InlineData("v0.2.0.1", false, 0, 0, 0)]
    [InlineData("v0.2.0-beta", false, 0, 0, 0)]
    [InlineData(" v0.2.0", false, 0, 0, 0)]
    [InlineData("v0.2.0 ", false, 0, 0, 0)]
    [InlineData("v-1.2.0", false, 0, 0, 0)]
    [InlineData("v+1.2.0", false, 0, 0, 0)]
    [InlineData("v1..0", false, 0, 0, 0)]
    [InlineData("v99999999999.0.0", false, 0, 0, 0)]
    [InlineData("v１.2.0", false, 0, 0, 0)]
    [InlineData("", false, 0, 0, 0)]
    [InlineData(null, false, 0, 0, 0)]
    public void TryParseTag_Shapes_ReadOnlyVPlusThreeNumbers(string? tag, bool ok, int major, int minor, int build)
    {
        Assert.Equal(ok, ReleaseCheck.TryParseTag(tag, out var v));
        if (ok)
        {
            Assert.Equal(new Version(major, minor, build), v);
        }
    }

    [Fact]
    public void Normalize_FourPartAssemblyVersion_EqualsThreePart()
    {
        Assert.Equal(new Version(0, 2, 0), ReleaseCheck.Normalize(new Version(0, 2, 0, 0)));
        Assert.Equal(new Version(1, 0, 0), ReleaseCheck.Normalize(new Version(1, 0)));
    }

    // ---- 判定 ----

    [Theory]
    [InlineData("v0.2.1", UpdateStatus.NewerAvailable)]
    [InlineData("v0.3.0", UpdateStatus.NewerAvailable)]
    [InlineData("v1.0.0", UpdateStatus.NewerAvailable)]
    [InlineData("v0.2.0", UpdateStatus.UpToDate)]
    [InlineData("v0.1.9", UpdateStatus.UpToDate)]
    public void Evaluate_OneRelease_ComparesWithCurrent(string tag, UpdateStatus expected)
    {
        var r = ReleaseCheck.Evaluate(Array(Release(tag)), Current);

        Assert.Equal(expected, r.Status);
        Assert.Equal(tag, r.LatestTag);
        Assert.Equal(ReleaseCheck.UrlPrefix + "releases/tag/" + tag, r.ReleaseUrl);
    }

    [Fact]
    public void Evaluate_ComparesNumbersNotText_TenIsAboveNine()
    {
        var r = ReleaseCheck.Evaluate(Array(Release("v0.9.0"), Release("v0.10.0"), Release("v0.2.0")), new Version(0, 9, 0));

        Assert.Equal(UpdateStatus.NewerAvailable, r.Status);
        Assert.Equal("v0.10.0", r.LatestTag);
    }

    [Fact]
    public void Evaluate_DraftIsBigger_IgnoresDraftButKeepsPrerelease()
    {
        var r = ReleaseCheck.Evaluate(Array(Release("v9.0.0", draft: true), Release("v0.3.0", prerelease: true), Release("v0.2.0", prerelease: false)), Current);

        Assert.Equal(UpdateStatus.NewerAvailable, r.Status);
        Assert.Equal("v0.3.0", r.LatestTag);
    }

    [Fact]
    public void Evaluate_OddTagMixedIn_SkipsOnlyThatOne()
    {
        var r = ReleaseCheck.Evaluate(Array(Release("nightly"), Release("v0.4.0-rc1"), Release("v0.3.0")), Current);

        Assert.Equal("v0.3.0", r.LatestTag);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    [InlineData("[{\"tag_name\":\"v1.0.0\"}]")]
    [InlineData("[{\"tag_name\":\"v1.0.0\",\"draft\":\"false\"}]")]
    [InlineData("[{\"tag_name\":1,\"draft\":false}]")]
    [InlineData("[{\"tag_name\":\"latest\",\"draft\":false}]")]
    [InlineData("[{\"tag_name\":\"v1.0.0\",\"draft\":false}")]
    [InlineData("not json")]
    [InlineData("{\"message\":\"API rate limit exceeded\"}")]
    public void Evaluate_BrokenOrEmpty_IsUnknownWithoutThrowing(string json)
    {
        var r = ReleaseCheck.Evaluate(json, Current);

        Assert.Equal(UpdateStatus.Unknown, r.Status);
        Assert.Null(r.LatestTag);
        Assert.Equal(ReleaseCheck.ReleasesPage, r.ReleaseUrl);
    }

    [Fact]
    public void Evaluate_Null_IsUnknown() => Assert.Equal(UpdateStatus.Unknown, ReleaseCheck.Evaluate(null, Current).Status);

    [Fact]
    public void Evaluate_DeeplyNested_IsUnknownWithoutThrowing()
    {
        var json = new string('[', 200) + new string(']', 200);

        Assert.Equal(UpdateStatus.Unknown, ReleaseCheck.Evaluate(json, Current).Status);
    }

    [Theory]
    [InlineData(ReleaseCheck.MaxBytes, UpdateStatus.NewerAvailable)]
    [InlineData(ReleaseCheck.MaxBytes + 1, UpdateStatus.Unknown)]
    public void Evaluate_SizeLimit_AtLimitReadsAboveLimitRefuses(int length, UpdateStatus expected)
    {
        var body = Array(Release("v0.3.0"));
        var json = body + new string(' ', length - body.Length);

        Assert.Equal(expected, ReleaseCheck.Evaluate(json, Current).Status);
    }

    [Fact]
    public void Evaluate_HtmlUrlMissingOrNotString_FallsBackToReleasesPage()
    {
        var r = ReleaseCheck.Evaluate("[{\"tag_name\":\"v0.3.0\",\"draft\":false,\"html_url\":5}]", Current);

        Assert.Equal(UpdateStatus.NewerAvailable, r.Status);
        Assert.Equal(ReleaseCheck.ReleasesPage, r.ReleaseUrl);
    }

    // ---- URL ----

    [Theory]
    [InlineData("https://github.com/takosasi-dev/rigsight/releases/tag/v0.3.0", true)]
    [InlineData("https://github.com/takosasi-dev/rigsight/", true)]
    [InlineData("https://github.com/takosasi-dev/rigsight", false)]
    [InlineData("https://github.com/takosasi-dev/rigsight-evil/releases", false)]
    [InlineData("http://github.com/takosasi-dev/rigsight/releases", false)]
    [InlineData("https://github.com.evil.example/takosasi-dev/rigsight/", false)]
    [InlineData("https://github.com/takosasi-dev/rigsight/../../evil", false)]
    [InlineData("https://github.com/takosasi-dev/rigsight/releases\" --x", false)]
    [InlineData("https://github.com/takosasi-dev/rigsight/a b", false)]
    [InlineData("https://github.com/takosasi-dev/rigsight/releases,/select", false)]
    [InlineData("https://github.com/takosasi-dev/rigsight/releases?x=1&y=2", false)]
    [InlineData("https://github.com/takosasi-dev/rigsight/releases/tag/v0.10.0-rc.1_a", true)]
    [InlineData("https://github.com/takosasi-dev/rigsight/\nx", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSafeUrl_OnlyHttpsUnderTheRepository(string? url, bool expected)
    {
        Assert.Equal(expected, ReleaseCheck.IsSafeUrl(url));
        Assert.Equal(expected ? url : ReleaseCheck.ReleasesPage, ReleaseCheck.SafeUrl(url));
    }

    [Fact]
    public void Evaluate_ForeignHtmlUrl_FallsBackToReleasesPage()
    {
        var r = ReleaseCheck.Evaluate(Array(Release("v0.3.0", url: "https://evil.example/rigsight/")), Current);

        Assert.Equal(ReleaseCheck.ReleasesPage, r.ReleaseUrl);
    }

    // ---- 確認の時 ----

    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    public static TheoryData<bool, DateTime?, bool> DueCases => new()
    {
        { false, null, false },
        { false, Now.AddDays(-3), false },
        { true, null, true },
        { true, Now - ReleaseCheck.Interval, true },
        { true, Now - ReleaseCheck.Interval + TimeSpan.FromTicks(1), false },
        { true, Now.AddHours(-1), false },
        { true, Now, false },
        { true, Now.AddTicks(1), true },
        { true, Now.AddDays(30), true },
    };

    [Theory]
    [MemberData(nameof(DueCases))]
    public void IsDue_OnlyWhenOnAndTwentyFourHoursPassedOrClockWentBack(bool on, DateTime? last, bool expected)
    {
        var s = new UpdateSettings { CheckDaily = on, LastCheckedUtc = last };

        Assert.Equal(expected, ReleaseCheck.IsDue(s, Now));
    }

    // ---- 通知 ----

    [Theory]
    [InlineData(UpdateStatus.NewerAvailable, "v0.3.0", null, true)]
    [InlineData(UpdateStatus.NewerAvailable, "v0.3.0", "v0.2.5", true)]
    [InlineData(UpdateStatus.NewerAvailable, "v0.3.0", "v0.3.0", false)]
    [InlineData(UpdateStatus.UpToDate, "v0.2.0", null, false)]
    [InlineData(UpdateStatus.Unknown, null, null, false)]
    public void ShouldNotify_OncePerVersion(UpdateStatus status, string? tag, string? notified, bool expected)
    {
        var r = new ReleaseCheckResult(status, tag, ReleaseCheck.ReleasesPage);

        Assert.Equal(expected, ReleaseCheck.ShouldNotify(r, notified));
    }

    // ---- 設定の読み込み ----

    [Fact]
    public void Normalize_UpdateMissing_FillsDefaultOff()
    {
        var s = new AppSettings { Update = null! };

        Assert.Empty(SettingsValidator.Normalize(s));
        Assert.False(s.Update.CheckDaily);
        Assert.Null(s.Update.LastCheckedUtc);
    }

    [Fact]
    public void Normalize_LastCheckedLocalOrUnspecified_BecomesUtc()
    {
        var local = new DateTime(2026, 11, 28, 21, 0, 0, DateTimeKind.Local);
        var s = new AppSettings();
        s.Update.LastCheckedUtc = local;
        SettingsValidator.Normalize(s);
        Assert.Equal(DateTimeKind.Utc, s.Update.LastCheckedUtc!.Value.Kind);
        Assert.Equal(local.ToUniversalTime(), s.Update.LastCheckedUtc);

        s.Update.LastCheckedUtc = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified);
        SettingsValidator.Normalize(s);
        Assert.Equal(Now, s.Update.LastCheckedUtc);
        Assert.Equal(DateTimeKind.Utc, s.Update.LastCheckedUtc!.Value.Kind);
    }

    [Theory]
    [InlineData("v0.3.0", "v0.3.0", 0)]
    [InlineData("0.3.0", null, 1)]
    [InlineData("<script>", null, 1)]
    [InlineData(null, null, 0)]
    public void Normalize_NotifiedVersion_KeepsOnlyTagShape(string? stored, string? expected, int warnings)
    {
        var s = new AppSettings();
        s.Update.NotifiedVersion = stored;

        var w = SettingsValidator.Normalize(s);

        Assert.Equal(expected, s.Update.NotifiedVersion);
        Assert.Equal(warnings, w.Count);
    }
}
