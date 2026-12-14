using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class CompanionEdits
{
    internal const string Separator = "　｜　";

    internal sealed record Member(int Index, string Key, string Name)
    {
        internal string Display => $"{GameXml.Traditional(Name)}〔{GameXml.Traditional(Key)}〕";
    }

    internal static Member[] Members(XElement root)
    {
        var roles = root.Elements("Roles").Select((role, index) =>
            new Member(index, role.Attr("key"), role.Attr("name"))).ToArray();
        return roles.Where(member => member.Key is not ("" or "主角") &&
            roles.Count(role => role.Key == member.Key) == 1).ToArray();
    }

    internal static Change? Plan(XElement root, Member member, IReadOnlyDictionary<string, string> inputs)
    {
        void VerifyMember(XElement save) => Check(Members(save).Contains(member),
            "隊友已離隊、位置已變或角色識別碼不唯一，請重新選擇。");

        VerifyMember(root);
        var role = Role(root, member.Index);
        var edits = new List<Change>();
        foreach (var (field, input) in inputs)
        {
            if (string.IsNullOrWhiteSpace(input)) continue;
            Check(Fields.TryGetValue(field, out string? label), "無法識別此項屬性。");
            try
            {
                int target = Number(input);
                if (target != Number(role.Attr(field))) edits.Add(Attribute(root, member.Index, field, target));
            }
            catch (InvalidOperationException error)
            {
                throw new InvalidOperationException($"{label}　{error.Message}", error);
            }
        }
        if (edits.Count == 0) return null;
        return new(member.Display, string.Join(Separator, edits.Select(edit => edit.Summary)), save =>
        {
            VerifyMember(save);
            foreach (var edit in edits) edit.Edit(save);
        });
    }
}

public partial class MainWindow
{
    private void ShowCompanions()
    {
        var members = CompanionEdits.Members(Save);
        int recorded = Save.Elements("Roles").Count(role => role.Attr("key") != "主角");
        if (recorded == 0)
        {
            Card("本槽目前沒有隊友", Hint("可開啟已有隊友的進度，或在遊戲中招募隊友後重新載入本槽。"));
            return;
        }
        var excluded = members.Length < recorded ? Warning("缺少角色識別碼或識別碼重複的隊友暫停編輯。") : null;
        if (members.Length == 0)
        {
            Card("本槽沒有可選隊友", excluded!);
            return;
        }

        int index = Array.FindIndex(members, member => member.Index == actor);
        var selector = Choices("養成隊友", members.Select(member => member.Display), 210, index);
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedIndex >= 0) RoleBox.SelectedIndex = members[selector.SelectedIndex].Index;
        };
        var selection = Row(Label("修改對象"), selector);
        var roster = Stack(selection);
        if (excluded != null) roster.Children.Add(excluded);
        string rosterTitle = $"本槽隊友　{members.Length} 位可編輯";
        if (index < 0)
        {
            selection.Children.Add(Hint("請選擇一位隊友。"));
            Card(rosterTitle, roster);
            return;
        }

        var member = members[index];
        var role = Role(Save, member.Index);
        var inputs = new Dictionary<string, TextBox>();
        UIElement Section(string title, IEnumerable<string> fields)
        {
            var row = Row();
            foreach (string field in fields)
            {
                string value = role.Attr(field);
                bool readable = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                    && value.All(char.IsAsciiDigit);
                var input = Input($"隊友{Fields[field]}目標值", "", 104);
                input.IsEnabled = readable;
                input.ToolTip = readable ? "輸入新值，留白保留目前值" : "目前值缺漏或無法辨識";
                if (readable) inputs.Add(field, input);
                var fieldLabel = Label($"{Fields[field]}　{Recorded(value)}", 14, "#15584D", true);
                fieldLabel.Margin = new Thickness(0, 0, 8, 1);
                row.Children.Add(Stack(fieldLabel, input));
            }
            var heading = Label(title, 15, "#145548", true);
            heading.Margin = new Thickness(0, 5, 8, 1);
            return Stack(heading, row);
        }

        var core = Section("成長與生命內力", ["level", "exp", "leftpoint", "maxhp", "maxmp"]);
        var attributes = Section("六維", BatchEdits.SixAttributes);
        var proficiencies = Section("四系", Growth.Proficiencies.Keys);
        Change? Plan() => CompanionEdits.Plan(Save, member,
            inputs.ToDictionary(pair => pair.Key, pair => pair.Value.Text));
        var preview = Row();
        AutomationProperties.SetName(preview, "隊友養成差異");
        var stage = ActionButton("加入隊友草稿", () =>
            Stage(Plan() ?? throw new InvalidOperationException("請先輸入不同的目標值。")), true);
        selection.Children.Add(stage);
        selection.Children.Add(ActionButton("武學與天賦", () => ShowPage(1)));
        selection.Children.Add(ActionButton("換裝與詞綴", () => ShowPage(3)));
        roster.Children.Add(Hint("切換隊友前先加入草稿，未加入的輸入會清除。"));
        void RefreshPreview()
        {
            stage.IsEnabled = false;
            preview.Children.Clear();
            try
            {
                var change = Plan();
                stage.IsEnabled = change != null;
                if (change == null) preview.Children.Add(Hint("目前沒有變更。"));
                else foreach (string line in change.Summary.Split(CompanionEdits.Separator, StringSplitOptions.None))
                {
                    var difference = Warning(line);
                    difference.Margin = new Thickness(0, 1, 22, 1);
                    preview.Children.Add(difference);
                }
            }
            catch (InvalidOperationException error) { preview.Children.Add(Warning(error.Message)); }
        }
        foreach (var input in inputs.Values) input.TextChanged += (_, _) => RefreshPreview();
        RefreshPreview();
        Card(rosterTitle, roster, preview);
        Card($"{member.Display}　｜　養成數值",
            Hint("欄名旁是目前值。輸入新值或留白保留原值。備份並寫回後，在遊戲中重新讀取本槽。"),
            core, attributes, proficiencies,
            Hint("生命與內力修改的是存檔上限。直接改等級不會自動分配點數，遊戲載入時可能依模組規則調整數值。"));
    }
}
