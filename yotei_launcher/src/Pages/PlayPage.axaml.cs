using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Yotei;

public partial class PlayPage : Page
{
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(30) };
    public PlayPage() { InitializeComponent(); clock.Tick += (_, _) => Draw(); }
    public override void Shown() { M.PropertyChanged += Follow; clock.Start(); Draw(); }
    public override void Left() { M.PropertyChanged -= Follow; clock.Stop(); }
    // Scale hero type and measure cleanly from 1040x680 up to 2560x1440.
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var w = e.NewSize.Width;
        var titleSize = w > 1050 ? 106 : w < 640 ? 70 : 84;
        Title1.FontSize = Title2.FontSize = titleSize;
        Title2.Margin = new(-2, -Math.Round(titleSize * 0.45), 0, -Math.Round(titleSize * 0.14));
        PlayBtn.FontSize = w > 1050 ? 28 : w < 640 ? 22 : 25;
        PlayBtn.Padding = w > 1050 ? new(58, 22) : w < 640 ? new(42, 16) : new(48, 18);
    }
    void Follow(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Draw();

    void Draw()
    {
        var (s, info, game) = (M.S, M.Info, M.Game);
        Setup.IsVisible = !M.Ready;
        Intro.IsVisible = !M.Ready;
        Intro.Text = M.Exe == null ? "准备好以下两项后即可开始游玩。" : "请将游戏文件放入 “game” 文件夹，或选择游戏目录。";
        Summary.IsVisible = M.Ready;
        var native = M.RenderSize == M.OutputSize;
        Scaler.Content = native ? "原生分辨率" : M.UpscalerName;
        SourceSize.Text = native ? "" : $"渲染自 {M.RenderSize}";
        Tracing.Content = s.RayTracing ? "硬件光追（已开启）" : "已关闭";
        Generation.Content = M.DlssGenerates ? $"NVIDIA DLSS {s.DlssFrameGenMult}× 帧生成"
            : M.Generates ? $"AMD FSR 补帧（最高 {s.FrameGenMax} %）" : "已关闭";
        InputDevice.Content = M.Pad?.Name ?? "键盘与鼠标";
        var hasExe = M.Exe != null;
        ExeOk.IsVisible = hasExe; ExeFind.IsVisible = !hasExe; ExeText.Text = hasExe ? $"{M.Exe!.Label}，位于启动器目录" : $"请在“版本”页下载，或放入 {Emulator.Root}";
        GameOk.IsVisible = info.GameOk; GameFind.IsVisible = !info.GameOk; GameText.Text = info.GameOk ? info.GameDir : $"请将游戏放入 {Emulator.GameFolder}（需包含 eboot.bin）。";
        ExeFind.Classes.Set("ink", !hasExe); GameOpen.Classes.Set("ink", hasExe);
        StyleStep(ExeStep, ExeStepText, hasExe, "1");
        StyleStep(GameStep, GameStepText, info.GameOk, "2");
        var wrong = info.GameOk && !Logic.Knows(info.PatchVersion) ? $"当前游戏版本为 {info.GameVersion}。分辨率、帧率与细节补丁仅适配 {Logic.GameVersion} 和 {Logic.NewerVersion}。" : M.PatchWarning;
        Wrong.IsVisible = wrong != null;
        Wrong.Text = wrong;

        (Line1.Text, Line2.Text) = !M.Ready ? (hasExe ? "缺少游戏文件" : "缺少必要文件", "放好文件后切回本页会自动检测")
            : M.Busy ? ("正在启动…", "首次启动或预热着色器时窗口可能短暂黑屏")
            : game.Kind == GameKind.Running ? ($"已游玩 {Since(DateTime.Now - game.Since)}", "退出游戏后启动器会自动恢复")
            : game.Kind == GameKind.Other ? ("模拟器已在运行", "请先关闭正在运行的模拟器")
            : (s.Backup ? "启动前将自动备份存档" : "未开启启动前自动备份", $"游戏版本 {(info.GameVersion == "" ? "未知" : info.GameVersion)}");

        PlayBtn.Classes.Set("playing", game.Kind == GameKind.Running);
        StateDot.IsVisible = M.Busy || game.Kind is GameKind.Running or GameKind.Other;
        StateDot.Fill = M.Busy ? Paint("Ginkgo") : game.Kind == GameKind.Running ? Paint("Good") : Paint("Warn");

        Problem.IsVisible = game.Kind == GameKind.Failed;
        var badKey = game.Tail.Contains("Invalid input mapping");
        var badConfig = game.Tail.Contains(": wrong value for "); // the emulator read config.json and stopped
        ProblemHead.Text = $"游戏异常退出（错误码 0x{game.Code:X}）。";
        ProblemText.Text = game.Tail == "" ? "模拟器未输出错误信息。" : game.Tail;
        ProblemHelp.Text = badKey ? "当前模拟器不识别某项按键映射，请前往“控制”页重新设置。"
            : badConfig ? "请检查启动器目录中 config.json 里的该项配置后重试。"
            : s.Logs ? $"日志已保存至启动器目录的 {(M.Modern ? "_kyty.txt" : "_kyty_launcher.txt")}。" : "可再试一次；如果再次崩溃，请点击下方开启日志以排查原因。";
        ToKeys.IsVisible = badKey;
        Retry.IsVisible = !badKey && !badConfig && !s.Logs;
    }

    static string Since(TimeSpan t) => t.TotalMinutes < 1 ? "不到 1 分钟" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} 分钟" : $"{(int)t.TotalHours} 小时 {t.Minutes} 分钟";

    void OnOutput(object? sender, RoutedEventArgs e) => M.Go("picture", "Output");
    void OnScaler(object? sender, RoutedEventArgs e) => M.Go("picture", M.RenderSize == M.OutputSize ? "Scale" : "Upscaler");
    void OnTracing(object? sender, RoutedEventArgs e) => M.Go("picture", "RayTracing");
    void OnFrames(object? sender, RoutedEventArgs e) => M.Go("picture", "FrameGen");
    void OnInput(object? sender, RoutedEventArgs e) => M.Go("controls", M.Pad == null ? "keyboard" : "pad");

    void StyleStep(Border badge, TextBlock label, bool ok, string num)
    {
        badge.Background = Paint(ok ? "GoodBg" : "Sunk");
        label.Foreground = Paint(ok ? "Good" : "Text");
        label.Text = ok ? "✓" : num;
    }
    Avalonia.Media.IBrush? Paint(string key) => this.TryFindResource(key, ActualThemeVariant, out var b) ? b as Avalonia.Media.IBrush : null;

    async void OnPlay(object? sender, RoutedEventArgs e) => await M.Play();
    async void OnRetry(object? sender, RoutedEventArgs e) { M.S.Logs = true; await M.Play(); }
    void OnKeys(object? sender, RoutedEventArgs e) => M.Go("controls", "keyboard");
    async void OnCopy(object? sender, RoutedEventArgs e) => await Clipboards.Put(this, M, $"Code 0x{M.Game.Code:X}\n{M.Game.Tail}");
    async void OnFolder(object? sender, RoutedEventArgs e) => await M.Try(() => { M.Emulator.OpenFolder("emulator"); return Task.CompletedTask; });
    void OnGetExe(object? sender, RoutedEventArgs e) => M.Go("versions");
    async void OnGameFolder(object? sender, RoutedEventArgs e) => await M.Try(() => { M.Emulator.OpenFolder("game"); return Task.CompletedTask; });
    async void OnFindGame(object? sender, RoutedEventArgs e) => await M.Try(() => Folders.Choose(this, M, "gameDir"));
}
