using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace JinYongX;

public partial class MainWindow
{
    private bool exportingLab;
    private string? lastPackage;

    private void ShowSandbox()
    {
        if (lab == null)
        {
            Card("先準備隔離副本", Hint("從「道具與武學工作室」套用一份設計至新建副本，或在上方選擇已建立的 JinYongX-Lab 資料夾。"),
                Hint("匯出時，遊戲主程式和缺少的媒體來自原安裝。槽位、模組共用進度及定義一律取自副本。"));
            return;
        }
        var target = lab;
        string install = new DirectoryInfo(target.Source).Parent?.Parent?.Parent?.FullName ?? "";
        var input = Input("遊戲資源來源", install, 430);
        var browse = ActionButton("選擇遊戲根目錄", () =>
        {
            var dialog = new OpenFolderDialog { Title = "選擇含主程式的 SSWS V19 安裝" };
            if (dialog.ShowDialog(this) == true) input.Text = dialog.FolderName;
        });
        var hero = new CheckBox { Content = "只在輸出的遊戲副本啟用主角 900", Margin = new Thickness(0, 10, 0, 6) };
        var output = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Text = lastPackage ?? "尚未匯出" };
        var export = new Button { Content = "選擇位置並匯出", Style = (Style)FindResource("Primary") };
        export.IsEnabled = !draft!.Dirty;
        export.Click += async (_, _) =>
        {
            if (exportingLab || draft!.Dirty || lab != target) return;
            var folder = new OpenFolderDialog { Title = "選擇遊戲與資料副本以外的本機位置" };
            if (folder.ShowDialog(this) != true) return;
            string root = input.Text.Trim();
            bool enable = hero.IsChecked == true;
            if (!Confirm("建立遊戲測試包", $"遊戲來源　{root}\n資料副本　{target.Root}\n輸出位置　{folder.FolderName}\n主角上限　{(enable ? "900" : "原版")}\n\n將複製所有副本槽位和遊戲資源，需要約 1 GB 空間。匯出後不會自動啟動。")) return;
            try
            {
                exportingLab = true;
                IsEnabled = false;
                output.Text = "正在收集資源、複製並核對檔案…";
                Books.VerifySources();
                SaveStore.VerifyFile(store!.Source, store.Original, "副本目前槽位");
                string parent = folder.FolderName;
                lastPackage = await Task.Run(() => SandboxPackage.Create(target, root, parent, enable));
                output.Text = lastPackage;
                Status("已匯出並核對測試包。請使用 .wsb 在 Windows Sandbox 內測試。");
            }
            catch (Exception ex) when (GameXml.Expected(ex))
            {
                output.Text = ex.Message;
                Status("未完成測試包，請核對來源和輸出位置。", true);
            }
            finally { exportingLab = false; IsEnabled = true; }
        };
        Card("資料與執行環境", Hint("讀取此副本全部已寫回的進度和定義"), Label(target.Root), Hint("遊戲主程式與媒體來源"),
            Row(input, browse), hero, Hint("取消勾選會使用原版上限。啟用不會直接修改角色數值。"),
            Row(export, draft.Dirty ? Warning("請先處理草稿。") : Hint("建立獨立資料夾及同名 .wsb 檔。")), output);
        bool installed = File.Exists(Path.Combine(Environment.SystemDirectory, "WindowsSandbox.exe"));
        Card("在 Windows Sandbox 內驗證",
            installed ? Hint("雙擊匯出的 .wsb，等待沙箱開啟遊戲資料夾。")
                : Warning("未偵測到 Windows Sandbox。可先匯出，請勿在主機直接執行副本 EXE，以免共用玩家設定。"),
            Hint(@"沙箱會唯讀掛載測試包，關閉網路與剪貼簿，並複製到沙箱的 C:\JyxGame。請在此目錄執行遊戲。"),
            Hint("讀取測試槽、核對角色、使用武功、升級，另存再讀。比對一名隊友和另一槽。"),
            Warning("同一次沙箱可重開遊戲。關閉沙箱後測試進度會消失，主機副本保持不變。"));
    }
}
