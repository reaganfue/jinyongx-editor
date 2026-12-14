using System.IO;
using System.Windows.Controls;
using Microsoft.Win32;

namespace JinYongX;

public partial class MainWindow
{
    private string? heroFolder;

    private TextBlock HeroStatus()
    {
        var root = selected == null ? null : GameFolder(selected.Path);
        if (root == null) return Warning("無法由此進度判斷組件。請先核對遊戲根目錄。");
        try
        {
            return new HeroLimitStore(root).Enabled
                ? Hint("此安裝已套用主角 900。裝備和武學加成另計，請重啟遊戲後確認。")
                : Warning("尚未啟用主角 900，遊戲可能在讀檔或升級後調低數值。");
        }
        catch (Exception ex) when (GameXml.Expected(ex)) { return Warning(ex.Message); }
    }

    private static string? GameFolder(string slot)
    {
        var saves = Directory.GetParent(slot);
        var module = saves?.Parent;
        if (saves?.Name != "saves" || module?.Name != "SSWS" ||
            module.Parent?.Name != "modcache" || module.Parent.Parent?.Name != "gamedata") return null;
        return module.Parent.Parent.Parent?.FullName;
    }

    private void ShowHeroLimit()
    {
        Body.Children.Add(Label("主角突破　｜　六維與四系", 23, "#16483E", true));
        var choose = ActionButton("指定遊戲根目錄", () =>
        {
            var picker = new OpenFolderDialog { Title = "選擇含有金庸群侠传X_Data 的遊戲根目錄" };
            if (picker.ShowDialog(this) != true) return;
            heroFolder = picker.FolderName;
            ShowPage(8);
        });
        Card("選擇要修改的遊戲", Hint("適用於指定組件的 SSWS V19。這項設定會影響該安裝下所有槽位的主角，與目前選取的隊員無關。"),
            Row(choose, ActionButton("重新檢查", () => ShowPage(8)), ActionButton("回到角色養成", () => ShowPage(0))));
        if (heroFolder == null)
        {
            Card("尚未選擇遊戲", Hint("請指定遊戲根目錄。單獨的存檔或資料表副本無法用來判斷遊戲組件。"));
            return;
        }

        var files = new HeroLimitStore(heroFolder);
        HeroAssemblyState state;
        try { state = files.State; }
        catch (Exception ex) when (GameXml.Expected(ex))
        {
            Card("無法確認組件", Hint(files.Source), Warning(ex.Message));
            return;
        }
        bool enabled = state.Hero900;
        bool combat = state.Combat != HeroCombat.Default;
        var toggle = ActionButton(enabled ? "恢復原始限制" : "啟用主角 900", () =>
        {
            string warning = enabled
                ? "將恢復主角原始上限。下次讀檔時超額值可能降低，再存檔會寫入降低後的數值。請先另存進度。"
                : "將備份並修改遊戲組件，讓 SSWS V19 各槽主角的六維與四系基值上限變為 900。遊戲內效果尚待驗證。";
            if (combat) warning += "已套用的主角戰鬥設定會保留。";
            if (!Confirm(enabled ? "恢復原始限制" : "啟用主角 900",
                $"{warning}\n\n{files.Source}\n\n不會寫入存檔。已關閉遊戲並確認繼續嗎？")) return;
            ApplyHeroLimit(files, !enabled);
        }, true);
        Card(enabled ? "已套用主角 900 組件" : combat ? "原始上限，已套用主角戰鬥設定" : state.Live ? "原始上限，已安裝即時戰鬥模組" : "目前為原版組件", Label(files.Source),
            Hint($"原版備份　{files.Backup}"), Row(toggle, Hint("請先關閉遊戲，完成後重新啟動並讀取進度。")));
        Card("調整主角基礎值",
            Hint("到「角色養成」選取主角，點選悟性、身法、臂力、根骨、福緣、定力或拳掌、劍法、刀法、奇門。輸入目標值後加入草稿，再備份並寫回。"),
            Hint("啟用只改上限。隊友、其他角色及全域戰鬥公式沿用原規則。裝備與武學仍會另外加成，遊戲角色面板的等號後顯示最終值。"),
            Warning("恢復原始限制會保留目前存檔及戰鬥設定。原版讀入後可能調低超額數值，建議先另存進度。"));
    }

    internal void ApplyHeroLimit(HeroLimitStore files, bool enable)
    {
        if (enable) files.Enable();
        else files.Restore();
        ShowPage(8);
        Status(enable ? "已備份並套用主角 900。請重啟遊戲後核對。" : "已恢復主角原始上限。請重啟遊戲，存檔維持不變。");
    }
}
