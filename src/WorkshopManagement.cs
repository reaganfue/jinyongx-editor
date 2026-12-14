using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static JinYongX.Rules;

namespace JinYongX;

internal sealed partial class Workshop
{
    private readonly StackPanel management = new() { Margin = new Thickness(14, 6, 14, 10) };
    private readonly TextBox managementReport = Named(ReadOnlyText(), "管理檢查結果");
    private StackPanel? managementItems;

    private void AddManagement()
    {
        var tab = new TabItem { Header = "管理與還原", Content = new ScrollViewer
            { Content = management, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        details.Items.Add(tab);
        manageButton.Click += (_, _) => details.SelectedItem = tab;
        AddCommunityTemplates(management);
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        void Add(string label, Action action)
        {
            var button = MakeButton(label);
            button.Click += (_, _) => Perform(action);
            actions.Children.Add(button);
        }
        Add("操作說明", () => managementReport.Text =
            "Ctrl+F 搜尋名稱、說明或天賦。選一件道具調整，勾「複製為新品」可保留原品。效果與條件頁能新增、刪除、重排或編輯參數。\n" +
            "數量條件 item 表示至少 N 件，!item 表示最多 N−1 件。請核對是否包含背包、穿戴及儲物箱。\n" +
            "「檢查差異」可核對 XML。Ctrl+S 在可寫入的原安裝啟動儲存確認，其他模式另存設計稿。只有單件新品可同時入袋。\n" +
            "要一次修改多件道具，請每件編輯後按「加入整批」。關閉遊戲，核對清單後整批儲存。圖示操作另行確認，立即生效於磁碟。\n" +
            "原安裝的定義備份在遊戲根目錄 DefinitionBackups。先解除新增定義的引用，再依操作相反順序還原。");
        Add("檢查道具表", () => managementReport.Text = ItemAudit.Report(scriptsDir));
        Add("工具自檢", () => managementReport.Text = ItemAudit.SelfTest());
        Add("從磁碟重讀", ReloadTable);
        management.Children.Add(actions);
        managementReport.Height = 158;
        managementReport.Text = "檢查道具表會讀取已儲存的資料。要核對編輯中的內容，請按「檢查差異」查看變更及 XML。";
        management.Children.Add(managementReport);
    }

    private void ReloadTable()
    {
        Check(staged.Count == 0, "請先整批儲存或移出暫存道具。");
        if (table == null || !AllowDiscard()) return;
        var definition = table.Definition;
        var fresh = new WorkshopTable(scriptsDir, definition);
        string? previous = key;
        tables[definition] = table = fresh;
        ResetFilters();
        SetSubject(entries.Any(e => e.Key == previous) ? previous : entries.FirstOrDefault()?.Key);
        RefreshResults();
        ReloadGallery();
        message.Text = "已重讀磁碟上的資料表。若原安裝有外部變動，請關閉工作室並在主畫面重載後再寫回。";
    }

    private void EnableInstalledManagement(ModLab target)
    {
        var panel = new StackPanel();
        management.Children.Insert(0, panel);
        panel.Children.Add(Caption("原遊戲　／　各槽共用定義", true));
        panel.Children.Add(Caption("修改參數請按右上角「直接儲存」。改名、刪除會檢查各槽與可讀資料表。\n" +
            ModLab.HiddenReferences));
        var line = new WrapPanel { Margin = new Thickness(0, 5, 0, 6) };
        var name = Named(new TextBox { Width = 148, ToolTip = "道具的新名稱" }, "原遊戲道具新名稱");
        var rename = MakeButton("改名");
        var remove = MakeButton("刪除道具");
        var check = MakeButton("查引用");
        line.Children.Add(name);
        line.Children.Add(rename);
        line.Children.Add(remove);
        line.Children.Add(check);
        managementItems = new StackPanel();
        managementItems.Children.Add(line);
        panel.Children.Add(managementItems);
        check.Click += (_, _) => Perform(() =>
        {
            if (key == null) return;
            managementReport.Text = DescribeItemUses(target.ItemUses(key));
            managementReport.BringIntoView();
        });
        rename.Click += (_, _) => Perform(() => ChangeInstalledName(name.Text));
        remove.Click += (_, _) => Perform(() => ChangeInstalledName(null));
        var restore = MakeButton("還原原遊戲定義");
        restore.HorizontalAlignment = HorizontalAlignment.Left;
        restore.Margin = new Thickness(0, 4, 0, 10);
        panel.Children.Add(restore);
        AddBatch(panel);
        restore.Click += (_, _) => Perform(() =>
        {
            Check(Directory.Exists(target.History), "此安裝尚無定義備份。新品連同入袋請用「還原上次直接儲存」。");
            var picker = new OpenFileDialog { Title = "選擇要還原的原表備份", InitialDirectory = target.History,
                Filter = "原表備份|*.xml" };
            if (picker.ShowDialog(this) == true) RestoreInstalled(picker.FileName);
        });
    }

    private static string DescribeItemUses(string[] uses) =>
        (uses.Length == 0 ? "可讀範圍未發現使用中的引用。" : $"找到 {uses.Length} 處引用或辨識缺口，已停用本次改名與刪除。\n" +
            string.Join("\n", uses)) + "\n" + ModLab.HiddenReferences + "\n\n";

    private bool ConfirmDefinition(string operation, string file, string detail)
    {
        if (ConfirmDirect($"{operation}\n{detail}\n\n{Path.Combine(scriptsDir, file)}\n" +
            "確認後備份並替換共用資料表，影響本安裝各槽。存檔和背包不變，重啟遊戲後生效。\n繼續嗎？")) return true;
        message.Text = "已取消，原遊戲未變動。";
        return false;
    }

    private void ChangeInstalledName(string? name)
    {
        if (installed == null || directSlot == null || table?.Definition != WorkshopDefinition.Items ||
            key == null || custom.IsChecked == true || DirectResult != null) return;
        Check(!HasEdits() && !directSave.IsEnabled, "請先儲存或撤回參數變更，再改名或刪除。");
        installed.CheckOffline();
        directCatalog!.VerifySources();
        string operation = name == null ? $"刪除道具「{key}」" : $"將「{key}」改名為「{name}」";
        var uses = installed.ItemUses(key);
        managementReport.Text = DescribeItemUses(uses);
        if (uses.Length > 0)
        {
            managementReport.BringIntoView();
            message.Text = $"「{key}」仍有引用或辨識缺口，未變更。詳見管理檢查結果。";
            return;
        }
        _ = table.RenameOrRemove(key, name);
        if (!ConfirmDefinition(operation, table.Definition.File, managementReport.Text)) return;
        directCatalog.VerifySources();
        string backup = installed.ManageItem(key, name, table.SourceSha256);
        DirectResult = new(directSlot.Source, null, backup, operation, name);
        Close();
    }

    internal void RestoreInstalled(string file)
    {
        if (installed == null || directSlot == null || DirectResult != null) return;
        Check(staged.Count == 0, "請先整批儲存或移出暫存道具。");
        Check(!HasEdits(), "請先儲存設計稿或撤回編輯，再還原定義。");
        directCatalog!.VerifySources();
        var plan = installed.PreviewRestore(file);
        if (!ConfirmDefinition(plan.Summary, plan.File, $"備份來源　{file}\n{ModLab.HiddenReferences}")) return;
        directCatalog.VerifySources();
        string backup = installed.Restore(file, plan);
        DirectResult = new(directSlot.Source, null, backup, plan.Summary);
        Close();
    }
}
