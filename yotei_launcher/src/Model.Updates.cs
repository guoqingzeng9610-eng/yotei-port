using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace Yotei;

/// One line in the list of versions. Do: what its button says. Release: null when the version is only on this PC.
public sealed record VersionLine(string Name, bool Pre, string Note, string Do, bool Usable, Release? Release, string? Exe)
{
    public string Spoken => $"{Name}: {Do}";
}

/// DLSS or FSR: what lies in root and what its maker offers.
public sealed class KitState(Kit kit, string from)
{
    public Kit Kit { get; } = kit;
    public KitNews? News;
    public string? Fault;
    Version? have;
    bool newest;

    /// Reads the disk.
    public void Read(string root) { have = Updates.Have(root, Kit); newest = News != null && Updates.IsNewest(root, Kit, News); }
    public bool Wanted => !newest;
    public string Do => newest ? "已安装" : have == null ? "下载" : "更新";
    public string Help(string own)
    {
        var state = have == null ? "未安装。" : newest ? $"已安装：{have}（最新）。" : $"已安装：{have}。" + (News == null ? "" : Kit.TagIsVersion ? $" 可更新至 {News.Tag.TrimStart('v')}。" : " 有新版本可用。");
        return from + "\n" + state + (Fault == null ? "" : "\n" + Fault) + (own == "" ? "" : $"\n当前使用自定义目录：{own}。");
    }
}

public sealed partial class Model
{
    static string Root => Emulator.Root;
    Release[]? releases; // null: not asked yet
    string? quiet; // why GitHub could not be asked
    Version? present;
    string[] kept = [];
    CancellationTokenSource? job;
    string jobName = "";
    long jobDone, jobSize;
    bool unpacking;
    readonly KitState dlss = new(Updates.Dlss, "来自 NVIDIA，受 NVIDIA 许可协议约束。"), fsr = new(Updates.Fsr, "来自 AMD，受 AMD 许可协议约束。");

    public bool Checking { get; private set; }
    public bool MayCheck => !Checking && job == null;
    public bool NeedsRestart { get; private set; }
    /// The last job's fault, until the next one.
    public string? JobFault { get; private set; }

    // ---- what the page shows ----
    public string VersionHead => present == null ? "尚未安装模拟器" : $"当前版本 {present}";
    public string VersionNews => Checking ? "正在连接 GitHub 检查更新…"
        : quiet ?? (releases == null ? "尚未检查更新。"
        : releases.Length == 0 ? "暂无发布版本。"
        : Newer is { } n ? $"发现新版本 {n.Number}。"
        : "当前已是最新版本。");
    Release? Newer => releases?.FirstOrDefault(r => !r.Pre && (present == null || r.Number > present));

    public VersionLine[] VersionLines
    {
        get
        {
            var used = Exe?.Name;
            var lines = new List<(Version Number, VersionLine Line)>();
            string Day(Release? r) => r == null ? "" : r.Date.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + " · ";
            VersionLine Here(string name, Release? r, string place, string exe) => new(name, r?.Pre == true, Day(r) + place, used == exe ? "使用中" : "切换使用", used != exe && job == null, r, exe);
            foreach (var r in releases ?? [])
                if (r.Number != present && !(kept.Contains(r.Number.ToString()) && r.Number < present))
                    lines.Add((r.Number, new(r.Number.ToString(), r.Pre, Day(r) + SaveLine.Megabytes(r.Package.Size), present == null ? "安装" : r.Number > present ? "更新" : "并行安装", job == null && Still, r, null)));
            if (present != null) lines.Add((present, Here(present.ToString(), releases?.FirstOrDefault(r => r.Number == present), "位于启动器目录。", Updates.EmulatorExe)));
            foreach (var name in kept)
                lines.Add((Version.TryParse(name.Split('_')[0], out var v) ? v : new(), Here(name, releases?.FirstOrDefault(r => r.Number.ToString() == name), $"位于 versions/{name}。", $"versions/{name}/{Updates.EmulatorExe}")));
            return lines.OrderByDescending(l => l.Number).Select(l => l.Line).ToArray();
        }
    }

    /// The folder the player chose instead of the launcher's, or "".
    static string Own(string chosen, Kit kit) => Emulator.Full(chosen).Equals(Path.Combine(Root, kit.Folder), StringComparison.OrdinalIgnoreCase) ? "" : chosen;
    public string DlssHelp => dlss.Help(Own(S.DlssDir, Updates.Dlss));
    public string DlssDo => dlss.Do;
    public bool DlssWanted => dlss.Wanted && job == null && Still;
    public string FsrHelp => fsr.Help(Own(S.FsrDir, Updates.Fsr));
    public string FsrDo => fsr.Do;
    public bool FsrWanted => fsr.Wanted && job == null && Still;
    public bool MayFetch => job == null && Still;
    public string PatchHelp => "来自 yotei-port 的最新补丁。不会覆盖你自行修改或添加的文件。";

    public bool HasJob => job != null;
    public bool JobStopping => job?.IsCancellationRequested == true;
    public string JobText => JobStopping ? "正在取消" : unpacking ? $"{jobName}：正在解压校验" : jobSize == 0 ? jobName : $"{jobName}：{Interlocked.Read(ref jobDone) >> 20} / {jobSize >> 20} MB";
    public double JobPart => jobSize == 0 || unpacking ? 0 : 100.0 * Interlocked.Read(ref jobDone) / jobSize;
    public bool JobVague => job != null && (jobSize == 0 || unpacking);

