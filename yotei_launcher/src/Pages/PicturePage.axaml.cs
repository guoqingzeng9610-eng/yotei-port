using System.ComponentModel;
using System.Text.RegularExpressions;
using Avalonia.Interactivity;

namespace Yotei;

public partial class PicturePage : Page
{
    public static readonly Choice[] Outputs = Logic.Outputs.Select(o => new Choice(o.Id, o.Name, new Pixels(o.W, o.H).ToString())).ToArray();
    public static readonly Choice[] Scales = Logic.Scales.Select(x => new Choice(x.Id, x.Name)).ToArray();
    public static readonly Choice[] Upscalers = [new("dlss", "DLSS"), new("game", "FSR 3")];
    public static readonly Choice[] Limits = [new(30, "30"), new(60, "60")];
    public static readonly Choice[] DlssMults = [new(2, "2×"), new(3, "3×"), new(4, "4×")];
    public static readonly Choice[] Syncs = [new("Mailbox", "Mailbox（推荐）"), new("Fifo", "Fifo（垂直同步）"), new("Immediate", "Immediate（无同步）")];
    public static readonly Choice[] Details = Logic.Details.Select(d => new Choice(d.Id, d.Name)).ToArray();
    public static readonly Choice[] Textures = [new(0, "原版最高"), new(1, "清晰（标准）"), new(2, "中等"), new(3, "柔和"), new(4, "极低")];

    public PicturePage() => InitializeComponent();
    public override void Shown() { M.PropertyChanged += Follow; Follow(null, null); }
    public override void Left() => M.PropertyChanged -= Follow;

    void Follow(object? sender, PropertyChangedEventArgs? e)
    {
        foreach (var c in Scales) c.Sub = Logic.RenderSize(M.S, (string)c.Value).ToString();
    }

    async void OnGetDlss(object? sender, RoutedEventArgs e) => await M.GetDlss();
    async void OnGetFsr(object? sender, RoutedEventArgs e) => await M.GetFsr();
    async void OnLicence(object? sender, RoutedEventArgs e) { if ((sender as Avalonia.Controls.Control)?.Tag is Kit kit) await M.Browse(kit.Licence); }

    void OnSuggest(object? sender, RoutedEventArgs e)
    {
        var (m, before) = (M, M.S.Copy());
        Logic.Suggest(m.S, m.Info);
        m.Toast("已按显卡和屏幕推荐设置（仅供参考）。", "撤销", () => { m.Use(before); m.Save(); });
    }
}

public sealed partial class Model
{
    public string PcLine
    {
        get
        {
            var (pc, parts) = (Info.Pc, new List<string>());
            if (pc.Gpu != "") parts.Add(pc.Gpu + (pc.Vram > 0 ? $"（{pc.Vram}\u00a0GB 显存）" : ""));
            if (pc.Cpu != "") parts.Add(Regex.Replace(pc.Cpu, @"\s+\d+-Core Processor.*|\s+CPU @.*", "", RegexOptions.IgnoreCase));
            if (pc.Ram > 0) parts.Add($"{pc.Ram}\u00a0GB\u00a0内存");
            parts.Add($"{Info.Screen}\u00a0显示器");
            return string.Join(" · ", parts);
        }
    }
    public string OutputHelp => "最终输出到屏幕的分辨率。" + (Info.Screen == OutputSize ? "与当前显示器一致。" : $"当前显示器为 {Info.Screen}。");
    public string? ScaleWarn => !AllPatches ? VersionWarn : Info.PatchVersion != Logic.GameVersion ? $"当前游戏版本 {Info.GameVersion}，建议实际测试该分辨率组合。"
        : Logic.IsTested(S) ? null : "该组合未经作者完整测试。";
    public bool AllPatches => Logic.Knows(Info.PatchVersion);
    public string? VersionWarn => AllPatches ? null : $"暂不支持游戏版本 {Info.GameVersion}。";
    public string? UpscalerWarn => HasDlss ? null : "尚未下载 DLSS 文件，当前使用 FSR 3。";
    public string UpscalerHelp => HasDlss ? "DLSS 需 NVIDIA RTX 显卡；FSR 3 为游戏自带超分，支持所有显卡。" : "需要 NVIDIA RTX 显卡。文件来自 NVIDIA，受其许可协议约束。";
    public string? DlssFgWarn => HasStreamline ? null : "未找到 streamline 目录中的 sl.interposer.dll。";
    public string DlssFgHelp => HasStreamline ? "基于 NVIDIA Streamline 原生 DLSS-G + Reflex 低延迟。需 RTX 40/50 显卡并开启 Windows 硬件加速 GPU 计划（HAGS）。开启时会自动关闭 AMD FSR 补帧。" : "请将 Streamline DLL 放入 streamline 目录以启用 NVIDIA DLSS 帧生成。";
    public string? FrameGenWarn => HasFsr ? null : "尚未找到 AMD FidelityFX 文件。";
    public string FrameGenHelp => HasFsr ? "使用 AMD FSR 3.1.6 在真实帧之间插入生成帧。若已开启上方 NVIDIA DLSS 帧生成，此项将自动关闭。" : "需要 AMD FidelityFX 文件，受 AMD 许可协议约束。";

    // What really runs is shown. The player's own choice stays saved for the day the files are there.
    public string RealUpscaler { get => HasDlss ? S.Upscaler : "game"; set { if (HasDlss) S.Upscaler = value; } }
    public bool RealFrameGen { get => Generates; set { if (HasFsr) S.FrameGen = value; } }
    public bool RealDlssFrameGen { get => DlssGenerates; set { if (HasStreamline) S.DlssFrameGen = value; } }

    // ---- the stage ----
    bool Native => RenderSize == OutputSize;
    public string DrawnHead => Native ? "100% 原生像素渲染" : $"实际渲染 {100.0 * RenderSize.W * RenderSize.H / (OutputSize.W * OutputSize.H):0}\u00a0% 像素";
    public string DrawnText => Native ? "画质最锐利，但负载最高。" : $"其余像素由 {UpscalerName} 超分辨率重建。";
    public double MadeShare => DlssGenerates ? 1.0 : Generates ? S.FrameGenMax / 100 : 0;
    public string FramesText => DlssGenerates ? $"开启 NVIDIA DLSS {S.DlssFrameGenMult}× 帧生成：35 真实帧可输出约 {35 * S.DlssFrameGenMult} 帧。"
        : Generates ? $"40 真实帧最高可输出约 {Math.Floor(40 + 0.4 * S.FrameGenMax)} 帧。" : "仅输出真实渲染帧。";
    public string FramesNote => DlssGenerates ? "由 NVIDIA Streamline DLSS-G 与 Reflex 硬件加速插帧。"
        : Generates ? "白色为真实帧，条纹为 AMD FSR 生成帧。" : HasStreamline ? "开启 NVIDIA DLSS 帧生成可大幅提升流畅度。" : HasFsr ? "开启帧生成可让画面更流畅。" : "启用帧生成需要对应的补帧组件。";
}
