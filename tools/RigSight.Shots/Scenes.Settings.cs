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
        list.Add(new("settings-tray-none", 1024, 700, "設定: 自動起動の窓口が無い版", () =>
        {
            SettingsPage.AutoStart = null;
            SettingsPage.HotkeyFailures = null;
            return HPage(PageId.Settings, SettingsSection.TrayAndAutoStart);
        }) { AllSkins = false });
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
