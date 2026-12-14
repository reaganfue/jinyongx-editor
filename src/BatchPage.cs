using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

public partial class MainWindow
{
    private string batchInput = "";

    private void ResetBatch() => batchInput = "";

    private void ShowBatch()
    {
        var input = new TextBox
        {
            Text = batchInput, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 104,
            VerticalContentAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 6, 6)
        };
        AutomationProperties.SetName(input, "批次指令");
        var details = List("批次差異", 160);
        var feedback = Hint("按「預覽批次」核對對象與數值。");
        XElement? previewSource = null;
        Change? prepared = null;
        var apply = ActionButton("整批加入草稿", () =>
        {
            Check(ReferenceEquals(Save, previewSource) && prepared != null, "請依目前的草稿重新預覽。");
            draft!.Apply(prepared!);
            ResetBatch();
            ShowPage(page);
            Status($"已更新草稿　{prepared}");
        }, true);

        void Invalidate()
        {
            prepared = null;
            previewSource = null;
            apply.IsEnabled = false;
            details.ItemsSource = null;
            feedback.Text = "按「預覽批次」核對對象與數值。";
        }

        apply.IsEnabled = false;
        input.TextChanged += (_, _) =>
        {
            batchInput = input.Text;
            Invalidate();
        };
        var preview = ActionButton("預覽批次", () =>
        {
            Invalidate();
            try
            {
                var plan = BatchEdits.Plan(Save, Books, actor, input.Text);
                details.ItemsSource = plan.Lines;
                previewSource = Save;
                prepared = plan.Change;
                apply.IsEnabled = prepared != null;
                details.BringIntoView();
                feedback.Text = prepared == null ? "目前沒有需要加入草稿的變更。"
                    : $"{prepared.Summary}。確認後可整批加入草稿，在「變更與復原」可一併撤銷。";
            }
            catch (Exception ex) when (GameXml.Expected(ex))
            {
                feedback.Text = ex.Message;
                feedback.BringIntoView();
            }
        });

        void Append(string example)
        {
            input.Text = input.Text.Trim().Length == 0 ? example : input.Text.TrimEnd() + "\n" + example;
            input.CaretIndex = input.Text.Length;
            input.Focus();
            input.ScrollToEnd();
        }

        string[] NewLessons()
        {
            return Catalog.SkillTypes
                .SelectMany(type => Books.Skills[type.Key].Keys
                    .Where(name => !name.Contains('|') && !name.Contains('\n') &&
                        Person.Elements(type.Key).All(row => row.Attr("name") != name))
                    .Select(name => $"學習 | {BatchEdits.SelectedRole} | {type.Value} | {name}"
                        + (type.Key == "sp" ? "" : " | 1")))
                .Take(2).ToArray();
        }

        string? ExampleItem()
        {
            var backpack = Save.Elements("i").ToLookup(item => item.Attr("n"));
            return Books.Items.FirstOrDefault(pair => Catalog.MayAdd(pair.Value) && !Catalog.IsGear(pair.Value)
                && !pair.Key.Contains('|') && !pair.Key.Contains('\n')
                && (!backpack.Contains(pair.Key) || (backpack[pair.Key].Count() == 1
                    && !backpack[pair.Key].Single().HasElements
                    && int.TryParse(backpack[pair.Key].Single().Attr("c"), out int count) && count > 0 && count != 10)))
                .Key;
        }

        var examples = Row(
            ActionButton("主角六維 900", () => Append($"主角六維 | {HeroLimitPatch.Maximum}")),
            ActionButton("主角四系 900", () => Append($"主角四系 | {HeroLimitPatch.Maximum}")),
            ActionButton("全隊等級範例", () => Append("全隊等級 | 50")));
        var lessons = NewLessons();
        var learn = ActionButton("學習多門武功範例", () => Append(string.Join("\n", lessons)));
        learn.IsEnabled = lessons.Length >= 2;
        examples.Children.Add(learn);
        string? exampleItem = ExampleItem();
        var item = ActionButton("道具數量範例", () => Append($"道具 | {exampleItem} | 10"));
        item.IsEnabled = exampleItem != null;
        examples.Children.Add(item);

        var format = new Expander
        {
            Header = "指令格式",
            Content = Stack(
                Hint("主角六維 | 900\n主角四系 | 900\n全隊等級 | 50\n角色 | 目前隊員 | 身法 | 100"),
                Hint("學習 | 目前隊員 | 外功 | 武功名稱 | 1\n學習 | 目前隊員 | 特殊技能 | 武功名稱\n道具 | 道具名稱 | 10"),
                Hint("一行一筆，使用半形 | 分隔。隊員可填姓名、ID=角色鍵或「目前隊員」。多個對象符合時請指定完整名稱或直接選取隊員。"),
                Hint("等級、屬性、道具數量均設為指定值。道具數量 0 會移除該筆。已學武功會略過，新增武功預設未啟用。"))
        };
        Card("編輯批次", Hint($"目前隊員　{Identity(Person)}。快捷會把範例加入下方供修改。"),
            examples, input, format, Row(ActionButton("檢查主角突破", () => ShowPage(8)), HeroStatus()));
        Card("核對變更", Row(preview, apply), feedback, details,
            Hint("整批驗證成功後才可加入草稿。使用上方的存檔功能另存或寫回，並在遊戲內讀取進度確認。"));
    }
}
