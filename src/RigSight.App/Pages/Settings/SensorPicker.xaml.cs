// センサーを1つ選ぶ部品の中身: 選べる物(代表センサーの役割 + 全センサー)を作り、打った文字で絞り込む。
// 選んだ値は「値の参照」(役割の ID かセンサーの鍵)で持つ。今の一覧に無い参照は「センサーが見つからない」として先頭に出す。
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using RigSight.Core.Catalog;
using RigSight.Core.Format;
using RigSight.Core.Model;

namespace RigSight.App.Pages.Settings;

/// <param name="Ref">値の参照(役割の ID かセンサーの鍵)。</param>
/// <param name="Kind">センサーの種類。分からなければ null。</param>
public sealed record SensorChoice(string Ref, string Title, string Detail, SensorKind? Kind)
{
    public const string MissingText = "センサーが見つからない";

    /// <summary>選べる物: 1つの値になる代表センサーの役割(表の順)と、合成でない全センサー(一覧の順)。</summary>
    public static List<SensorChoice> Build(SensorCatalog catalog, string? current)
    {
        var list = new List<SensorChoice>();
        // FPS は測っている間だけ選べる(オフの間に選んでも「—」になるだけなので出さない)
        foreach (var role in Roles.All.Where(r => !r.IsList && (!Roles.IsFps(r.Id) || catalog.Resolve(r.Id) is not null)))
        {
            var key = catalog.Resolve(role.Id);
            list.Add(new SensorChoice(role.Id, role.Label,
                "代表センサー ・ " + (key is { } k ? catalog.DisplayName(k) : ValueFormat.NoValue), role.Kind));
        }
        foreach (var s in catalog.Sensors.Where(s => !s.Key.IsSynthetic))
        {
            list.Add(new SensorChoice(s.Key.Identifier, catalog.DisplayName(s.Key),
                $"{s.HardwareName} ・ {ValueFormat.KindLabel(s.Kind)}", s.Kind));
        }
        if (!string.IsNullOrEmpty(current) && !list.Any(c => c.Ref == current))
        {
            list.Insert(0, new SensorChoice(current, current, MissingText, null));
        }
        return list;
    }

    /// <summary>値の参照の表示名(役割は役割の名前、鍵は別名か LHM の名前。一覧に無い鍵は鍵の文字列)。</summary>
    public static string NameOf(SensorCatalog catalog, string valueRef) =>
        Roles.Find(valueRef) is { } role ? role.Label : catalog.DisplayName(new SensorKey(valueRef));

    /// <summary>値の参照の種類。役割は表から、鍵は今の一覧から。分からなければ null。</summary>
    public static SensorKind? KindOf(SensorCatalog catalog, string valueRef) =>
        Roles.Find(valueRef) is { } role ? role.Kind : catalog.Find(new SensorKey(valueRef))?.Kind;
}

public partial class SensorPicker : UserControl
{
    private List<SensorChoice> _items = [];
    private ICollectionView? _view;
    private bool _quiet;

    public SensorPicker()
    {
        InitializeComponent();
    }

    /// <summary>選んだ値の参照。まだ選んでいなければ null。</summary>
    public string? SelectedRef { get; private set; }

    public SensorChoice? Selected => _items.FirstOrDefault(c => c.Ref == SelectedRef);

    /// <summary>利用者が選んだ(読み込みで入れたときは来ない)。</summary>
    public event Action<SensorChoice>? Picked;

    public void Load(SensorCatalog catalog, string? selectedRef)
    {
        _quiet = true;
        _items = SensorChoice.Build(catalog, selectedRef);
        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = Matches;
        Choices.ItemsSource = _view;
        SelectedRef = selectedRef;
        Filter.Text = "";
        SelectCurrent();
        _quiet = false;
    }

    private bool Matches(object o)
    {
        var text = Filter.Text.Trim();
        return text.Length == 0 || o is SensorChoice c
            && (c.Title.Contains(text, StringComparison.OrdinalIgnoreCase) || c.Detail.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    private void SelectCurrent()
    {
        var current = _items.FirstOrDefault(c => c.Ref == SelectedRef);
        Choices.SelectedItem = current;
        if (current is not null)
        {
            Choices.ScrollIntoView(current);
        }
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        FilterHint.Visibility = Filter.Text.Length == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        if (_view is null)
        {
            return;
        }
        _quiet = true;
        _view.Refresh();
        SelectCurrent();
        _quiet = false;
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        // ↓ で一覧へ移る
        if (e.Key == Key.Down && Choices.Items.Count > 0)
        {
            Choices.Focus();
            if (Choices.SelectedIndex < 0)
            {
                Choices.SelectedIndex = 0;
            }
            (Choices.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, Choices.SelectedIndex)) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 絞り込みで選んだ物が隠れたときは選択を消さない
        if (_quiet || Choices.SelectedItem is not SensorChoice choice || choice.Ref == SelectedRef)
        {
            return;
        }
        SelectedRef = choice.Ref;
        Picked?.Invoke(choice);
    }
}
