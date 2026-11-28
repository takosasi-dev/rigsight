// SessionRecorder の名前の変更(記録中・保存済み、1〜30 文字)と、記録中の印 session-active.json(E-34 の異常終了の記録)の試験。
using RigSight.Core.Infra;
using RigSight.Core.Sessions;
using RigSight.Core.Tests.Support;

namespace RigSight.Core.Tests.Sessions;

public sealed class SessionRenameAndMarkTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeClock _clock = new();
    private readonly AppPaths _paths;

    public SessionRenameAndMarkTests() => _paths = new AppPaths(_dir.Path);

    public void Dispose() => _dir.Dispose();

    private SessionRecorder New() => new(_paths, _clock, Serilog.Core.Logger.None);

    [Theory]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void Rename_NameLength_OneToThirty(int length, bool ok)
    {
        var r = New();
        r.Start("前", isAuto: false);
        var id = r.Active!.Id;
        var name = new string('あ', length);
        if (ok)
        {
            Assert.True(r.Rename(id, name));
            Assert.Equal(name, r.Active!.Name);
        }
        else
        {
            Assert.Throws<ArgumentException>(() => r.Rename(id, name));
            Assert.Equal("前", r.Active!.Name);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\tb")]
    public void Rename_EmptyBlankOrControl_Throws(string name)
    {
        var r = New();
        r.Start(null, false);
        Assert.Throws<ArgumentException>(() => r.Rename(r.Active!.Id, name));
    }

    [Fact]
    public void Rename_Saved_WritesFileAndKeepsRest()
    {
        var r = New();
        r.Start("前", false);
        _clock.AdvanceSeconds(10);
        var saved = r.Stop(SessionEndReason.Manual)!;

        Assert.True(r.Rename(saved.Id, "後"));

        var back = Assert.Single(New().Sessions);
        Assert.Equal((saved.Id, "後", saved.StartedAtUtc, saved.EndedAtUtc, saved.EndReason),
            (back.Id, back.Name, back.StartedAtUtc, back.EndedAtUtc, back.EndReason));
    }

    [Fact]
    public void Rename_Active_SavedWithNewNameAndMarkUpdated()
    {
        var r = New();
        r.Start("前", false);
        var id = r.Active!.Id;
        Assert.True(r.Rename(id, "ボス戦"));
        Assert.Contains("ボス戦", File.ReadAllText(_paths.ActiveSessionFile), StringComparison.Ordinal);

        _clock.AdvanceSeconds(10);
        Assert.Equal("ボス戦", r.Stop(SessionEndReason.Manual)!.Name);
    }

    [Fact]
    public void Rename_UnknownId_False() => Assert.False(New().Rename(Guid.NewGuid(), "名前"));

    // ---- 記録中の印 ----

    [Fact]
    public void Start_WritesMark_StopDeletesIt()
    {
        var r = New();
        Assert.False(File.Exists(_paths.ActiveSessionFile));
        r.Start("計測", false);
        Assert.True(File.Exists(_paths.ActiveSessionFile));
        r.Stop(SessionEndReason.Manual);
        Assert.False(File.Exists(_paths.ActiveSessionFile));
    }

    [Theory]
    [InlineData(SessionEndReason.AppExit)]
    [InlineData(SessionEndReason.AutoEnd)]
    public void Stop_AnyReasonIncludingShortAuto_DeletesMark(SessionEndReason reason)
    {
        var r = New();
        r.Start(null, isAuto: true);
        _clock.AdvanceSeconds(60); // 5 分未満の自動は保存しないが、印は消す
        Assert.Null(r.Stop(reason));
        Assert.False(File.Exists(_paths.ActiveSessionFile));
    }

    [Fact]
    public void Start_ManualDuringAuto_MarkIsForManual()
    {
        var r = New();
        r.Start(null, isAuto: true);
        r.Start("手動", isAuto: false);
        Assert.Contains("手動", File.ReadAllText(_paths.ActiveSessionFile), StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_LeftoverMark_ReportsAndDeletes()
    {
        var first = New();
        first.Start("夜のひと試合", false);
        var started = first.Active!.StartedAtUtc;
        // 終了の手順を通らずに終わった(first を Stop しない)

        var next = New();
        Assert.Equal(new SessionMark("夜のひと試合", started), next.Abandoned);
        Assert.False(File.Exists(_paths.ActiveSessionFile));
        Assert.Empty(next.Sessions);
        Assert.Null(New().Abandoned);
    }

    [Fact]
    public void Constructor_NoMark_NothingAbandoned() => Assert.Null(New().Abandoned);

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Constructor_UnreadableMark_DeletedWithoutBrokenCopy(string content)
    {
        File.WriteAllText(_paths.ActiveSessionFile, content);
        Assert.Null(New().Abandoned);
        Assert.False(File.Exists(_paths.ActiveSessionFile));
        Assert.Empty(Directory.GetFiles(_dir.Path, "session-active*"));
    }

    [Fact]
    public void AbandonedText_HasNameAndLocalStart()
    {
        var start = new DateTime(2026, 10, 27, 20, 30, 0, DateTimeKind.Local).ToUniversalTime();
        Assert.Equal("前回、記録中のセッション「夜」(開始 2026/10/27 20:30)が保存されずに終わりました",
            SessionRecorder.AbandonedText(new SessionMark("夜", start)));
    }
}
