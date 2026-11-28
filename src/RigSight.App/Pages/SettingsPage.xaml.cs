// 設定のページ(SCR-07): 左の分類を選ぶと、右にその中身(Pages/Settings の View)を作って出す。変更は操作のたびに保存する(FR-46)。
// 保存に失敗したら赤字で理由を出し、ファイルから読み直して中身を作り直す(画面の値を保存前に戻す)。
// 自動起動のタスクとホットキーの登録の成否は常駐の担当の持ち物なので、静的なプロパティで受け取る(統合のときに親がつなぐ)。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RigSight.App.Pages.Settings;
using RigSight.App.Services;
using RigSight.App.Shell;
using RigSight.Core.Model;

namespace RigSight.App.Pages;

public sealed record SettingsEntry(SettingsSection Section, string Title);

public partial class SettingsPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly SettingsContext _context;
    private SettingsSection? _current;

    public SettingsPage(AppServices services, INavigator navigator)
    {
        _services = services;
        _ = navigator; // 設定の中から別のページへは移らない
        _context = new SettingsContext(services, Commit);
        InitializeComponent();
        SettingsSections.ItemsSource = Visible();
    }

    /// <summary>自動起動のタスクの窓口。null なら「この版では使えません」と出してスイッチを無効にする。</summary>
    public static IAutoStart? AutoStart { get; set; }

    /// <summary>登録に失敗しているホットキーの設定の名前(HotkeySettings のプロパティ名。例: "OverlayToggle")。</summary>
    public static Func<IReadOnlyCollection<string>>? HotkeyFailures { get; set; }

    /// <summary>ホットキーの欄で組み合わせを押している間(true)は、登録済みのホットキーを止めてもらう(常駐の側がつなぐ)。</summary>
    public static Action<bool>? HotkeyCapturing { get; set; }

    public static IReadOnlyList<SettingsEntry> Entries { get; } =
    [
        new(SettingsSection.General, "一般"),
        new(SettingsSection.SamplingAndLog, "取得とログ"),
        new(SettingsSection.Skin, "スキン"),
        new(SettingsSection.TrayAndAutoStart, "トレイと自動起動"),
        new(SettingsSection.Hotkeys, "ホットキー"),
        new(SettingsSection.Mini, "小窓"),
        new(SettingsSection.Overlay, "オーバーレイ"),
        new(SettingsSection.SessionsAndDiagnosis, "セッションと診断"),
        new(SettingsSection.Energy, "電力量"),
        new(SettingsSection.ConfigChanges, "構成の変化"),
        new(SettingsSection.Remote, "スマホで見る"),
        new(SettingsSection.About, "このソフトについて"),
    ];

    /// <summary>出す分類。「スマホで見る」は待ち受けの口がある時だけ。</summary>
    private List<SettingsEntry> Visible() => [.. Entries.Where(e => e.Section != SettingsSection.Remote || _services.Lan is not null)];

    // ---- IPage ----

    public void OnShown(object? arg)
    {
        if (arg is SettingsSection section)
        {
            Open(section);
        }
        else
        {
            // 窓を出し直したときなど: 選んでいた分類を、今の設定で作り直す
            Open(_current ?? SettingsSection.General);
        }
    }

    public void OnHidden()
    {
    }

    public void OnSample(SampleBatch batch)
    {
    }

    public void OnCatalogChanged()
    {
        // センサーの一覧を使う分類だけ作り直す
        if (_current is SettingsSection.SamplingAndLog or SettingsSection.TrayAndAutoStart)
        {
            Build(_current.Value);
        }
    }

    // ---- 分類 ----

    private void Open(SettingsSection section)
    {
        // 撮影が後から口を足すことがあるので、開くたびに出す分類を確かめる。出せない分類は「一般」へ
        var visible = Visible();
        if (SettingsSections.ItemsSource is not List<SettingsEntry> shown || !shown.SequenceEqual(visible))
        {
            SettingsSections.ItemsSource = visible;
        }
        var entry = visible.FirstOrDefault(e => e.Section == section) ?? visible[0];
        if (!ReferenceEquals(SettingsSections.SelectedItem, entry))
        {
            // 選択の変化から Build が呼ばれる
            SettingsSections.SelectedItem = entry;
        }
        else
        {
            Build(entry.Section);
        }
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SettingsSections.SelectedItem is SettingsEntry entry)
        {
            Build(entry.Section);
        }
    }

    private void Build(SettingsSection section)
    {
        _current = section;
        SectionTitle.Text = Entries.First(e => e.Section == section).Title;
        FrameworkElement view = section switch
        {
            SettingsSection.General => new GeneralSettingsView(_context),
            SettingsSection.SamplingAndLog => new LogSettingsView(_context),
            SettingsSection.Skin => new SkinSettingsView(_context),
            SettingsSection.TrayAndAutoStart => new TraySettingsView(_context, AutoStart),
            SettingsSection.Hotkeys => new HotkeySettingsView(_context, HotkeyFailures, HotkeyCapturing),
            SettingsSection.Mini => new MiniSettingsView(_services),
            SettingsSection.Overlay => new OverlaySettingsView(_services),
            SettingsSection.SessionsAndDiagnosis => new SessionSettingsView(_context),
            SettingsSection.Energy => new EnergySettingsView(_context),
            SettingsSection.ConfigChanges => new ConfigChangesView(_context),
            SettingsSection.Remote when _services.Lan is { } lan => new RemoteSettingsView(lan),
            _ => new AboutView(),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(view, "Settings." + section);
        SectionHost.Content = view;
    }

    /// <summary>保存する。失敗したら理由を赤字で出し、ファイルから読み直して今の分類を作り直す。</summary>
    internal bool Commit()
    {
        if (_services.Commit())
        {
            Ui.Show(SaveError, null);
            return true;
        }
        Ui.Show(SaveError, $"保存できませんでした({_services.LastSaveError})");
        _services.ReloadSettings();
        // 操作のさなかの部品を消さないよう、作り直しは操作の後に行う
        Dispatcher.BeginInvoke(() =>
        {
            if (_current is { } s)
            {
                Build(s);
            }
        }, DispatcherPriority.Background);
        return false;
    }
}