    // ---- what it does ----
    /// Called once, when the window is open and the settings are read.
    public async Task StartUpdates()
    {
        try
        {
            if (await Task.Run(() => Updates.Finish(Root)))
            {
                NeedsRestart = true;
                Toast("之前中断的更新现已完成。");
                await Look();
            }
        }
        catch (Exception e) { Toast("上次中断的更新未能完成：" + e.Message); }
        await ReadVersions();
        if (!S.CheckUpdates) return;
        await Check();
        if (Newer is { } n && Game.Kind != GameKind.Running) Toast($"发现新版本 {n.Number}。", "查看", () => Go("versions"));
    }

    /// What lies in root now.
    async Task ReadVersions()
    {
        try { (present, kept) = await Task.Run(() => { dlss.Read(Root); fsr.Read(Root); return (Updates.Present(Root), Updates.Kept(Root)); }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { JobFault = e.Message; }
        Refresh();
    }

    public async Task Check()
    {
        if (Checking) return;
        Checking = true;
        Refresh();
        try
        {
            releases = await Updates.Releases();
            quiet = null;
            foreach (var kit in new[] { dlss, fsr }) await Learn(kit);
        }
        catch (Exception e) { quiet = e.Message; }
        Checking = false;
        await ReadVersions();
    }

    static async Task Learn(KitState kit, CancellationToken stop = default)
    {
        try { kit.News = await Updates.News(kit.Kit, stop); kit.Fault = null; }
        catch (InvalidDataException e) { kit.Fault = e.Message; }
    }

    /// One at a time, and no game meanwhile. work returns what to tell the player.
    async Task Job(string name, long size, Func<CancellationToken, Task<string>> work)
    {
        if (job != null || !Still) return;
        var stop = job = new();
        (jobName, jobSize, jobDone, unpacking, JobFault, Busy) = (name, size, 0, false, null, true);
        Refresh();
        var beat = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Refresh());
        beat.Start();
        string? said = null;
        try { said = await Task.Run(() => work(stop.Token)); }
        catch (OperationCanceledException) { said = "已取消，未做任何更改。"; }
        catch (Offline e) { said = quiet = e.Message; }
        catch (Exception e) { said = JobFault = e.Message; }
        beat.Stop();
        (job, Busy) = (null, false);
        stop.Dispose();
        await Try(Look);
        await ReadVersions();
        Toast(said);
    }
    void Count(long done) => Interlocked.Exchange(ref jobDone, done);
    public void StopJob() { job?.Cancel(); Refresh(); }

    /// Newer than the present one: takes its place. Older: goes beside it.
    public Task Install(Release r)
    {
        var into = present == null || r.Number > present;
        return Job("版本 " + r.Number, r.Package.Size, async stop =>
        {
            await Updates.Install(Root, r, into, Count, () => unpacking = true, stop);
            if (into) NeedsRestart = true;
            return into ? $"版本 {r.Number} 已安装就绪。" : $"版本 {r.Number} 已并行安装。";
        });
    }

    public Task FetchDlss() => Fetch(dlss, Own(S.DlssDir, Updates.Dlss) != "");
    public Task FetchFsr() => Fetch(fsr, Own(S.FsrDir, Updates.Fsr) != "");
    Task Fetch(KitState kit, bool own) => Job(kit.Kit.Name, kit.News?.Files.Sum(f => f.Size) ?? 0, async stop =>
    {
        if (kit.News == null) await Learn(kit, stop);
        if (kit.News is not { } news) throw new InvalidDataException(kit.Fault);
        if (Updates.IsNewest(Root, kit.Kit, news)) return $"{kit.Kit.Name} 已是最新版本。";
        jobSize = news.Files.Sum(f => f.Size);
        await Updates.Install(Root, kit.Kit, news, Count, stop);
        return $"{kit.Kit.Name} 已下载至 {kit.Kit.Folder} 目录。" + (own ? " 当前仍使用你自定义的目录。" : "");
    });

    // The same from the Picture page: asked for there, so it is used at once.
    string Getting(KitState kit, string text) => job == null ? text : jobName == kit.Kit.Name ? jobSize == 0 ? "下载中…" : $"{Interlocked.Read(ref jobDone) >> 20} / {jobSize >> 20} MB" : text;
    public string GetDlssText => Getting(dlss, "下载 DLSS");
    public string GetFsrText => Getting(fsr, "下载");
    public async Task GetDlss()
    {
        await FetchDlss();
        if (!HasDlss && S.DlssDir != "") { S.DlssDir = ""; await Try(Look); } // a chosen folder without the file
        if (HasDlss) S.Upscaler = "dlss";
    }
    public async Task GetFsr()
    {
        await FetchFsr();
        if (!HasFsr && S.FsrDir != "") { S.FsrDir = ""; await Try(Look); }
        if (HasFsr) S.FrameGen = true;
    }

    public Task Browse(string address) => Try(() => { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); return Task.CompletedTask; });

    public Task FetchPatches() => Job("游戏补丁", 0, async stop =>
    {
        var (added, changed, beside) = await Updates.FetchPatches(Root, stop);
        return added + changed + beside == 0 ? "游戏补丁已是最新。"
            : $"游戏补丁：新增 {added} 个，更新 {changed} 个。" + (beside == 0 ? "" : $" 另有 {beside} 个保留为 .new 文件以免覆盖你的修改。");
    });

    /// A second launcher only wakes the first, so the new one starts when this one is gone.
    public void Restart()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => System.Diagnostics.Process.Start(Path.Combine(Root, Updates.LauncherExe))?.Dispose();
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
