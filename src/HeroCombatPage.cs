using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static JinYongX.Rules;

namespace JinYongX;

public partial class MainWindow
{
    internal Func<string, bool> ConfirmCombat { get; set; }

    private void ShowHeroCombat()
    {
        const string title = "主角戰鬥數值　｜　各槽主角共用";
        string? root = GameFolder(store!.Source);
        if (root == null || lab != null || store.WriteBlock != null)
        {
            Card(title, Hint("攻擊、韌性與防禦由遊戲計算。請開啟含遊戲組件的 SSWS V19 安裝調整。"));
            return;
        }
        var engine = new HeroLimitStore(root);
        HeroAssemblyState state;
        int hp;
        try
        {
            state = engine.State;
            hp = Number(Person.Attr("maxhp"), 1);
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            Card(title, Warning($"無法核對組件或生命上限，暫停調整攻擊、韌性與防禦。{error.Message}"));
            return;
        }

        var current = state.Combat;
        var attack = Input("主角攻擊", current.Attack?.ToString() ?? "", 142);
        var defence = Input("主角防禦百分比", current.DefenceUnits is int d ? HeroCombat.Percent(d) : "", 142);
        var toughness = Input("主角韌性", "", 142);
        attack.ToolTip = "填入主角面板的目標攻擊。留白時依武功、屬性和裝備計算。";
        defence.ToolTip = "輸入減傷百分比，範圍 0 至未滿 100，最多四位小數。";
        toughness.ToolTip = "依目前生命上限反推最低可達成的防禦率。清空會一併取消指定防禦。";
        var preview = Hint("");
        AutomationProperties.SetName(preview, "主角戰鬥預覽");
        bool updating = false, byToughness = false;
        HeroCombat? candidate = null;
        var apply = ActionButton("套用戰鬥設定", () =>
        {
            if (candidate != null) Apply(candidate);
        }, true);
        var restore = ActionButton("恢復戰鬥原值", () => Apply(HeroCombat.Default));
        restore.IsEnabled = current != HeroCombat.Default;
        var dirty = draft!.Dirty;
        void Preview(bool? invert)
        {
            if (updating) return;
            updating = true;
            apply.IsEnabled = false;
            candidate = null;
            try
            {
                if (invert.HasValue) byToughness = invert.Value;
                int? units = null;
                if (byToughness)
                {
                    defence.Clear();
                    if (toughness.Text.Trim() != "")
                    {
                        units = HeroCombat.FromToughness(hp, Number(toughness.Text));
                        defence.Text = HeroCombat.Percent(units.Value);
                    }
                }
                else
                {
                    toughness.Clear();
                    if (defence.Text.Trim() != "")
                    {
                        units = HeroCombat.ParsePercent(defence.Text);
                        toughness.Text = HeroCombat.Toughness(hp, units.Value).ToString();
                    }
                }
                int? target = attack.Text.Trim() == "" ? null : Number(attack.Text);
                candidate = new(target, units);
                apply.IsEnabled = !dirty && candidate != current;
                preview.Foreground = Ink("#15584D");
                preview.Text = dirty ? "請先寫回或撤銷本槽草稿，再套用戰鬥設定。"
                    : units is int value
                        ? $"生命上限 {hp}　｜　預覽韌性 {toughness.Text}　｜　面板防禦 {value / 10000}%（小數捨去）"
                        : $"生命上限 {hp}　｜　防禦與韌性依遊戲計算。可填入其中一項換算另一項。";
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                preview.Foreground = Ink("#A13924");
                preview.Text = error.Message;
            }
            finally { updating = false; }
        }

        void Apply(HeroCombat target)
        {
            bool resetting = target == HeroCombat.Default;
            if (!resetting)
            {
                Check(!draft!.Dirty, "請先處理本槽草稿。");
                SaveStore.VerifyFile(store.Source, store.Original, "預覽用的進度");
            }
            string action = resetting ? "恢復攻擊、防禦與韌性的遊戲公式" : "套用主角戰鬥設定";
            string linked = target.DefenceUnits is int units
                ? $"\n目前生命上限 {hp}，預覽韌性 {HeroCombat.Toughness(hp, units)}。生命改變時韌性會跟著改變。" : "";
            string prompt = $"{action}，影響此安裝的 SSWS V19 各槽主角，隊友不變。\n\n" +
                $"原設定　{current.Summary}\n新設定　{target.Summary}{linked}\n\n" +
                $"保留主角 900 開關（目前{(state.Hero900 ? "開啟" : "關閉")}），不改生命或存檔。招式、暴擊和對手仍會影響實際傷害。\n" +
                $"組件　{engine.Source}\n原版備份　{engine.Backup}\n\n請關閉遊戲。確認後替換組件，重啟生效。要繼續嗎？";
            if (!ConfirmCombat(prompt)) return;
            if (!resetting) SaveStore.VerifyFile(store.Source, store.Original, "預覽用的進度");
            engine.SetCombat(state, target);
            var actual = engine.State;
            Check(actual == state with { Combat = target }, "組件已替換但重讀結果不符，請重載核對。");
            ShowPage(0);
            Status($"已{action}。請重啟遊戲讀取主角，核對面板與戰鬥。原版備份　{engine.Backup}");
        }

        attack.TextChanged += (_, _) => Preview(null);
        defence.TextChanged += (_, _) => Preview(false);
        toughness.TextChanged += (_, _) => Preview(true);
        Preview(false);
        Card(title + "　｜　留白沿用遊戲公式",
            Row(Stack(Label("攻擊", 15, "#15584D", true), attack),
                Stack(Label("韌性", 15, "#15584D", true), toughness),
                Stack(Label("防禦（%）", 15, "#15584D", true), defence),
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 26, 0, 0),
                    Children = { apply, restore } }),
            preview,
            Hint("輸入韌性會換算為防禦率，各槽依生命上限計算韌性。請關閉遊戲後套用，重新啟動生效。"));
    }
}
