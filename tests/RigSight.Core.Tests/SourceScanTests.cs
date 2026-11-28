// src/ の下のソースに、逸脱不可要件に触れる文字列と、決まった場所以外の色の値が無いことを検索で確かめる。
// 仕様書 AC-21・AC-64、画面設計書 AC-G3。検索の対象は src/ の *.cs と *.xaml だけ。
using System.Text.RegularExpressions;

namespace RigSight.Core.Tests;

public sealed partial class SourceScanTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RigSight.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("RigSight.slnx が見つかりません");
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            .Where(p => !p.Contains(@"\bin\", StringComparison.Ordinal) && !p.Contains(@"\obj\", StringComparison.Ordinal));

    public static TheoryData<string> BannedWords =>
    [
        // AC-21
        "SetSoftware", "SetDefault", "SetWindowsHookEx", "SetWinEventHook", "ReadProcessMemory", "WriteProcessMemory",
        "SendInput", "HttpClient", "WinRing0", "SerialNumber", "ProcessorId", "MACAddress", "IdentifyingNumber", @"C:\Users\",
        // AC-64
        "OpenProcess", "GetProcessById", "TotalProcessorTime",
        // 追加: WMI の全項目の取得と、影の効果
        "SELECT *", "DropShadowEffect",
    ];

    [Theory]
    [MemberData(nameof(BannedWords))]
    public void Source_BannedWord_IsAbsent(string word)
    {
        // 通信は App の Net フォルダの中だけ
        var net = Path.Combine(Root, "src", "RigSight.App", "Net") + Path.DirectorySeparatorChar;
        var hits = SourceFiles()
            .Where(p => !(word == "HttpClient" && p.StartsWith(net, StringComparison.OrdinalIgnoreCase)))
            .Where(p => File.ReadAllText(p).Contains(word, StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(Root, p))
            .ToList();
        Assert.True(hits.Count == 0, $"「{word}」が見つかりました: {string.Join(", ", hits)}");
    }

    [GeneratedRegex(@"#[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?\b|#[0-9A-Fa-f]{3}\b|\bColors\.[A-Z]|\bBrushes\.[A-Z]")]
    private static partial Regex ColorLiteral();

    [Fact]
    public void Source_ColorLiterals_OnlyInThemes()
    {
        var themes = Path.Combine(Root, "src", "RigSight.App", "Themes") + Path.DirectorySeparatorChar;
        var hits = new List<string>();
        foreach (var path in SourceFiles().Where(p => !p.StartsWith(themes, StringComparison.OrdinalIgnoreCase)))
        {
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                if (ColorLiteral().IsMatch(lines[i]))
                {
                    hits.Add($"{Path.GetRelativePath(Root, path)}:{i + 1}");
                }
            }
        }
        Assert.True(hits.Count == 0, "色の値が Themes 以外にあります: " + string.Join(", ", hits.Take(20)));
    }

    [Fact]
    public void Source_PInvoke_OnlyInNativeFolders()
    {
        var hits = SourceFiles()
            .Where(p => !p.Contains(@"\Native\", StringComparison.Ordinal))
            .Where(p => Regex.IsMatch(File.ReadAllText(p), @"\[(LibraryImport|DllImport)\("))
            .Select(p => Path.GetRelativePath(Root, p))
            .ToList();
        Assert.True(hits.Count == 0, "Native フォルダの外に P/Invoke があります: " + string.Join(", ", hits));
    }
}
