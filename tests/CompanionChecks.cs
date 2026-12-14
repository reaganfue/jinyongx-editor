using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.Program;
using static JinYongX.Rules;

namespace JinYongX;

internal static class CompanionChecks
{
    internal static void Run(string source, string? screenshots)
    {
        if (screenshots != null) Directory.CreateDirectory(screenshots);
        var temp = Directory.CreateTempSubdirectory("JinYongX-Companions-");
        try
        {
            string module = Path.Combine(temp.FullName, "gamedata", "modcache", "SSWS");
            string scripts = Directory.CreateDirectory(Path.Combine(module, "Scripts")).FullName;
            string saves = Directory.CreateDirectory(Path.Combine(module, "saves")).FullName;
            File.Copy(source + ".xml", module + ".xml");
            string shared = Path.Combine(module, "moddata.xml");
            File.Copy(Path.Combine(source, "moddata.xml"), shared);
            foreach (string file in Directory.EnumerateFiles(Path.Combine(source, "Scripts"), "*.xml"))
                File.Copy(file, Path.Combine(scripts, Path.GetFileName(file)));
            foreach (string file in MainWindow.FindSlots(source))
                File.Copy(file, Path.Combine(saves, Path.GetFileName(file)));

            var target = MainWindow.FindSlots(saves)[0];
            var original = File.ReadAllBytes(target);
            var root = new SaveDraft(original).Root;
            var members = CompanionEdits.Members(root);
            Check(members.All(member => member.Key != "主角"), "正式隊友選項不得包含主角。");
            if (members.Length == 0)
            {
                var empty = new MainWindow(temp.FullName);
                Press(empty, "12　隊友養成");
                CheckEmpty(empty);
                empty.Close();
                Console.WriteLine("隊友養成 WPF　單主角空狀態通過");
                return;
            }
            CheckRules(original, members[0]);

            string singlePath = Path.Combine(saves, "save98"), emptyPath = Path.Combine(saves, "save99");
            var single = XDocument.Load(target, LoadOptions.PreserveWhitespace);
            single.Root!.Elements("Roles").Where((role, position) =>
                role.Attr("key") != "主角" && position != members[0].Index).Remove();
            single.Save(singlePath, SaveOptions.DisableFormatting);
            single.Root!.Elements("Roles").Where(role => role.Attr("key") != "主角").Remove();
            single.Save(emptyPath, SaveOptions.DisableFormatting);
            var snapshot = Directory.EnumerateFiles(saves).Append(shared).Append(module + ".xml")
                .ToDictionary(file => file, File.ReadAllBytes);

            var window = new MainWindow(temp.FullName);
            T Find<T>(string name) where T : DependencyObject =>
                Controls<T>(window).Single(control => AutomationProperties.GetName(control) == name);
            Button Action(string name) => Controls<Button>(window).Single(button => Equals(button.Content, name));
            void Click(string name) => Press(window, name);
            TextBox Input(string field) => Find<TextBox>($"隊友{Fields[field]}目標值");
            string Preview() => string.Join("\n", Find<WrapPanel>("隊友養成差異").Children.OfType<TextBlock>().Select(line => line.Text));
            const string page = "12　隊友養成";
            const string stage = "加入隊友草稿";

            Click(page);
            var selector = Find<ComboBox>("養成隊友");
            Check(selector.Items.Count == members.Length && selector.SelectedIndex == -1, "主角預設選擇不得當作隊友。");
            selector.SelectedIndex = 0;
            int navigationIndex = members.Length > 1 ? 1 : 0;
            if (navigationIndex == 1)
            {
                Input("level").Text = "9";
                Find<ComboBox>("養成隊友").SelectedIndex = navigationIndex;
                Check(window.RoleBox.SelectedIndex == members[navigationIndex].Index && Input("level").Text == "",
                    "切換隊友必須重新綁定欄位並清除上一位未加入的輸入。");
            }
            Click("武學與天賦");
            Check(window.RoleBox.SelectedIndex == members[navigationIndex].Index && Find<ListBox>("已學武學") != null,
                "武學入口應保留選取隊友。");
            Click(page);
            Click("換裝與詞綴");
            Check(window.RoleBox.SelectedIndex == members[navigationIndex].Index, "換裝入口應保留選取隊友。");
            Click(page);
            Find<ComboBox>("養成隊友").SelectedIndex = 0;

            var selectedRole = Role(root, members[0].Index);
            string[] keys = ["level", "exp", "maxhp", "maxmp", "shenfa", "jianfa"];
            var fields = keys.ToDictionary(key => key, key => Different(selectedRole, key));
            foreach (var (field, value) in fields) Input(field).Text = value;
            Input("maxmp").Text = "0";
            Check(!Action(stage).IsEnabled && Preview().Contains("內力上限", StringComparison.Ordinal) &&
                !window.Write.IsEnabled && File.ReadAllBytes(target).SequenceEqual(original), "預覽應拒絕零內力上限且不寫入。");
            Input("maxmp").Text = fields["maxmp"];
            Check(Action(stage).IsEnabled && fields.All(pair => Preview().Contains(
                $"{Fields[pair.Key]}　{selectedRole.Attr(pair.Key)} → {pair.Value}", StringComparison.Ordinal)),
                "差異預覽未完整呈現變更。");
            Render(window, screenshots, "CompanionTraining");
            Click(stage);
            Check(window.Write.IsEnabled && File.ReadAllBytes(target).SequenceEqual(original), "加入草稿時不得寫回。");
            Click("07　變更與復原");
            var queued = Find<ListBox>("變更清單");
            Check(queued.Items.Count == 1 && ((Change)queued.Items[0]).Group == members[0].Display,
                "多欄養成要合為隊友的一筆草稿。");
            Click("撤銷選取");
            Check(!window.Write.IsEnabled, "單次撤銷應取消這一組改動。");
            Click(page);
            foreach (var (field, value) in fields) Input(field).Text = value;
            Click(stage);
            string backup = window.CommitDraft()!;
            Check(Find<ComboBox>("養成隊友").SelectedIndex == 0, "寫回重讀後應保留隊友選擇。");
            Check(File.ReadAllBytes(backup).SequenceEqual(original), "備份與原檔不同。");
            foreach (var (field, value) in fields) selectedRole.SetAttributeValue(field, value);
            Check(XNode.DeepEquals(GameXml.Load(target), root), "重讀存檔發現目標值不符或其他資料遭修改。");
            Check(snapshot.All(pair => pair.Key == target || pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))),
                "寫回影響其他槽或共用資料。");
            window.RestoreBackup(backup);
            Check(snapshot.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))), "還原後位元內容與快照不符。");

            window.SlotBox.SelectedIndex = window.SlotBox.Items.Count - 2;
            Check(Find<ComboBox>("養成隊友").Items.Count == 1 && File.ReadAllBytes(singlePath).SequenceEqual(snapshot[singlePath]),
                "單隊友槽應只列一人，且切槽不得寫入。");
            Find<ComboBox>("養成隊友").SelectedIndex = 0;
            Check(Input("level").IsEnabled && window.RoleBox.SelectedIndex == 1, "應可選取並編輯單隊友槽的唯一隊友。");
            window.SlotBox.SelectedIndex = window.SlotBox.Items.Count - 1;
            CheckEmpty(window);
            window.Close();
            Console.WriteLine($"隊友養成 WPF　{members.Length} 位隊友的樣本、單隊友、空狀態、武學與換裝、預覽、撤銷、重讀與還原通過");
        }
        finally { temp.Delete(recursive: true); }
    }

    private static string Different(XElement role, string key)
    {
        int value = Number(role.Attr(key));
        return (value == int.MaxValue ? value - 1 : value + 1).ToString();
    }

    private static void Press(MainWindow window, string name)
    {
        var button = Controls<Button>(window).Single(item => Equals(item.Content, name));
        Check(button.IsEnabled, $"按鈕不可操作　{name}");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void CheckEmpty(MainWindow window) => Check(
        Controls<TextBlock>(window).Any(text => text.Text == "本槽目前沒有隊友") &&
        !Controls<Button>(window).Any(button => Equals(button.Content, "加入隊友草稿")), "單主角槽應顯示空狀態。");

    private static void CheckRules(byte[] bytes, CompanionEdits.Member member)
    {
        var draft = new SaveDraft(bytes);
        var role = Role(draft.Root, member.Index);
        role.SetAttributeValue("maxhp", "99060");
        role.SetAttributeValue("leftpoint", null);
        var baseline = new XElement(draft.Root);
        Check(CompanionEdits.Plan(draft.Root, member, new Dictionary<string, string>
        {
            ["maxhp"] = "099060", ["leftpoint"] = " "
        }) == null, "同數值及未記錄欄位的空白輸入應略過。");
        Reject(() => CompanionEdits.Plan(draft.Root, member with { Key = "主角", Index = 0 },
            new Dictionary<string, string> { ["level"] = "12" }), "應拒絕從隊友入口指定主角。");
        Reject(() => CompanionEdits.Plan(draft.Root, member,
            new Dictionary<string, string> { ["leftpoint"] = "2" }), "不得建立缺漏欄位。");
        var duplicate = new XElement(draft.Root);
        duplicate.Add(new XElement(role));
        Reject(() => CompanionEdits.Plan(duplicate, member, new Dictionary<string, string> { ["level"] = "12" }),
            "重複 ID 的資料不得寫入。");

        var change = CompanionEdits.Plan(draft.Root, member, new Dictionary<string, string>
        {
            ["level"] = "11", ["exp"] = "0"
        })!;
        draft.Apply(change);
        var after = Role(draft.Root, member.Index);
        Check(after.Attr("level") == "11" && after.Attr("exp") == "0" && after.Attr("maxhp") == "99060" &&
            after.Attribute("leftpoint") == null, "經驗下限和既有超額或缺欄資料未保存。");
        draft.Remove(0);
        Check(draft.Encode().SequenceEqual(bytes), "撤銷後應回到原始位元內容。");

        var stale = CompanionEdits.Plan(draft.Root, member, new Dictionary<string, string>
        {
            ["level"] = "12", ["shenfa"] = "48"
        })!;
        draft.Apply(Attribute(draft.Root, member.Index, "shenfa", 50));
        var prior = draft.Encode();
        Reject(() => draft.Apply(stale), "預覽後已改過的欄位應拒絕，整筆不得部分套用。");
        Check(draft.Changes.Count == 1 && draft.Encode().SequenceEqual(prior) && Role(draft.Root, member.Index).Attr("level") ==
            Role(baseline, member.Index).Attr("level"), "分批套用失敗後沒有回到原草稿。");
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException(message);
    }
}
