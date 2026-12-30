using System.ComponentModel;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace Yotei;

public partial class SystemPage : Page
{
    public static readonly Choice[] Holds = [new("auto", "仅大着色器暂停（推荐）"), new("always", "全部暂停"), new("never", "永不暂停")];
    public static readonly Choice[] Guards = [new(0, "关闭"), new(1, "仅运动矢量"), new(2, "全部检查（较慢）")];
    public static readonly Choice[] Emitters = [new(0, "关闭"), new(1, "已验证位置"), new(3, "全部位置")];
    public static readonly Choice[] Outputs = [new("TV", "电视 / 立体声扬声器"), new("Headphones", "耳机"), new("SoundBar", "条形音箱 (5.1)"), new("AVReceiver", "功放 (7.1)")];
    public static readonly Choice[] Languages =
    [
        new(0, "日语"), new(1, "英语（美式）"), new(2, "法语"), new(3, "西班牙语"), new(4, "德语"), new(5, "意大利语"), new(6, "荷兰语"), new(7, "葡萄牙语"), new(8, "俄语"),
        new(9, "韩语"), new(10, "繁体中文"), new(11, "简体中文"), new(16, "波兰语"), new(17, "葡萄牙语（巴西）"), new(18, "英语（英式）"), new(19, "土耳其语"),
        new(20, "西班牙语（拉美）"), new(21, "阿拉伯语"),
    ];
    Info? known;
    string[] lines = [];
    readonly Dictionary<string, (Row Row, CheckBox Box)> patches = [];

    public SystemPage() => InitializeComponent();
    public override void Shown()
    {
        // A saved number above this PC's own must not be cut down just by looking at it.
        Threads.Maximum = Math.Max(Math.Max(1, M.Info.Threads - 1), M.S.ShaderThreads);
        M.PropertyChanged += Follow;
        Follow(null, null);
    }
    public override void Left() => M.PropertyChanged -= Follow;

    void Follow(object? sender, PropertyChangedEventArgs? e)
    {
        if (known != M.Info)
        {
            known = M.Info;
            Versions.ItemsSource = known.Exes.Select(x => new Choice(x.Name, x.Label)).Prepend(new("", "始终使用最新")).ToArray();
            Cards.ItemsSource = known.Gpus.Select((name, i) => new Choice(i, $"{i}: {name}")).Prepend(new(-1, "自动")).ToArray();
            MakePatches(known.Patches.Where(p => !p.Picture).ToArray());
        }
        var refused = M.Refused;
        foreach (var (file, (row, box)) in patches)
        {
            row.Warn = refused.GetValueOrDefault(file);
            row.Usable = row.Warn == null || M.S.Patches.Contains(file); // one that stopped fitting can still be switched off
            box.IsChecked = M.S.Patches.Contains(file);
        }
        ShowCommand();
    }

    /// Made anew only when the files changed, so a switch keeps the focus.
    void MakePatches(GamePatch[] files)
    {
        if (PatchRows.Children.Count > 0 && files.Select(p => p.File + p.Title + p.Text).SequenceEqual(patches.Select(p => p.Key + p.Value.Row.Title + p.Value.Row.Help))) return;
        PatchRows.Children.Clear();
        patches.Clear();
        foreach (var p in files)
        {
            var box = new CheckBox();
            box.Click += (_, _) => M.S.Patches = box.IsChecked == true ? [.. M.S.Patches, p.File] : M.S.Patches.Where(f => f != p.File).ToArray();
            patches[p.File] = (new Row { Title = p.Title, Help = p.Text, Content = box }, box);
            AutomationProperties.SetName(box, p.Title);
            PatchRows.Children.Add(patches[p.File].Row);
        }
        if (files.Length == 0) PatchRows.Children.Add(new Row { Title = "暂无扩展补丁", Help = "将 .json 补丁放入 game_patches 目录即可在此显示。" });
        PatchRows.Children[^1].Classes.Add("last");
    }

    /// Lines that were not there before are marked and scrolled into view.
    void ShowCommand()
    {
        var next = M.CommandText.Split('\n');
        if (next.SequenceEqual(lines)) return;
        var before = lines;
        lines = next;
        var (inlines, at, mark) = (new InlineCollection(), 0, -1);
        foreach (var line in next)
        {
            var run = new Run(line);
            if (before.Length > 0 && line != "" && !before.Contains(line))
            {
                run.Background = Paint("Ginkgo");
                run.Foreground = Paint("Ink");
                if (mark < 0) mark = at;
            }
            if (at > 0) inlines.Add(new Run("\n"));
            inlines.Add(run);
            at += line.Length + 1;
        }
        Command.Inlines = inlines;
        if (mark >= 0) Dispatcher.UIThread.Post(() =>
        {
            if (lines == next) Scroller.Offset = new(0, Command.TextLayout.HitTestTextPosition(mark).Top + Command.Padding.Top - Scroller.Viewport.Height / 2);
        }, DispatcherPriority.Loaded);
    }
    IBrush? Paint(string name) => this.TryFindResource(name, out var brush) ? brush as IBrush : null;

