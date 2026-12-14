using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class SharedChecks
{
    internal static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Shared-");
        try
        {
            string data = Path.Combine(temp.FullName, "source", "gamedata");
            string copy = Path.Combine(data, "modcache", "SSWS");
            string saves = Directory.CreateDirectory(Path.Combine(copy, "saves")).FullName;
            string scripts = Directory.CreateDirectory(Path.Combine(copy, "Scripts")).FullName;
            string shared = Path.Combine(copy, "moddata.xml");
            string other = Path.Combine(data, "moddata.xml");
            File.Copy(module + ".xml", copy + ".xml");
            File.Copy(Path.Combine(module, "moddata.xml"), shared);
            File.WriteAllText(other, "<globalsave />");
            foreach (var table in new[] { "skills.xml", "internal_skills.xml" })
                File.Copy(Path.Combine(module, "Scripts", table), Path.Combine(scripts, table));
            foreach (var name in new[] { "save0", "save1", "save2" })
                File.Copy(Path.Combine(module, "saves", name), Path.Combine(saves, name));
            var untouched = Directory.GetFiles(saves).Append(other).Append(copy + ".xml")
                .ToDictionary(path => path, File.ReadAllBytes);
            byte[] original = File.ReadAllBytes(shared);
            var draft = new SharedProgress(copy);
            var money = draft.Fields.Single(f => f.Skill == null);
            var basic = draft.Fields.Single(f => f.Skill == "基本内功");
            var extra = draft.Fields.Single(f => f.Skill == "南山刀法");
            Check(money.Value == 0 && basic.Value == 11 && extra.Record == null && extra.Value == 10,
                "基本內功解鎖應與個人等級分開，缺紀錄的解鎖值為 10。");
            draft.Stage(extra, "10", 0);
            Check(!draft.Dirty && draft.Save() == null && !Directory.Exists(draft.BackupFolder), "無變更不可建立新列或備份。");
            Reject(() => draft.Stage(extra, "9", 0), "10");
            Reject(() => draft.Stage(money, "-1", 0), "整數");
            Reject(() => draft.Stage(money, "2147483648", 0), "整數");
            Reject(() => draft.Stage(new("未知武學", "外功", null), "11", 0), "重新選擇");
            draft.Stage(money, "2147483647", 0);
            Reject(() => draft.Stage(money, "1", 1), "整數");
            Check(draft.Current(money) == int.MaxValue, "溢位不可改動草稿。");
            draft.Stage(money, "0", 0);
            draft.Stage(money, "18", 1);
            draft.Stage(money, "1", 2);
            draft.Stage(basic, "12", 0);
            draft.Stage(extra, "1", 1);
            Check(draft.Changes.Length == 3 && draft.Current(money) == 17 && draft.Current(extra) == 11, "共用草稿未合併。");
            TestConflicts(copy, draft);
            Same(shared, original);
            Check(!draft.Changed && draft.Changes.Length == 3, "寫入失敗應保留草稿。");
            var priorSlot = new SaveStore(Path.Combine(saves, "save0"));
            string backup = draft.Save() ?? throw new InvalidOperationException("共用寫回未建立備份。");
            Check(draft.Changed && draft.Save() == null && Directory.GetFiles(draft.BackupFolder, "*.xml").Length == 1,
                "重送同一份共用草稿不應重複寫入。");
            Same(backup, original);
            var expected = GameXml.Load(backup);
            expected.Elements("kv").Single(e => e.Attr("k") == "yuanbao").SetAttributeValue("v", 17);
            expected.Elements("s").Single(e => e.Attr("k") == "基本内功").SetAttributeValue("v", 12);
            expected.Add(new XElement("s", new XAttribute("k", "南山刀法"), new XAttribute("v", 11)));
            Check(XNode.DeepEquals(expected, GameXml.Load(shared)), "共用寫回差異含未選項目。");
            Reject(() => priorSlot.Save(priorSlot.Original), "moddata.xml");
            foreach (var (path, bytes) in untouched) Same(path, bytes);
            Check(!Directory.Exists(Path.Combine(copy, "EditorBackups")), "共用備份不得混入單槽引用掃描。");
            byte[] applied = File.ReadAllBytes(shared);
            var edited = new SharedProgress(copy);
            var plan = edited.PreviewRestore(backup);
            Check(plan.Changes.Length == 3 && plan.Changes.Single(e => e.Item.Skill == "南山刀法").Target == null,
                "還原預覽應指出新增的武學將回到無紀錄。");
            TestRestoreBlocks(copy, edited, plan);
            Same(shared, applied);
            string reverse = edited.Restore(plan);
            Same(reverse, applied);
            Same(shared, original);
            Reject(() => new SharedProgress(copy).PreviewRestore(backup), "寫入結果不同");
            Check(new SharedProgress(copy).PreviewRestore(reverse).Changes.Length == 3, "必須可撤銷還原。");
            TestWindow(copy, false);
            var lab = ModLab.Create(scripts, temp.FullName);
            TestWindow(lab.Module, true);
            Same(Path.Combine(lab.Module, "moddata.xml"), original);
            Same(shared, original);
            TestLockedTables(copy);
            Same(shared, original);
            TestUnknown(copy);
            foreach (var (path, bytes) in untouched) Same(path, bytes);
        }
        finally { temp.Delete(true); }
    }

    private static void TestConflicts(string module, SharedProgress draft)
    {
        var saves = Path.Combine(module, "saves");
        foreach (var path in Directory.GetFiles(saves).Append(draft.Source).Append(module + ".xml")
            .Append(Path.Combine(module, "Scripts", "skills.xml"))
            .Append(Path.Combine(module, "Scripts", "internal_skills.xml")))
        {
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Reject(() => draft.Save(), "占用");
            TemporarilyChange(path, () => Reject(() => draft.Save(), "已變更"));
        }
        string extra = Path.Combine(saves, "save10");
        File.Copy(Path.Combine(saves, "save2"), extra);
        Reject(() => draft.Save(), "清單已變更");
        File.Delete(extra);
        string moved = Path.Combine(saves, "save2");
        File.Move(moved, extra);
        Reject(() => draft.Save(), "清單已變更");
        File.Move(extra, moved);
        File.WriteAllText(draft.BackupFolder, "阻擋備份");
        Reject(() => draft.Save(), "共用備份");
        File.Delete(draft.BackupFolder);
        TemporarilyChange(module + ".xml", () => Reject(() => new SharedProgress(module), "V19"),
            text => text.Replace("version=\"19\"", "version=\"18\""));
        Reject(() => new SharedProgress(Path.GetDirectoryName(module)!), "SSWS");
    }

    private static void TestRestoreBlocks(string module, SharedProgress edited, SharedProgress.RestorePlan plan)
    {
        var receipt = Path.ChangeExtension(plan.Path, ".json");
        foreach (string name in new[] { "skills.xml", "internal_skills.xml" })
        {
            string table = Path.Combine(module, "Scripts", name);
            TemporarilyChange(table, () => Reject(() => new SharedProgress(module).PreviewRestore(plan.Path), "武學表"),
                text => text + " ");
            using var locked = File.Open(table, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Reject(() => edited.Restore(plan), "占用");
            Reject(() => edited.PreviewRestore(plan.Path), "占用");
            Reject(() => new SharedProgress(module).PreviewRestore(plan.Path), "未辨識的差異");
        }
        TemporarilyChange(plan.Path, () => Reject(() => edited.Restore(plan), "備份內容"));
        TemporarilyChange(receipt, () => Reject(() => edited.Restore(plan), "收據"), _ => "{");
        TemporarilyChange(receipt, () => Reject(() => edited.Restore(plan), "收據"),
            text => text.Replace("moddata.xml", "invalid.xml"));
        TemporarilyChange(edited.Source, () => Reject(() => edited.Restore(plan), "共用進度已變更"));
        TemporarilyChange(Path.Combine(module, "saves", "save1"), () =>
        {
            Reject(() => edited.Restore(plan), "已變更");
            Reject(() => new SharedProgress(module).PreviewRestore(plan.Path), "各槽");
        });
        Reject(() => edited.PreviewRestore(edited.Source), "SharedBackups");
        TemporarilyChange(plan.Path, () =>
        {
            TemporarilyChange(receipt, () => Reject(() => edited.PreviewRestore(plan.Path), "未辨識的差異"), text =>
            {
                var info = JsonNode.Parse(text)!;
                info["Before"] = SaveStore.Hash(File.ReadAllBytes(plan.Path));
                return info.ToJsonString();
            });
        }, text => text.Replace("last_save_index", "unknown_setting"));
    }

    private static void TestLockedTables(string module)
    {
        foreach (string name in new[] { "skills.xml", "internal_skills.xml" })
        {
            using var locked = File.Open(Path.Combine(module, "Scripts", name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var limited = new SharedProgress(module);
            Check(limited.Fields.Count == 1 && limited.Fields[0].Skill == null && limited.Issues.Any(i => i.Contains("同名")),
                "任一武學表遭占用時，只允許編輯元寶。");
            limited.Stage(limited.Fields.Single(), "13", 0);
            string backup = limited.Save() ?? throw new InvalidOperationException("武學表占用不應阻斷元寶。");
            var edited = new SharedProgress(module);
            Check(edited.Fields.Single().Value == 13, "武學表占用時元寶寫入結果不符。");
            edited.Restore(edited.PreviewRestore(backup));
        }
    }

    private static void TestUnknown(string module)
    {
        var path = Path.Combine(module, "moddata.xml");
        var root = GameXml.Load(path);
        root.Add(new XElement("unknown", new XAttribute("value", "保留原文")));
        var high = root.Elements("s").Single(e => e.Attr("k") == "基本内功");
        high.SetAttributeValue("v", 99999);
        var repeated = root.Elements("s").Single(e => e.Attr("k") == "美女拳法");
        root.Add(new XElement(repeated), new XElement("s", new XAttribute("k", "未知"), new XAttribute("v", "x")));
        File.WriteAllText(path, root.ToString(SaveOptions.DisableFormatting), new UTF8Encoding(true));
        var draft = new SharedProgress(module);
        Check(draft.Fields.Single(f => f.Skill == "基本内功").Value == 99999
            && !draft.Fields.Any(f => f.Skill is "美女拳法" or "未知"), "重複或未知的武學不可編輯。");
        draft.Stage(draft.Fields.Single(f => f.Skill == null), "7", 0);
        draft.Save();
        root.Elements("kv").Single(e => e.Attr("k") == "yuanbao").SetAttributeValue("v", 7);
        Check(XNode.DeepEquals(root, GameXml.Load(path)) && File.ReadAllBytes(path).AsSpan().StartsWith(Encoding.UTF8.Preamble),
            "未保留既有高值、未知欄位、編碼或重複紀錄。");
    }

    private static IEnumerable<T> ChildControls<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T control) yield return control;
            foreach (var nested in ChildControls<T>(child)) yield return nested;
        }
    }

    private static void TestWindow(string module, bool isolated)
    {
        var window = new SharedWindow(module);
        var body = (FrameworkElement)window.Content;
        body.Measure(new Size(window.Width - 16, window.Height - 40));
        body.Arrange(new Rect(0, 0, window.Width - 16, window.Height - 40));
        body.UpdateLayout();
        T Find<T>(string name) where T : DependencyObject =>
            ChildControls<T>(window).Single(c => AutomationProperties.GetName(c) == name);
        void Click(string text)
        {
            var button = ChildControls<Button>(window).Single(b => b.Content?.ToString() == text);
            Check(button.IsEnabled, $"共用按鈕不可用 {text}");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        var amount = Find<TextBox>("共用目標值");
        var changes = Find<ListBox>("共用變更清單");
        bool Shows(string text) => ChildControls<TextBlock>(window).Any(t => t.Text.Contains(text));
        Check(Shows("只影響隔離副本") == isolated && Shows("請先關閉遊戲") != isolated,
            "共用視窗必須區分原始進度與隔離副本。");
        amount.Text = "25";
        Click("加入共用草稿");
        Check(!window.Changed && changes.Items.Count == 1, "加入共用草稿不可直接寫檔。");
        Click("撤銷選取");
        Find<TextBox>("搜尋共用項目").Text = "基本內功";
        Check(amount.Text == "11" && changes.Items.Count == 0, "繁簡搜尋或撤銷失敗。");
        amount.Text = "13";
        Click("加入共用草稿");
        TemporarilyChange(Path.Combine(module, "saves", "save2"), () => Reject(() => window.CommitDraft(), "已變更"));
        Check(!window.Changed && changes.Items.Count == 1 && amount.Text == "13", "衝突時應保留畫面草稿。");
        string path;
        if (isolated)
        {
            var sharedPath = Path.Combine(module, "moddata.xml");
            byte[] original = File.ReadAllBytes(sharedPath);
            new WindowInteropHelper(window).EnsureHandle();
            void Respond(bool accept)
            {
                bool inspected = false;
                var response = window.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = window.OwnedWindows.Cast<Window>().Single();
                    try
                    {
                        dialog.Opacity = 0;
                        var text = ChildControls<TextBox>(dialog).Single().Text;
                        Check(text.Contains(sharedPath) && text.Contains("只影響隔離副本") &&
                            text.Contains("11 → 13") && text.Contains("save2"), "確認框少了路徑、差異或受影響範圍");
                        Same(sharedPath, original);
                        inspected = true;
                        string action = accept ? "確認寫回共用進度" : "返回";
                        ChildControls<Button>(dialog).Single(b => Equals(b.Content, action))
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                    finally { if (dialog.IsVisible) dialog.Close(); }
                }, DispatcherPriority.Send);
                Click("備份並寫回共用進度");
                Check(response.Task.IsCompleted, "確認視窗沒有出現");
                response.Task.GetAwaiter().GetResult();
                Check(inspected, "未核對確認視窗");
            }
            Respond(false);
            Same(sharedPath, original);
            Check(!window.Changed && changes.Items.Count == 1, "返回確認應保留草稿");
            Respond(true);
            path = Directory.GetFiles(Path.Combine(module, "SharedBackups"), "*.xml").Single();
        }
        else path = window.CommitDraft() ?? throw new InvalidOperationException("視窗未寫入共用進度。");
        Check(window.Changed && changes.Items.Count == 0 && amount.Text == "13", "共用寫回後重讀錯誤。");
        Check(Shows("請重啟遊戲") != isolated, "隔離副本無需重啟遊戲。");
        window.RestoreBackup(new SharedProgress(module).PreviewRestore(path));
        Check(window.Changed && amount.Text == "11", "還原後應通知主視窗重讀。");
        window.Close();
    }

    private static void TemporarilyChange(string path, Action test, Func<string, string>? change = null)
    {
        byte[] original = File.ReadAllBytes(path);
        DateTime stamp = File.GetLastWriteTimeUtc(path);
        byte[] altered = (byte[])original.Clone();
        if (change != null) altered = Encoding.UTF8.GetBytes(change(Encoding.UTF8.GetString(original)));
        else altered[^1] ^= 1;
        Check(!altered.AsSpan().SequenceEqual(original), "外部異動案例未改變內容。");
        try
        {
            File.WriteAllBytes(path, altered);
            File.SetLastWriteTimeUtc(path, stamp);
            test();
            Same(path, altered);
        }
        finally
        {
            File.WriteAllBytes(path, original);
            File.SetLastWriteTimeUtc(path, stamp);
        }
    }

    private static void Reject(Action action, string expected)
    {
        try { action(); }
        catch (Exception e) when (GameXml.Expected(e))
        {
            Check(e.Message.Contains(expected), $"預期「{expected}」，實際「{e.Message}」。");
            return;
        }
        throw new InvalidOperationException($"共用進度未拒絕「{expected}」。");
    }

    private static void Same(string path, byte[] bytes) =>
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes), $"{Path.GetFileName(path)} 位元組不符。");
}
