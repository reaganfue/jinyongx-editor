using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;

namespace JinYongX;

internal static class DirectWorkshopChecks
{
    internal static void Run(string module, string? screenshots)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Direct-UI-");
        try
        {
            string gameRoot = Path.Combine(temp.FullName, "source");
            string copy = Path.Combine(gameRoot, "gamedata", "modcache", "SSWS");
            string saves = Directory.CreateDirectory(Path.Combine(copy, "saves")).FullName;
            string scripts = Directory.CreateDirectory(Path.Combine(copy, "Scripts")).FullName;
            foreach (string file in Directory.EnumerateFiles(Path.Combine(module, "Scripts"), "*.xml"))
                File.Copy(file, Path.Combine(scripts, Path.GetFileName(file)));
            string[] sources = MainWindow.FindSlots(module);
            foreach (string source in sources)
                File.Copy(source, Path.Combine(saves, Path.GetFileName(source)));
            foreach (string name in new[] { "moddata.xml", "index.xml" })
                File.Copy(Path.Combine(module, name), Path.Combine(copy, name));
            File.Copy(module + ".xml", copy + ".xml");
            File.WriteAllText(Path.Combine(gameRoot, GameLab.ExecutableName), "測試用辨識檔");

            const string template = "搏击爪套";
            const string newKey = "大傳 珍藏手爪";
            int target = sources.Length == 1 ? 0 : 1;
            int role = target;
            string items = Path.Combine(scripts, "items.xml");
            string slot = Path.Combine(saves, Path.GetFileName(sources[target]));
            var otherFiles = Directory.GetFiles(saves).Except([slot]).Append(Path.Combine(copy, "moddata.xml"))
                .Append(Path.Combine(copy, "index.xml")).Append(copy + ".xml");
            var untouched = otherFiles.ToDictionary(path => path, File.ReadAllBytes);
            byte[] originalItems = File.ReadAllBytes(items);
            byte[] originalSlot = File.ReadAllBytes(slot);
            var originalTable = XElement.Load(items);
            var originalSave = XElement.Load(slot);

            var main = new MainWindow(gameRoot);
            Ensure(main.SlotBox.Items.Count == sources.Length, "來源槽位數量不符");
            if (target != 0) main.SlotBox.SelectedIndex = target;
            main.RoleBox.SelectedIndex = role;
            Ensure(main.FileLabel.Text == slot && main.RoleBox.SelectedIndex == role, "未選到指定的槽位及隊員");
            Workshop studio = main.CreateWorkshop();
            studio.results.SelectedItem = template;
            Ensure(Equals(studio.results.SelectedItem, template), "找不到搏击爪套範本");
            Ensure(!studio.directSave.IsEnabled, "未複製原品不應允許直接儲存");
            TextBox NumberField(string title) => Controls<TextBox>(studio).Single(box =>
                AutomationProperties.GetName(box) == "道具數值 " + title);
            NumberField("1 攻擊").Text = "720";
            NumberField("2 防禦").Text = "320";
            studio.custom.IsChecked = true;
            studio.ConfirmDirect = _ => throw new Exception("同名物品不應進入確認視窗");
            studio.newKey.Text = GameXml.Traditional(template);
            Click(studio.directSave, studio);
            Ensure(studio.DirectResult == null && !Directory.Exists(Path.Combine(copy, "DirectItemBackups")),
                "與既有物品同名仍進入寫入流程");
            studio.newKey.Text = newKey;
            Ensure(studio.message.Text.Length == 0, "修改新品名稱後仍顯示上次的重名提示");
            Program.Render(studio, screenshots, "ItemNumbers");
            Click(studio.jumpApply, studio);
            Program.Render(studio, screenshots, "Direct");

            string confirmation = "";
            studio.ConfirmDirect = prompt =>
            {
                confirmation = prompt;
                return false;
            };
            Click(studio.directSave, studio);
            Ensure(confirmation.Contains(newKey, StringComparison.Ordinal) &&
                confirmation.Contains(slot, StringComparison.Ordinal) &&
                confirmation.Contains(items, StringComparison.Ordinal), $"確認內容應列出新品及兩個目標路徑（{confirmation} {studio.message.Text}）");
            Ensure(studio.DirectResult == null && studio.message.Text.Contains("取消", StringComparison.Ordinal) &&
                originalItems.SequenceEqual(File.ReadAllBytes(items)) &&
                originalSlot.SequenceEqual(File.ReadAllBytes(slot)), "取消後不得寫入資料或留下成功結果");

            studio.ConfirmDirect = _ => { File.AppendAllText(slot, " "); return true; };
            Click(studio.directSave, studio);
            Ensure(studio.DirectResult == null && studio.newKey.Text == newKey &&
                originalItems.SequenceEqual(File.ReadAllBytes(items)) &&
                originalSlot.Append((byte)' ').SequenceEqual(File.ReadAllBytes(slot)),
                "確認期間被外部更新時，須保留設計及外部變更");
            File.WriteAllBytes(slot, originalSlot);

            int accepted = 0;
            studio.ConfirmDirect = _ => { accepted++; return true; };
            Click(Controls<Button>(studio).Single(b => Equals(b.Content, "建立新品並入袋")), studio);
            var saved = studio.DirectResult;
            Ensure(accepted == 1 && saved != null && saved.Source == slot && saved.Name == newKey,
                $"直接儲存失敗（{studio.message.Text}）");
            var updatedTable = XElement.Load(items);
            var created = updatedTable.Elements("item").Single(item => GameXml.Attr(item, "name") == newKey);
            Ensure(created.Elements("trigger").Select(t => GameXml.Attr(t, "argvs")).SequenceEqual(["720,3", "320,0"]),
                "先編輯後複製應保留攻防及第二參數");
            created.Remove();
            Ensure(XNode.DeepEquals(updatedTable, originalTable), "新增後原品及其他定義應保持原值");
            var updatedSave = XElement.Load(slot);
            var newItem = updatedSave.Elements("i").Single(item => GameXml.Attr(item, "n") == newKey);
            Ensure(GameXml.Attr(newItem, "c") == "1", "所選背包應只新增一件新品");
            newItem.Remove();
            Ensure(XNode.DeepEquals(updatedSave, originalSave), "新品入袋以外的進度及隊員資料應保持原值");
            Ensure(untouched.All(file => file.Value.SequenceEqual(File.ReadAllBytes(file.Key))), "其他槽位和共用進度應保持原值");

            main.OpenDirect(saved!);
            Ensure(main.FileLabel.Text == slot && main.RoleBox.SelectedIndex == role && !main.Write.IsEnabled,
                "儲存後應重開原槽並保留隊員選取");
            var search = Controls<TextBox>(main).Single(box => AutomationProperties.GetName(box) == "搜尋物品");
            var bag = Controls<ListBox>(main).Single(list => AutomationProperties.GetName(list) == "背包與圖鑑");
            string? selected = bag.SelectedItem?.ToString();
            Ensure(search.Text == newKey && selected != null && selected.StartsWith("背包", StringComparison.Ordinal) &&
                selected.Contains(GameXml.Traditional(newKey), StringComparison.Ordinal), "重開後應定位背包中的新品");
            Ensure(main.Notice.Text.Contains(newKey, StringComparison.Ordinal) &&
                main.Notice.Text.Contains(saved!.Backup, StringComparison.Ordinal), "成功訊息應包含新品和備份路徑");

            // 留下一份能在原槽還原、但需要新品定義的普通存檔備份。
            string bagBackup = new SaveStore(slot).Save(originalSlot)!;
            new SaveStore(slot).Restore(bagBackup);
            Workshop restore = main.CreateWorkshop();
            string restoreConfirmation = "";
            restore.ConfirmDirect = prompt =>
            {
                restoreConfirmation = prompt;
                return true;
            };
            Click(restore.directRestore, restore);
            var restored = restore.DirectResult;
            Ensure(restoreConfirmation.Contains(slot, StringComparison.Ordinal) && restored != null &&
                restored.Source == slot && restored.Name == null,
                $"應以該槽備份還原（{restoreConfirmation} {restore.message.Text}）");
            Ensure(originalItems.SequenceEqual(File.ReadAllBytes(items)) && originalSlot.SequenceEqual(File.ReadAllBytes(slot)),
                "還原後兩份檔案應與原樣本逐位元一致");
            Ensure(untouched.All(file => file.Value.SequenceEqual(File.ReadAllBytes(file.Key))), "還原不得改動其他槽位或共用進度");
            main.OpenDirect(restored!);
            Ensure(main.FileLabel.Text == slot && main.RoleBox.SelectedIndex == role && !main.Write.IsEnabled &&
                main.Notice.Text.Contains("已還原", StringComparison.Ordinal),
                "還原後應重開原槽並保留隊員選取");
            bool blocked = false;
            try { main.RestoreBackup(bagBackup); }
            catch (InvalidOperationException error) when (error.Message.Contains(newKey, StringComparison.Ordinal)) { blocked = true; }
            Ensure(blocked && originalSlot.SequenceEqual(File.ReadAllBytes(slot)), "不可用一般還原取回已撤回定義的新品");
            main.Close();
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static IEnumerable<T> Controls<T>(DependencyObject start) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(start).OfType<DependencyObject>())
        {
            if (child is T control) yield return control;
            foreach (var nested in Controls<T>(child)) yield return nested;
        }
    }

    private static void Click(Button button, Workshop studio)
    {
        Ensure(button.IsEnabled && button.Visibility == Visibility.Visible,
            $"「{button.Content}」不可用（{button.ToolTip} {studio.message.Text}）");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Ensure(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException($"工作室直接儲存 WPF 驗證失敗（{check}）。");
    }
}