    async void OnChoose(object? sender, RoutedEventArgs e) { var m = M; await m.Try(() => Folders.Choose(this, m, (string)((Button)sender!).Tag!)); }
    void OnAutomatic(object? sender, RoutedEventArgs e)
    {
        switch ((string)((Button)sender!).Tag!) { case "gameDir": M.S.GameDir = ""; break; case "updateDir": M.S.UpdateDir = ""; break; case "dlssDir": M.S.DlssDir = ""; break; default: M.S.FsrDir = ""; break; }
        _ = M.Try(M.Look);
    }
    async void OnFolder(object? sender, RoutedEventArgs e) => await M.Try(() => { M.Emulator.OpenFolder("emulator"); return Task.CompletedTask; });
    void OnPauseReset(object? sender, RoutedEventArgs e)
    {
        var (m, before) = (M, M.S.Copy());
        m.StandardPause();
        m.Toast("已恢复默认暂停阈值。", "撤销", () => { m.Use(before); m.Save(); });
    }
    void OnAdvanced(object? sender, RoutedEventArgs e)
    {
        AdvancedValues.IsVisible = !AdvancedValues.IsVisible;
        AdvancedButton.Content = AdvancedValues.IsVisible ? "收起" : "展开";
    }
    void OnAdvancedReset(object? sender, RoutedEventArgs e)
    {
        var (m, before) = (M, M.S.Copy());
        m.StandardAdvanced();
        m.Toast("已恢复高级设置默认值。", "撤销", () => { m.Use(before); m.Save(); });
    }
    async void OnCopy(object? sender, RoutedEventArgs e) => await Clipboards.Put(this, M, M.CommandText);
}

public sealed partial class Model
{
    const string NotFound = "未找到";
    public string EmulatorPlace => "启动器、模拟器、存档与配置（config.json）位于：\n" + Emulator.Root;
    public string? EmulatorMissing => Exe != null ? null : "目录中未找到 kyty_emulator.exe。";
    public string VersionHelp => $"所有版本共用存档与着色器缓存。当前启动器版本：{Emulator.LauncherVersion}（DLSS-G 汉化版）。";
    public string GamePlace => Info.GameOk ? Info.GameDir : S.GameDir != "" ? Emulator.Full(S.GameDir) : "请放入 " + Emulator.GameFolder;
    public string? GameMissing => Info.GameOk ? null : NotFound;
    public string UpdatePlace => S.UpdateDir == "" ? "升级补丁文件夹（结构与游戏本体相同，含 eboot.bin），用于覆盖原版文件而不改动本体。"
        : Emulator.Full(S.UpdateDir) + (Info.UpdateDir != "" && Info.GameVersion != "" ? $"\n加载升级后版本：{Info.GameVersion}。" : "");
    public string? UpdateMissing => S.UpdateDir == "" || Info.UpdateDir != "" ? null : Directory.Exists(Emulator.Full(S.UpdateDir)) ? "该升级补丁属于其他游戏。" : NotFound;
    public string DlssPlace => Place("NVIDIA DLSS 文件", "dlss", S.DlssDir, Info.DlssDir);
    public string? DlssMissing => HasDlss ? null : NotFound;
    public string FsrPlace => Place("AMD FidelityFX 文件", "fsr", S.FsrDir, Info.FsrDir);
    static string Place(string what, string folder, string chosen, string found) => chosen != "" ? $"{what}（手动指定目录）：\n{Emulator.Full(chosen)}"
        : found != "" ? $"{what}（已自动识别）：\n{found}" : $"可在“版本”页下载，或放入 {Path.Combine(Emulator.Root, folder)} 目录。";
    public string? FsrMissing => HasFsr ? null : NotFound;
    public string ThreadsHelp => $"当前处理器共有 {Info.Threads} 个逻辑线程。";
    public string CommandName => Modern ? "config.json" : "启动命令";
    public string CommandHelp => (Modern ? "模拟器直接读取此文件，手动编辑同样生效。" : "旧版模拟器不支持 config.json，将通过命令行传参。") + " 分辨率、帧率与世界细节写入 game_patch.json。";

    // ---- the automatic pause ----
    public bool HoldsForBig => S.Compile == "auto";
    static readonly Settings Standard = new();
    public bool PauseChanged => (S.WaitWords, S.DrawWords, S.SumWords, S.LeaveOutDraws, S.SkipNonPausing) != (Standard.WaitWords, Standard.DrawWords, Standard.SumWords, Standard.LeaveOutDraws, Standard.SkipNonPausing);
    public string PauseTitle => PauseChanged ? "已修改默认阈值" : "当前为默认值";
    public void StandardPause() => (S.WaitWords, S.DrawWords, S.SumWords, S.LeaveOutDraws, S.SkipNonPausing) = (Standard.WaitWords, Standard.DrawWords, Standard.SumWords, Standard.LeaveOutDraws, Standard.SkipNonPausing);

    // ---- the advanced settings ----
    public bool AdvancedChanged { get { var (now, standard) = (S.ToNode(), Standard.ToNode()); return Settings.Advanced.Any(k => !JsonNode.DeepEquals(now[k], standard[k])); } }
    public string AdvancedTitle => AdvancedChanged ? "已修改高级参数" : "性能与排障开关";
    public void StandardAdvanced()
    {
        var (now, standard) = (S.ToNode(), Standard.ToNode());
        foreach (var key in Settings.Advanced) now[key] = standard[key]!.DeepClone();
        Use(Settings.Parse(now));
        Save();
    }

    // ---- extra game patches ----
    /// File name and the reason for every one that cannot be used now.
    public Dictionary<string, string> Refused => Patches.Combine(S, Info.Patches, Info.PatchVersion).Refused;
    /// Those the player wants and does not get.
    public string? PatchWarning
    {
        get
        {
            var refused = Refused;
            var lost = Info.Patches.Where(p => !p.Picture && S.Patches.Contains(p.File) && refused.ContainsKey(p.File)).Select(p => $"“{p.Title}”").ToArray();
            return lost.Length == 0 ? null : $"扩展补丁 {string.Join("、", lost)} 与当前设置冲突未能加载，请前往“系统”页查看原因。";
        }
    }
    /// Also when a card is set that is gone, so that it can be changed back.
    public bool AskForGpu => Info.Gpus.Length > 1 || S.Gpu >= 0;
}
