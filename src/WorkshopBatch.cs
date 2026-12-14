using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static JinYongX.Rules;
using KeyboardKey = System.Windows.Input.Key;

namespace JinYongX;

internal sealed partial class Workshop
{
    private readonly List<WorkshopDraft> staged = [];
    private readonly ListBox batchList = Named(new ListBox { MaxHeight = 124 }, "整批道具");
    private readonly Button stage = MakeButton("加入整批");

    private void WorkshopShortcut(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.IsRepeat) return;
        if (e.Key == KeyboardKey.F)
        {
            e.Handled = true;
            search.Focus();
            search.SelectAll();
        }
        else if (e.Key == KeyboardKey.S)
        {
            e.Handled = true;
            var button = directSave.Visibility == Visibility.Visible && installed != null ? directSave : save;
            if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private void AddBatch(Panel panel)
    {
        stage.Padding = new Thickness(10, 4, 10, 4);
        stage.Margin = new Thickness(12, 0, 0, 0);
        stage.ToolTip = "暫存道具定義，可繼續編輯其他道具。整批儲存不發放到背包。";
        copyPanel.Children.Add(stage);
        stage.Click += (_, _) => Perform(StageItem);
        var bar = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        var remove = MakeButton("移出整批");
        var saveAll = MakeButton("整批儲存", true);
        bar.Children.Add(remove);
        bar.Children.Add(saveAll);
        bar.Children.Add(Caption("只存共用定義。請先將每件變更「加入整批」。"));
        panel.Children.Add(batchList);
        panel.Children.Add(bar);
        saveAll.Click += (_, _) => Perform(SaveBatch);
        remove.Click += (_, _) =>
        {
            if (batchList.SelectedIndex < 0) { message.Text = "請選取要移出的道具。"; return; }
            staged.RemoveAt(batchList.SelectedIndex);
            RefreshBatch();
            message.Text = $"已移出，尚有 {staged.Count} 件暫存。遊戲未變動。";
        };
        RefreshBatch();
    }

    private void StageItem()
    {
        if (table?.Definition != WorkshopDefinition.Items || key == null || installed == null) return;
        var design = Draft();
        Check(!addToBag.IsEnabled || addToBag.IsChecked != true, "整批儲存只寫共用定義，請先取消「同時加入背包」。");
        Check(table.Preview(design).Count > 0, "這件道具沒有變更。");
        string name = design.NewKey ?? design.Key;
        Check(!staged.Any(d => (d.NewKey ?? d.Key) == name), $"「{name}」已暫存。若要重編，請先到「管理與還原」移出。");
        staged.Add(design);
        SetSubject(key);
        RefreshBatch();
        message.Text = $"已暫存「{name}」，共 {staged.Count} 件。可繼續編輯，或到「管理與還原」檢視整批。";
    }

    private void RefreshBatch()
    {
        bool empty = staged.Count == 0;
        batchList.ItemsSource = staged.Select(d => (d.NewKey == null ? "修改　" : "新增　") + (d.NewKey ?? d.Key)
            + "　" + string.Join("、", table!.Preview(d).Select(c => $"{c.Label} {Short(c.Before)} → {Short(c.After)}"))).ToArray();
        batchList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        tableSelector.IsEnabled = openDesign.IsEnabled = directRestore.IsEnabled = jumpApply.IsEnabled = empty;
        details.Items.Cast<TabItem>().Single(t => Equals(t.Header, "隔離套用")).IsEnabled = empty;
        directSave.Content = empty ? "直接儲存" : $"整批儲存 ({staged.Count})";
        RefreshDirectActions();
    }

    private bool AllowDiscardBatch() => staged.Count == 0 || MessageBox.Show(this,
        $"離開會捨棄整批 {staged.Count} 件尚未寫入的道具。要離開嗎？", Title, MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void SaveBatch()
    {
        if (installed == null || directSlot == null || table == null || DirectResult != null || applying) return;
        Check(staged.Count > 0, "請先將要儲存的道具加入整批。");
        Check(!HasEdits() && custom.IsChecked != true && (key == null || table.Preview(Draft()).Count == 0),
            "畫面上還有未加入整批的變更。請先加入整批或撤回目前編輯。");
        installed.CheckOffline();
        directCatalog!.VerifySources();
        var batch = staged.ToArray();
        _ = table.Candidates(batch, true);
        string summary = $"整批儲存 {batch.Length} 件道具";
        string text = string.Join("\n", batchList.Items.Cast<string>().Take(8).Select(s => s.Length > 90 ? s[..90] + "…" : s));
        if (batch.Length > 8) text += $"\n其餘 {batch.Length - 8} 件請在管理清單核對。";
        var warnings = batch.SelectMany(table.ItemTemplateWarnings).Distinct().ToArray();
        if (warnings.Length > 0) text += "\n" + string.Join("\n", warnings.Take(6));
        if (!ConfirmDefinition(summary, table.Definition.File, text)) return;
        directCatalog.VerifySources();
        string backup = installed.ApplyItems(batch);
        DirectResult = new(directSlot.Source, null, backup, summary, batch[0].NewKey ?? batch[0].Key);
        Close();
    }
}
