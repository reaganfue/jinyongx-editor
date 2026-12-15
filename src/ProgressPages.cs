using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using Microsoft.Win32;
using static JinYongX.Rules;

namespace JinYongX;

public partial class MainWindow
{
    private void ShowTime()
    {
        string before = Save.ValueOf("date");
        var date = Input("目標日期時間", before, 218);
        var preview = Warning("");
        var amount = Input("移動時間量", "1", 74);
        var unit = Choices("時間單位", ["天","時辰（2 小時）","小時","分鐘"], 160);
        var hour = Choices("時辰起點", ["子 23 時","丑 01 時","寅 03 時","卯 05 時","辰 07 時","巳 09 時",
            "午 11 時","未 13 時","申 15 時","酉 17 時","戌 19 時","亥 21 時"], 132);
        DateTime TargetTime() => ParseDate(date.Text);
        TimeGuide? filledFrom = null;
        date.TextChanged += (_, _) => filledFrom = null;
        void ApplyTime()
        {
            filledFrom?.VerifySources();
            Stage(Clock(Save, TargetTime()));
        }
        void SetTime(DateTime time) => date.Text = time.ToString(DateFormat, CultureInfo.InvariantCulture);
        void Move(int sign)
        {
            long count = (long)Number(amount.Text, 1) * sign;
            long tick = unit.SelectedIndex switch
            {
                0 => TimeSpan.TicksPerDay, 1 => 2 * TimeSpan.TicksPerHour,
                2 => TimeSpan.TicksPerHour, _ => TimeSpan.TicksPerMinute
            };
            try { SetTime(TargetTime().AddTicks(checked(tick * count))); }
            catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException)
            { throw new InvalidOperationException("超出日期可表示的範圍，請縮小移動時間。"); }
        }
        Watch(preview, () =>
        {
            var time = TargetTime();
            var change = Clock(Save, time);
            int days = (time.Date - ParseDate(before).Date).Days;
            string period = "子丑寅卯辰巳午未申酉戌亥"[((time.Hour + 1) / 2) % 12] + "時";
            return $"{change.Summary}　{period}　跨越 {days:+0;-0;0} 個日界。回調不撤銷舊事件，直接跳日可能略過結算。";
        }, date);
        Card("設定遊戲日曆", Row(Label("年月日與時間"), date, ActionButton("套用時間", ApplyTime, true),
                ActionButton("回到原值", () => date.Text = before)),
            Row(Label("以輸入值移動"), amount, unit, ActionButton("前進", () => Move(1)), ActionButton("回調", () => Move(-1))),
            Row(Label("傳統時辰換算"), hour, ActionButton("填入當日整點", () => SetTime(TargetTime().Date.AddHours((23 + 2*hour.SelectedIndex)%24)))),
            preview, Hint("時辰為傳統兩小時換算。只同步本槽日期與選單摘要，事件起算、限購、獎勵、真實時間和周目保持不變。"));
        ShowTimeGuide(date, before, source => filledFrom = source);
        string TextOf(string key) => Save.ValueOf(key) is { Length: > 0 } value ? value : "未記錄";
        Card("本局進度", Label($"地點　{TextOf("currentBigMap")}　｜　門派　{TextOf("menpai")}　｜　道德　{TextOf("daode")}　｜　周目　{TextOf("round")}"),
            Hint($"稱號　{TextOf("currentNick")}　｜　模式　{TextOf("mode")}　｜　上一事件　{TextOf("prevStory")}"),
            Hint($"共用金元寶　{YuanbaoBalance}　｜　稱號清單　{string.Join("、", Books.Shared?.Elements("n").Select(n => n.Value) ?? [])}"));
        var search = Input("篩選進度鍵", "", 222);
        var filter = Choices("紀錄類別", ["好感與其他 HAOGAN 鍵","戰鬥紀錄","商店紀錄","其他進度","共用武學上限"], 228);
        var list = List("進度明細", 205);
        void Filter()
        {
            var selectedRows = filter.SelectedIndex switch
            {
                0 => Save.Elements("k").Where(k => k.Attr("k").StartsWith("HAOGAN", StringComparison.Ordinal)),
                1 => Save.Elements("b"),
                2 => Save.Elements("k").Where(k => k.Attr("k").StartsWith("shopBuyKey_", StringComparison.Ordinal)),
                4 => Books.Shared?.Elements("s") ?? [],
                _ => Save.Elements("k").Where(k => k.Attr("k") is not ("UUID" or "log")
                    && !k.Attr("k").StartsWith("HAOGAN", StringComparison.Ordinal)
                    && !k.Attr("k").StartsWith("shopBuyKey_", StringComparison.Ordinal))
            };
            list.ItemsSource = selectedRows.Where(k => GameXml.Matches(k.Attr("k"), search.Text))
                .Select(k => $"{k.Attr("k")}　　{k.Attr("v")}").DefaultIfEmpty("未找到資料").ToArray();
        }
        filter.SelectionChanged += (_, _) => Filter();
        search.TextChanged += (_, _) => Filter();
        Filter();
        Card("進度明細（唯讀）", Row(filter, Label("篩選"), search), list,
            Hint("可至「好感與道德」或「共用進度」調整已辨識的項目。其他 HAOGAN 鍵可能是劇情計數，缺值不視為零。"));
    }

    private void ShowTimeGuide(TextBox date, string before, Action<TimeGuide> markSource)
    {
        var data = TimeGuide.Read(Books.Scripts, Save);
        if (data.Entries.Count == 0)
        {
            Card("劇情時間", Hint("此版本未讀到日數條件或計時動作，仍可手動設時。" + string.Join(" ", data.Issues)));
            return;
        }
        var rows = data.Entries.OrderBy(e => e.At ?? DateTime.MaxValue).ToArray();
        var search = Input("搜尋劇情時間", "", 170);
        var kind = Choices("時間篩選", ["所有條件", "只看跨過的條件", "開局日數", "相對計時"], 157);
        var count = Hint("");
        AutomationProperties.SetName(count, "時間跨界摘要");
        var list = List("劇情時間清單", 123);
        var detail = Hint("");
        AutomationProperties.SetName(detail, "時間條件說明");
        var status = Warning("");
        TimeEntry[] results = [];
        TimeEntry? Selected() => list.SelectedIndex >= 0 && list.SelectedIndex < results.Length
            ? results[list.SelectedIndex] : null;
        void Fill(int seconds)
        {
            var entry = Selected();
            if (entry?.At is not DateTime point) return;
            data.VerifySources();
            date.Text = point.AddSeconds(seconds).ToString(DateFormat, CultureInfo.InvariantCulture);
            markSource(data);
            date.Focus();
            date.SelectAll();
            date.BringIntoView();
            Status($"已填入「{GameXml.Traditional(entry.Name)}」的推算時間，尚未加入草稿。核對後按「套用時間」。");
        }
        var prior = ActionButton("填入界線前一秒", () => Fill(-1));
        var earlier = ActionButton("填入界線前一天", () => Fill(-86400));
        var inspect = ActionButton("查看這段劇情", () =>
        {
            if (Selected() is { } chosen)
                new Adventure(Books.Scripts, Save, actor, Prepare, chosen.Source) { Owner = this }.ShowDialog();
        });
        void DescribeTime()
        {
            var entry = Selected();
            prior.IsEnabled = entry?.At > DateTime.MinValue;
            earlier.IsEnabled = entry?.At >= DateTime.MinValue.AddDays(1);
            inspect.IsEnabled = entry != null && entry.Source.Length > 0;
            if (entry == null)
            {
                detail.Text = "沒有符合篩選的條件。可清空搜尋，或改為「所有條件」。";
                return;
            }
            string route = entry.Source == entry.Target ? "全域觸發" :
                $"來源 {entry.Source}" + (entry.Relative && entry.Target != "" ? $"　後續 {entry.Target}" : "");
            detail.Text = GameXml.Traditional(route + "　" + entry.Other);
        }
        void Filter()
        {
            var previous = Selected();
            DateTime from = default, to = default;
            bool valid = false;
            try
            {
                from = ParseDate(before);
                to = ParseDate(date.Text);
                valid = true;
            }
            catch (InvalidOperationException) { /* 輸入期間由上方日曆顯示錯誤。 */ }
            bool Crosses(TimeEntry entry) => valid && entry.Crossed(from, to);
            results = rows.Where(e => (kind.SelectedIndex switch
            {
                1 => Crosses(e), 2 => !e.Relative, 3 => e.Relative, _ => true
            }) && GameXml.Matches($"{e.Name} {e.Source} {e.Target} {e.Days} {e.Other}", search.Text)).ToArray();
            string Direction(TimeEntry entry) => entry.At == null ? "未定" : !valid ? "預覽" :
                Crosses(entry) ? (to > from ? "跨過" : "回撥") : to >= entry.At ? "已過界" : "未過界";
            list.ItemsSource = results.Select(e =>
                $"{Direction(e)}　{e.Display}　{(e.Relative ? "相對" : "開局")} {e.Days} 日　{GameXml.Traditional(e.Name)}"
                + (e.Source != e.Target ? $"　← {GameXml.Traditional(e.Source)}" : "")).ToArray();
            list.SelectedIndex = results.Length == 0 ? -1 : Math.Max(0, Array.IndexOf(results, previous));
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            count.Text = $"顯示 {results.Length}／{rows.Length} 筆";
            status.Text = (valid ? $"全部條件中，{(to < from ? "回撥" : "前進")}跨過 {rows.Count(Crosses)} 筆" : "日期未填妥，暫停跨界預覽")
                + $"，無法推算 {rows.Count(e => e.At == null)} 筆。只比對時間，其他前置與實際觸發仍待遊戲確認。"
                + string.Join(" ", data.Issues);
            DescribeTime();
        }
        list.SelectionChanged += (_, _) => DescribeTime();
        search.TextChanged += (_, _) => Filter();
        date.TextChanged += (_, _) => Filter();
        kind.SelectionChanged += (_, _) => Filter();
        Filter();
        Card("劇情時間　｜　V19 內建條件推算", Row(Label("劇情或門派"), search, kind, count),
            status, list, detail, Row(prior, earlier, inspect),
            Hint("開局從 0001-01-01 10:00:00 算完整天數，超過指定天數才過界。相對計時需有本槽起算紀錄。填入只改上方輸入框。"));
    }

    private void ShowReview()
    {
        var editor = draft!;
        var changes = List("變更清單", 204);
        changes.ItemsSource = editor.Changes.ToArray();
        changes.SelectedIndex = editor.Changes.Count - 1;
        void Undo(int index)
        {
            editor.Remove(index);
            ClearSelectionState();
            ShowPage(6);
            Status("已撤銷選定變更。");
        }
        var remove = ActionButton("撤銷選取", () => Undo(changes.SelectedIndex));
        var clear = ActionButton("取消全部", () =>
        {
            if (!Confirm("取消全部", "要捨棄目前所有草稿變更嗎？")) return;
            editor.Reset();
            ClearSelectionState();
            ShowPage(6);
            Status("已取消草稿，磁碟進度不變。");
        });
        remove.IsEnabled = clear.IsEnabled = editor.Dirty;
        Card($"{Path.GetFileName(store!.Source)}　｜　{editor.Changes.Count} 項變更", changes, Row(remove,clear),
            Hint("依操作順序列出變更。撤銷若影響後續項目，請先撤銷相依的變更。"));
        var restore = ActionButton("選擇備份還原", RestoreSlot);
        restore.IsEnabled = store.WriteBlock == null && !editor.Dirty;
        Card("備份與復原", Hint(store.WriteBlock ?? store.BackupFolder), Row(restore, ActionButton("比較進度", () => ShowPage(5))),
            Warning("還原前請先另存或處理草稿。只接受同槽、共用進度相符且寫後內容未再變動的備份。還原前會另作備份。"));
    }

    private void Export(object sender, RoutedEventArgs e) => Run(() =>
    {
        var dialog = new SaveFileDialog { Title = "另存獨立副本（保留草稿）", Filter = "明文進度|*.xml", DefaultExt = ".xml",
            AddExtension = true, FileName = $"{Path.GetFileNameWithoutExtension(store!.Source)}-{DateTime.Now:yyyyMMdd-HHmmss}.xml" };
        if (dialog.ShowDialog(this) != true) return;
        store.Export(draft!.Encode(), dialog.FileName);
        Status("已另存獨立副本，未寫回遊戲。草稿仍保留。　" + dialog.FileName);
    });

    private void AfterCommit(string? backup, string verb)
    {
        string path = store!.Source;
        draft!.Reset();
        try
        {
            Open(DirectoryMode ? WorkingFolder : path, path);
            string next = lab == null ? $"請先在遊戲重新讀取{(IsVanilla ? "原版" : "")} {Path.GetFileName(path)}，避免舊進度覆蓋。" : "只影響隔離副本。";
            Status(backup == null ? "目前磁碟已是相同內容，無須重寫。" : $"已{verb}並重讀。{next}\n備份　{backup}");
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            store = null;
            draft = null;
            ShowPage(0);
            Status($"磁碟已{verb}，畫面未能重載。請先重新開啟該檔。備份　{backup}　{error.Message}", true);
        }
    }

    private void WriteSlot(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (draft?.Dirty != true || store == null) return;
        var preview = string.Join("\n", draft.Changes.Take(7));
        if (draft.Changes.Count > 7) preview += $"\n另有 {draft.Changes.Count-7} 項，詳見變更與復原。";
        string effect = lab == null ? "僅通過檔案層測試。請確認遊戲未在存檔，寫回後先重讀此槽。" : "只寫入隔離副本的這一槽。";
        if (!Confirm(Write.Content.ToString()!, $"{store.Source}\n\n{preview}\n\n{effect}繼續嗎？")) return;
        CommitDraft();
    });

    private IDisposable LockDefinitions() => lab?.Lock() ?? SaveStore.AcquireMutex(Path.Combine(Books.Scripts, "items.xml"));

    internal string? CommitDraft()
    {
        string? backup;
        if (IsVanilla) backup = store!.Save(draft!.Encode());
        else
        {
            using var definitions = LockDefinitions();
            Books.VerifySources();
            VerifyRelationSources();
            backup = store!.Save(draft!.Encode());
        }
        AfterCommit(backup, "寫回");
        return backup;
    }

    private void RestoreSlot()
    {
        Check(!draft!.Dirty, "請先處理草稿。");
        Check(Directory.Exists(store!.BackupFolder), "此槽尚未建立備份。");
        var dialog = new OpenFileDialog { Title = "選擇同一槽的備份", Filter = "存檔備份|*.xml",
            InitialDirectory = store.BackupFolder };
        if (dialog.ShowDialog(this) != true) return;
        var old = new SaveDraft(store.PreviewRestore(dialog.FileName));
        if (!Confirm("還原整份進度", $"{store.Source}\n\n目前　{SummaryOf(Save)}\n還原至　{SummaryOf(old.Root)}\n\n備份檔　{Path.GetFileName(dialog.FileName)}\n將先備份現況，繼續嗎？")) return;
        RestoreBackup(dialog.FileName);
    }

    internal void RestoreBackup(string path)
    {
        string? backup;
        if (IsVanilla) backup = store!.Restore(path);
        else
        {
            using var definitions = LockDefinitions();
            var module = Directory.GetParent(Books.Scripts)!;
            bool hasDefinitions = lab != null || module.Parent?.Parent?.Parent is { } root &&
                Directory.Exists(Path.Combine(root.FullName, "DefinitionBackups"));
            if (hasDefinitions || Directory.Exists(Path.Combine(module.FullName, "DirectItemBackups")))
            {
                Books.VerifySources();
                var old = new SaveDraft(store!.PreviewRestore(path));
                static IEnumerable<string> Items(XElement root) =>
                    root.Elements("i").Concat(root.Elements("XiangziItems")).Concat(root.Elements().Elements("e"))
                        .Select(item => item.Attr("n"));
                foreach (string name in Items(old.Root).Except(Items(Save)))
                    Check(Books.Items.ContainsKey(name), $"缺少「{name}」的定義，請先在工作室還原相符的道具表。");
                if (hasDefinitions) SkillReferences.CheckRestore(Save, old.Root, Books);
            }
            backup = store!.Restore(path);
        }
        AfterCommit(backup, "還原");
    }
}
