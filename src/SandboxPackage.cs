using System.IO;
using System.Xml.Linq;

namespace JinYongX;

internal static class SandboxPackage
{
    public static string Create(ModLab lab, string install, string parent, bool hero)
    {
        // 來源僅供比對。只在新輸出的遊戲副本使用突破開關。
        SaveStore.RejectLinks(new HeroLimitStore(install).Source);
        _ = new HeroLimitStore(install).Enabled;
        string root = GameLab.Export(lab, install, parent);
        try
        {
            var engine = new HeroLimitStore(root);
            if (engine.Enabled != hero)
            {
                if (hero) engine.Enable();
                else engine.Restore();
            }
            if (engine.Enabled != hero) throw new IOException("主角上限未通過核對。");
            return WriteConfig(root);
        }
        catch (Exception ex) when (GameXml.Expected(ex))
        {
            throw new IOException($"已匯出遊戲副本，但沙箱測試包未完成。請勿直接啟動。\n{root}\n{ex.Message}", ex);
        }
    }

    internal static string WriteConfig(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        SaveStore.RejectLinks(Path.Combine(root, GameLab.ExecutableName));
        if (!Path.GetFileName(root).StartsWith("JinYongX-GameLab-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(Path.GetFileName(root)["JinYongX-GameLab-".Length..], "N", out _) ||
            root.Contains('%') || new Uri(root).IsUnc)
            throw new IOException("請使用本機遊戲測試包路徑，並避免 % 符號。");
        // 主機映射唯讀。固定命令只在來賓中複製資源並開啟檔案總管，不執行遊戲。
        const string guest = @"C:\JyxSource";
        const string command = @"cmd.exe /d /c xcopy C:\JyxSource\* C:\JyxGame\ /E /I /Q /Y && explorer.exe C:\JyxGame";
        var config = new XElement("Configuration",
            new XElement("Networking", "Disable"), new XElement("ClipboardRedirection", "Disable"),
            new XElement("AudioInput", "Disable"), new XElement("VideoInput", "Disable"),
            new XElement("MappedFolders", new XElement("MappedFolder",
                new XElement("HostFolder", root), new XElement("SandboxFolder", guest), new XElement("ReadOnly", "true"))),
            new XElement("LogonCommand", new XElement("Command", command)));
        string path = root + ".wsb";
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            config.Save(file, SaveOptions.DisableFormatting);
        if (!XNode.DeepEquals(config, GameXml.Load(path))) throw new IOException("沙箱設定重讀不符。");
        return path;
    }
}
