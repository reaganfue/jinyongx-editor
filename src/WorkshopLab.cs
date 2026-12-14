using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace JinYongX;

internal sealed partial class Workshop
{
    internal sealed record LabResult(ModLab Lab, string Action, string Backup, string? NewKey, string? SkillKind = null);
    internal LabResult? Result { get; private set; }
    private bool applying;
    private readonly TextBlock directHint = new()
    {
        Text = "要放進原遊戲的背包，請按右上角「直接儲存」，不用選資料夾。以下操作僅用於測試副本。",
        Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14)
    };

    private void AddLab(bool allow)
    {
        var lab = ModLab.FromScripts(scriptsDir);
        var panel = new StackPanel { Margin = new Thickness(20, 12, 20, 12) };
        var tab = new TabItem { Header = "隔離套用", Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        details.Items.Add(tab);
        panel.Children.Add(directHint);
        void Explain(string text, bool title = false) => panel.Children.Add(new TextBlock
        {
            Text = text, FontSize = title ? 18 : 15, TextWrapping = TextWrapping.Wrap,
            FontWeight = title ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, 0, 0, 12)
        });
        Explain(lab == null ? "建立隔離副本，再套用這份設計" : "編輯目前的隔離副本", true);
        if (!allow)
        {
            Explain("請先開啟具有共用進度和資料表的 SSWS V19 槽位，並寫回或取消主畫面的草稿。仍可檢查差異、儲存設計稿和匯出測試表。");
            return;
        }
        Explain(lab == null
            ? "選擇遊戲目錄以外的位置。工具會建立新資料夾，複製模組資料表、共用進度和所有磁碟槽位，套用後自動切到副本。"
            : lab.Root);
        Explain("同名道具或武學的參數會影響副本內各槽。新品可加入背包，新武功可交給隊員學習。副本不含主程式，可再從側欄匯出遊戲測試包。");
        var media = new CheckBox { Content = "一併複製模組圖像和音效等資源（本機約 640 MB）", Margin = new Thickness(0, 0, 0, 12) };
        if (lab == null) panel.Children.Add(media);
        var apply = MakeButton(lab == null ? "新建副本並套用" : "套用至此副本", true);
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        actions.Children.Add(apply);
        panel.Children.Add(actions);
        Explain("套用前會在副本的 DefinitionBackups 保存原表、收據與設計稿。撤回新定義前請先移除所有槽位、秘籍、裝備或共用進度的相關引用。還原定義也會備份現況。");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#8B501A") };
        panel.Children.Add(status);
        bool Confirm(string text) => MessageBox.Show(this, text, "確認變更隔離副本", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        async Task RunChange(bool restore)
        {
            if (applying) return;
            ModLab? target = lab;
            try
            {
                status.Text = message.Text = "";
                if (restore && lab != null)
                {
                    Rules.Check(Directory.Exists(lab.History), "此副本尚無定義備份。");
                    var file = new OpenFileDialog { Title = "選擇此副本的定義備份", InitialDirectory = lab.History,
                        Filter = "原表備份|*.xml" };
                    if (file.ShowDialog(this) != true) return;
                    string path = file.FileName;
                    var plan = lab.PreviewRestore(path);
                    if (!Confirm($"{plan.Summary}\n將還原副本的 {plan.File}，影響其所有槽位。會先備份目前的表格。\n\n{path}\n\n繼續嗎？") || !AllowDiscard()) return;
                    Begin("正在檢查副本引用及還原資料表…");
                    string backup = await Task.Run(() => lab.Restore(path, plan));
                    Result = new(lab, "還原定義", backup, null);
                }
                else
                {
                    Rules.Check(table != null && key != null, "請先在左側選擇要編輯的範本。");
                    var design = Draft();
                    var edits = table!.Preview(design);
                    Rules.Check(edits.Count != 0, "尚無變更。請先編輯參數或複製為新定義。");
                    string? parent = null;
                    if (lab == null)
                    {
                        var folder = new OpenFolderDialog { Title = "選擇遊戲目錄外的位置，將另建 JinYongX-Lab 資料夾" };
                        if (folder.ShowDialog(this) != true) return;
                        parent = folder.FolderName;
                    }
                    string diff = string.Join("\n", edits.Take(6).Select(e => $"{e.Label}　{e.Before} → {e.After}"));
                    if (edits.Count > 6) diff += $"\n另有 {edits.Count - 6} 項，請先用「檢查差異」核對。";
                    if (diff.Length > 650) diff = diff[..650] + "…（完整內容見差異預覽）";
                    if (!Confirm($"{design.File}　{design.Key}\n{diff}\n\n只套用至{(lab == null ? "新建" : "目前")}的隔離副本，所有副本槽位共用此表。\n{lab?.Root ?? parent}\n\n備份並繼續嗎？")) return;
                    bool includeMedia = media.IsChecked == true;
                    Begin("正在複製或核對副本、備份原表及套用設計，請稍候…");
                    target ??= await Task.Run(() => ModLab.Create(scriptsDir, parent!, includeMedia));
                    string backup = await Task.Run(() => target.Apply(design));
                    Result = new(target, "套用定義", backup, design.NewKey, table.Definition.SkillKind);
                }
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                status.Text = error.Message + (lab == null && target != null ? $"\n已建立的副本　{target.Root}" : "");
                message.Text = "請核對隔離套用頁的提示。設計仍保留。";
            }
            finally
            {
                applying = false;
                IsEnabled = true;
            }
            if (Result != null) Close();
        }
        void Begin(string text)
        {
            applying = true;
            IsEnabled = false;
            status.Text = text;
        }
        apply.Click += async (_, _) => await RunChange(false);
        if (lab == null) return;
        var undo = MakeButton("還原副本定義");
        undo.Click += async (_, _) => await RunChange(true);
        actions.Children.Add(undo);
        if (!lab.SupportsItemManagement) return;
        itemManagement = new StackPanel();
        itemManagement.Children.Add(Caption("管理副本新品", true));
        itemManagement.Children.Add(Caption("先從範本庫選取已套用的新品。改名或移除會備份道具表，並檢查各槽與數量條件。舊備份和自訂腳本不會跟著改名。"));
        var line = new WrapPanel();
        var name = Named(new TextBox { Width = 200, ToolTip = "輸入要改用的新名稱" }, "副本新品新名稱");
        var rename = MakeButton("改名");
        var remove = MakeButton("移除副本新品");
        line.Children.Add(name);
        line.Children.Add(rename);
        line.Children.Add(remove);
        itemManagement.Children.Add(line);
        panel.Children.Add(itemManagement);
        void ChangeName(string? replacement)
        {
            Rules.Check(table?.Definition == WorkshopDefinition.Items && key != null && !HasEdits(),
                "請先選擇副本中的新品，並套用或撤回未儲存的編輯。");
            string summary = replacement == null ? $"移除「{key}」" : $"將「{key}」改名為「{replacement}」";
            if (replacement != null) Rules.Check(replacement.Trim().Length > 0, "請輸入新品的新名稱。");
            if (!Confirm($"確定要{summary}？\n會備份並更新目前隔離副本的道具表，所有副本槽位共用。")) return;
            string backup = lab.ManageItem(key!, replacement, table!.SourceSha256);
            Result = new(lab, summary, backup, replacement);
            Close();
        }
        rename.Click += (_, _) => Perform(() => ChangeName(name.Text));
        remove.Click += (_, _) => Perform(() => ChangeName(null));
    }

    private StackPanel? itemManagement;
}
