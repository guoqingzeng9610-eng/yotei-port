using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Yotei;

/// Asks for a folder. Where one file must be in it, the player points at that.
static class Folders
{
    /// key: gameDir, updateDir, dlssDir or fsrDir
    public static async Task Choose(Visual from, Model m, string key)
    {
        var storage = TopLevel.GetTopLevel(from)!.StorageProvider;
        if (key == "updateDir")
        {
            var chosen = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择更新补丁所在的文件夹" });
            if (chosen.Count == 0 || chosen[0].TryGetLocalPath() is not { } update) return;
            m.S.UpdateDir = Emulator.Short(update);
            await m.Look();
            if (m.UpdateMissing is { } fault) m.Toast(fault);
            return;
        }
        var (title, name, pattern, missing) = key switch
        {
            "gameDir" => ("请选择游戏目录中的 eboot.bin", "游戏主程序", "eboot.bin", "该文件夹中未找到《羊蹄山之魂》的 eboot.bin。"),
            "dlssDir" => ("请选择 nvngx_dlss.dll", "DLSS", "nvngx_dlss.dll", "该文件夹中未找到 nvngx_dlss.dll。"),
            _ => ("请选择 amd_fidelityfx_loader_vk.dll", "FidelityFX", "amd_fidelityfx_loader_vk.dll", "该文件夹中未找到 FidelityFX 文件。"),
        };
        var start = key switch { "gameDir" => m.Info.GameDir, "dlssDir" => m.Info.DlssDir, _ => m.Info.FsrDir };
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, FileTypeFilter = [new FilePickerFileType(name) { Patterns = [pattern] }],
            SuggestedStartLocation = start == "" ? null : await storage.TryGetFolderFromPathAsync(start),
        });
        if (files.Count == 0 || Path.GetDirectoryName(files[0].TryGetLocalPath()) is not { } folder) return;
        folder = Emulator.Short(folder);
        switch (key) { case "gameDir": m.S.GameDir = folder; break; case "dlssDir": m.S.DlssDir = folder; break; default: m.S.FsrDir = folder; break; }
        await m.Look();
        if (!(key switch { "gameDir" => m.Info.GameOk, "dlssDir" => m.HasDlss, _ => m.HasFsr })) m.Toast(missing);
    }
}
