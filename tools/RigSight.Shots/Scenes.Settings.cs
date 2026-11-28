// 設定(SCR-07)の分類ごとの場面。自動起動とホットキーの成否は、場面ごとに作り物を入れ直す(静的なので前の場面の物を残さない)。
using RigSight.App.Pages;
using RigSight.App.Pages.Settings;
using RigSight.App.Shell;

namespace RigSight.Shots;

public static partial class Scenes
{
    static partial void AddSettings(List<Scene> list)
    {
        (string Name, SettingsSection Section, string Description)[] sections =
        [
            ("settings-general", SettingsSection.General, "設定: 一般"),
            ("settings-log", SettingsSection.SamplingAndLog, "設定: 取得とログ(選んだセンサー)"),
            ("settings-skin", SettingsSection.Skin, "設定: スキンの見本"),
            ("settings-tray", SettingsSection.TrayAndAutoStart, "設定: トレイと自動起動(タスクのパスが違う)"),
            ("settings-hotkeys", SettingsSection.Hotkeys, "設定: ホットキー(1つが登録に失敗)"),
            ("settings-sessions", SettingsSection.SessionsAndDiagnosis, "設定: セッションと診断"),
            ("settings-energy", SettingsSection.Energy, "設定: 電力量"),
            ("settings-changes", SettingsSection.ConfigChanges, "設定: 構成の変化(空)"),
            ("settings-about", SettingsSection.About, "設定: このソフトについて"),
        ];
        foreach (var (name, section, description) in sections)
        {
            list.Add(new(name, 1280, 860, description, () =>
            {
                AboutView.Updates = null;
                SettingsPage.AutoStart = new DemoAutoStart();
                SettingsPage.HotkeyFailures = () => ["Marker"];
                return HPage(PageId.Settings, section, s =>
                {
                    s.Log.Target = RigSight.Core.Settings.LogTarget.Selected;
                    s.Log.Selected = ["/intelcpu/0/temperature/10", "/gpu-nvidia/0/temperature/0", "/gpu-nvidia/0/load/0"];
                    s.IdleAlert.Enabled = true;
                });
            }));
        }
        list.Add(new("settings-skin-full", 1280, 1180, "設定: スキン(明暗の選択まで見える高さ)", () => HPage(PageId.Settings, SettingsSection.Skin)) { AllSkins = false });
        list.Add(new("settings-changes-list", 1280, 860, "設定: 構成の変化(ドライバと BIOS が変わった)", () =>
            HPage(PageId.Settings, SettingsSection.ConfigChanges, after: (host, shell) =>
            {
                var info = new RigSight.Shots.Demo.DemoStaticInfo().Read();
                host.Clock.UtcNow = host.Clock.UtcNow.AddDays(3);
                host.Services.ConfigChanges.Detect(info with
                {
                    Gpus = [new RigSight.Core.Model.GpuSpec(RigSight.Shots.Demo.DemoSensorSource.GpuName, "32.0.15.1234", new DateTime(2026, 10, 20))],
                    Bios = new RigSight.Core.Model.BiosSpec("F13", new DateTime(2026, 9, 1)),
                });
                PageOf<SettingsPage>(shell)?.OnShown(SettingsSection.ConfigChanges);
            })) { AllSkins = false });
        list.Add(new("settings-save-error", 1280, 860, "設定: 保存に失敗した(値は保存前に戻る)", () =>
        {
            SettingsPage.AutoStart = null;
            SettingsPage.HotkeyFailures = null;
            return HPage(PageId.Settings, SettingsSection.General, after: (host, shell) =>
            {
                BreakSettingsFile(host);
                host.Services.Settings.CloseToTray = false;
                PageOf<SettingsPage>(shell)?.Commit();
            });
        }) { AllSkins = false });
        list.Add(new("settings-narrow", 1024, 700, "設定: 最小の幅(取得とログ)", () =>
        {
            SettingsPage.AutoStart = null;
            SettingsPage.HotkeyFailures = null;
            return HPage(PageId.Settings, SettingsSection.SamplingAndLog);
        }) { AllSkins = false });
        // 最小の窓(1024 × 700)で、どの分類も下の項目まで届くか(流れるか)を見る。小窓はセンサーを上限の 8 個にする
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            list.Add(new($"settings-{section.ToString().ToLowerInvariant()}-small", 1024, 700, $"設定: 最小の窓({section})", () =>
            {
                SettingsPage.AutoStart = new DemoAutoStart();
                SettingsPage.HotkeyFailures = () => ["Marker"];
                return HPage(PageId.Settings, section, s => s.Mini.Sensors =
                [
                    RigSight.Core.Catalog.RoleIds.CpuTemperature, RigSight.Core.Catalog.RoleIds.CpuLoad, RigSight.Core.Catalog.RoleIds.CpuPower,
                    RigSight.Core.Catalog.RoleIds.GpuTemperature, RigSight.Core.Catalog.RoleIds.GpuLoad, RigSight.Core.Catalog.RoleIds.GpuPower,
                    RigSight.Core.Catalog.RoleIds.MemoryLoad, RigSight.Core.Catalog.RoleIds.MotherboardTemperature,
                ]);
            }) { AllSkins = false });
        }
        list.Add(new("settings-tray-none", 1024, 700, "設定: 自動起動の窓口が無い版", () =>
        {
            SettingsPage.AutoStart = null;
            SettingsPage.HotkeyFailures = null;
            return HPage(PageId.Settings, SettingsSection.TrayAndAutoStart);
        }) { AllSkins = false });
        AddUpdateScenes(list);
        AddLanScenes(list);
    }

    // ---- 同じ LAN から見る画面。待ち受けは始めず、結果だけ返す作り物(アドレスと合言葉も作り物)----

    private const string DemoLanToken = "ExampleTokenForScreenshots000000";

    private static void AddLanScenes(List<Scene> list)
    {
        (string Name, string Description, int Width, int Height, bool Enabled, string? Fail)[] cases =
        [
            ("settings-remote-off", "設定: スマホで見る(オフ)", 1280, 860, false, null),
            ("settings-remote-listening", "設定: スマホで見る(待ち受け中・アドレス 2 つ)", 1280, 860, true, null),
            ("settings-remote-failed", "設定: スマホで見る(ポートが使用中で始められなかった)", 1280, 860, true, "ポート 28080 は、ほかのソフトが使っています"),
            ("settings-remote-narrow", "設定: スマホで見る(最小の窓・待ち受け中)", 1024, 700, true, null),
        ];
        foreach (var (name, description, width, height, enabled, fail) in cases)
        {
            list.Add(new(name, width, height, description, () =>
            {
                SettingsPage.AutoStart = null;
                SettingsPage.HotkeyFailures = null;
                AboutView.Updates = null;
                return HPage(PageId.Settings, SettingsSection.Remote, s =>
                {
                    s.Remote.Enabled = enabled;
                    s.Remote.Token = DemoLanToken;
                }, after: (host, shell) =>
                {
                    var lan = host.Services.UseLan((_, _) => fail is null ? (new DemoRunning(), null) : (null, fail),
                        () => [System.Net.IPAddress.Parse("192.168.0.10"), System.Net.IPAddress.Parse("10.0.0.5")]);
                    lan.Apply();
                    PageOf<SettingsPage>(shell)?.OnShown(SettingsSection.Remote);
                });
            }) { AllSkins = false });
        }
    }

    /// <summary>撮影用: 待ち受けている事にするだけ(何も開かない)。</summary>
    private sealed class DemoRunning : IDisposable
    {
        public void Dispose()
        {
        }
    }

    // ---- 新しい版の確認。作り物の取得元だけ(本物の通信はしない)----

    private static void AddUpdateScenes(List<Scene> list)
    {
        Func<Version, Task<string>> newer = v => Task.FromResult(Releases($"v{v.Major}.{v.Minor + 2}.0", $"v{v.Major}.{v.Minor + 1}.0", "v" + v.ToString(3)));
        (string Name, string Description, int Width, int Height, bool Daily, Func<Version, Task<string>> Fetch)[] cases =
        [
            ("settings-about-update-newer", "設定: このソフトについて(新しい版あり・1 日 1 回の確認がオン)", 1280, 860, true, newer),
            ("settings-about-update-latest", "設定: このソフトについて(最新)", 1280, 860, false,
                v => Task.FromResult(Releases("v" + v.ToString(3), "v0.1.0"))),
            ("settings-about-update-failed", "設定: このソフトについて(確認できない)", 1280, 860, false,
                _ => Task.FromException<string>(new System.Net.Http.HttpRequestException("回線なし(撮影の作り物)"))),
            ("settings-about-update-narrow", "設定: このソフトについて(最小の幅・新しい版あり)", 1024, 700, true, newer),
        ];
        foreach (var (name, description, width, height, daily, fetch) in cases)
        {
            list.Add(new(name, width, height, description, () =>
            {
                SettingsPage.AutoStart = null;
                SettingsPage.HotkeyFailures = null;
                AboutView.Updates = null;
                return HPage(PageId.Settings, SettingsSection.About, s => s.Update.CheckDaily = daily, after: (host, shell) =>
                {
                    var checker = host.Services.CreateUpdateChecker(new DemoReleaseFeed(fetch));
                    // 作り物は終わった Task を返すので、その場で結果まで進む
                    checker.RunAsync(automatic: false).GetAwaiter().GetResult();
                    AboutView.Updates = checker;
                    PageOf<SettingsPage>(shell)?.OnShown(SettingsSection.About);
                    AboutView.Updates = null;
                });
            }) { AllSkins = false });
        }
    }

    private static string Releases(params string[] tags) =>
        "[" + string.Join(',', tags.Select(t =>
            $$"""{"tag_name":"{{t}}","draft":false,"prerelease":true,"html_url":"https://github.com/takosasi-dev/rigsight/releases/tag/{{t}}"}""")) + "]";

    /// <summary>撮影用の取得元: 決めた応答を返すだけ。</summary>
    private sealed class DemoReleaseFeed(Func<Version, Task<string>> fetch) : RigSight.Core.Update.IReleaseFeed
    {
        public Task<string> FetchReleasesJsonAsync(CancellationToken cancel) =>
            fetch(RigSight.Core.Update.ReleaseCheck.Normalize(typeof(AboutView).Assembly.GetName().Version ?? new Version(0, 0, 0)));
    }

    /// <summary>撮影用の自動起動のタスク: ある・パスが違う。</summary>
    private sealed class DemoAutoStart : IAutoStart
    {
        public bool Exists => true;
        public string? RegisteredPath => @"D:\Tools\RigSight\RigSight.exe";
        public bool PathMatches => false;
        public string? Enable() => null;
        public string? Disable() => null;
    }
}
