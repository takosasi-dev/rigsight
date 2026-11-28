// 放置中の高負荷の通知(FR-91): 最後の入力から決めた分だけたっていて、CPU 全体か GPU のどれかの使用率が高い状態が続いたら1回知らせる。
// 最後の入力の時刻は呼び側が渡す(ここでは Win32 を呼ばない)。入力が戻ったら数え直し、次の通知は前の通知から 60 分あける。
using System.Globalization;
using RigSight.Core.Catalog;
using RigSight.Core.Model;
using RigSight.Core.Sessions;
using RigSight.Core.Settings;

namespace RigSight.Core.Watch;

public sealed record IdleLoadNotice(string Title, string Body);

public sealed class IdleLoadWatcher
{
    public static readonly TimeSpan NotifyInterval = TimeSpan.FromMinutes(60);

    // 仕様書に通知の文が無いので、ここで決めた(報告済み)
    public const string Title = "RigSight";

    private readonly object _gate = new();
    private IdleAlertSettings _settings = new();
    private DateTime? _highSince;
    private DateTime? _lastNotified;

    public void Configure(IdleAlertSettings settings)
    {
        lock (_gate)
        {
            _settings = new IdleAlertSettings
            {
                Enabled = settings.Enabled,
                IdleMinutes = settings.IdleMinutes,
                LoadPct = settings.LoadPct,
                SustainMinutes = settings.SustainMinutes,
            };
            _highSince = null;
        }
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    public static string Body(int sustainMinutes, IReadOnlyList<string>? topCpuProcessNames)
    {
        var body = string.Create(CultureInfo.InvariantCulture, $"操作の無い間に、使用率の高い状態が {sustainMinutes} 分続いています");
        return topCpuProcessNames is { Count: > 0 } names
            ? body + "(CPU 使用率の上位: " + string.Join("、", names.Take(3)) + ")"
            : body;
    }

    /// <summary>取得スレッドから。通知するときだけ文面を返す。topCpuProcessNames は重いプロセスの一覧が使える PC で渡す。</summary>
    public IdleLoadNotice? OnSample(SampleBatch batch, ISensorDirectory directory, DateTime lastInputUtc, IReadOnlyList<string>? topCpuProcessNames = null)
    {
        lock (_gate)
        {
            if (!_settings.Enabled)
            {
                _highSince = null;
                return null;
            }
            var at = batch.UtcAt;
            double pct = _settings.LoadPct;
            var cpu = directory.Representative(RoleIds.CpuLoad) is { } k ? batch.Values.GetValueOrDefault(k) : null;
            var high = cpu >= pct || GpuReadings.Read(directory, batch).Any(g => g.LoadPct >= pct);
            if (!high)
            {
                _highSince = null;
                return null;
            }
            // 入力が戻ったら、そこから数え直す(入力の時刻は取得ごとに少しずれて届くので、一致では比べない)
            _highSince = Max(_highSince ?? at, lastInputUtc);
            var idle = at - lastInputUtc >= TimeSpan.FromMinutes(_settings.IdleMinutes);
            var sustained = at - _highSince >= TimeSpan.FromMinutes(_settings.SustainMinutes);
            var rested = _lastNotified is not { } last || at - last >= NotifyInterval;
            if (!idle || !sustained || !rested)
            {
                return null;
            }
            _lastNotified = at;
            return new IdleLoadNotice(Title, Body(_settings.SustainMinutes, topCpuProcessNames));
        }
    }
}
