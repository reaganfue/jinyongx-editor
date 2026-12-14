using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace JinYongX;

internal sealed class SharedWindow : Window
{
    private readonly string module;
    private readonly bool isolated;
    private SharedProgress progress;
    private bool changed;
    public bool Changed => changed || progress.Changed;

    private readonly TextBlock scope = Label("");
    private readonly TextBlock selected = Label("", 20);
    private readonly TextBlock explanation = Label("");
    private readonly TextBlock status = Label("");
    private readonly TextBox search = new() { Padding = new Thickness(8, 6, 8, 6) };
    private readonly TextBox amount = new() { Width = 123, Padding = new Thickness(8, 6, 8, 6) };
    private readonly ListBox fields = new();
    private readonly ListBox changes = new();
    private readonly ComboBox mode = new() { ItemsSource = new[] { "設為", "增加", "減少" },
        SelectedIndex = 0, Width = 90, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button stage;
    private readonly Button write;
    private readonly Button restore;
    private readonly Button undo;
    private readonly Button clear;
    private static string Impact(SharedProgress progress, bool isolated) => (isolated ? "只影響隔離副本　" : "") + $"SSWS V19　全部周目與槽位（{progress.SlotNames}）";
    private static string Timing(bool isolated) => isolated
        ? "寫回後會重讀副本，正式進度維持原狀。檔案核對無需啟動遊戲，遊戲內效果尚待驗證。"
        : "請先關閉遊戲，避免舊資料覆寫。完成後重新啟動，讀取不同槽位核對。遊戲內效果尚待驗證。";

    public SharedWindow(string module)
    {
        this.module = module;
        isolated = ModLab.FromScripts(Path.Combine(module, "Scripts")) != null;
        progress = new SharedProgress(module);
        Title = "共用進度　｜　金元寶與武學解鎖" + (isolated ? "　｜　隔離副本" : "");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 990;
        Height = 685;
        MinWidth = 880;
        MinHeight = 590;
        FontFamily = new FontFamily("Microsoft JhengHei UI");
        FontSize = 15;
        Background = Ink("#F5F4EF");
        Foreground = Ink("#193D37");
        AutomationProperties.SetName(search, "搜尋共用項目");
        AutomationProperties.SetName(fields, "共用項目");
        AutomationProperties.SetName(changes, "共用變更清單");
        AutomationProperties.SetName(mode, "共用調整方式");
        AutomationProperties.SetName(amount, "共用目標值");
        stage = ActionButton("加入共用草稿", Stage);
        write = ActionButton("備份並寫回共用進度", Write, true);
        restore = ActionButton("還原共用備份", StartRestore);
        undo = ActionButton("撤銷選取", () =>
        {
            if (changes.SelectedItem is SharedProgress.Edit edit) progress.Undo(edit.Item);
            RefreshChanges();
        });
        clear = ActionButton("清空草稿", () =>
        {
            if (!AllowDiscard()) return;
            progress.Reset();
            RefreshChanges();
        });
        Content = BuildLayout();
        fields.SelectionChanged += (_, _) => SelectField();
        search.TextChanged += (_, _) => Filter();
        mode.SelectionChanged += (_, _) => SelectField();
        changes.SelectionChanged += (_, _) => undo.IsEnabled = changes.SelectedItem != null;
        Closing += (_, e) => e.Cancel = !AllowDiscard();
        Refresh();
    }

    private static SolidColorBrush Ink(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
    private static TextBlock Label(string text, int size = 15) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
        FontWeight = size > 15 ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 3, 0, 6)
    };

    private static Button MakeButton(string text, bool primary)
    {
        var button = new Button
        {
            Content = text, Background = primary ? Ink("#15584D") : Brushes.White,
            Foreground = primary ? Brushes.White : Ink("#15584D"), BorderBrush = Ink("#B7CBC4"),
            Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 7, 12, 7)
        };
        if (primary) button.IsEnabledChanged += (_, _) => button.Foreground =
            button.IsEnabled ? Brushes.White : Ink("#61736D");
        return button;
    }

    private Button ActionButton(string text, Action action, bool primary = false)
    {
        var button = MakeButton(text, primary);
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception e) when (GameXml.Expected(e)) { Notice(e.Message, true); }
        };
        return button;
    }

    private static void DockAt(DockPanel panel, Dock side, params UIElement[] children)
    {
        foreach (var child in children)
        {
            DockPanel.SetDock(child, side);
            panel.Children.Add(child);
        }
    }

    private UIElement BuildLayout()
    {
        var body = new DockPanel { Margin = new Thickness(22, 15, 22, 15) };
        var path = Label(progress.Source, 13);
        path.Foreground = Ink("#536D65");
        var header = Label("共用進度　｜　金元寶與武學解鎖", 22);
        var warning = Label(Timing(isolated), 14);
        warning.Foreground = Ink("#965813");
        DockAt(body, Dock.Top, header, path,
            new ScrollViewer { Content = scope, MaxHeight = 60, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, warning);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(ActionButton("重載共用進度", () => { if (AllowDiscard()) Reload(); }));
        actions.Children.Add(restore);
        actions.Children.Add(write);
        actions.Children.Add(ActionButton("關閉", Close));
        DockAt(body, Dock.Bottom, actions, new ScrollViewer
            { Content = status, Height = 62, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var left = new DockPanel { Width = 302, Margin = new Thickness(0, 10, 18, 10) };
        DockAt(left, Dock.Top, Label("搜尋金元寶或內外功", 16), search, Label("項目　／　原有金元寶或解鎖等級", 13));
        left.Children.Add(fields);
        DockAt(body, Dock.Left, left);
        var editor = new DockPanel { Margin = new Thickness(16, 10, 16, 10) };
        var input = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) };
        input.Children.Add(mode);
        input.Children.Add(amount);
        input.Children.Add(stage);
        DockAt(editor, Dock.Top, selected, explanation, input, Label("待寫回的差異", 17));
        var cancel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0) };
        cancel.Children.Add(undo);
        cancel.Children.Add(clear);
        DockAt(editor, Dock.Bottom, cancel);
        editor.Children.Add(changes);
        body.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(7),
            Child = editor, Margin = new Thickness(0, 10, 0, 10) });
        return body;
    }

    private void Notice(string message, bool error = false)
    {
        status.Foreground = Ink(error ? "#A13924" : "#365E53");
        status.Text = message;
    }

    private void Filter()
    {
        var old = fields.SelectedItem as SharedProgress.Field;
        var matches = progress.Fields.Where(f => GameXml.Matches($"{f.Kind} {f.Skill ?? "yuanbao"}", search.Text)).ToArray();
        fields.ItemsSource = matches;
        fields.SelectedItem = matches.FirstOrDefault(f => f.Skill == old?.Skill) ?? matches.FirstOrDefault();
        if (fields.SelectedItem != null) fields.ScrollIntoView(fields.SelectedItem);
        SelectField();
    }

    private void SelectField()
    {
        stage.IsEnabled = amount.IsEnabled = mode.IsEnabled = fields.SelectedItem != null;
        if (fields.SelectedItem is not SharedProgress.Field item)
        {
            selected.Text = "找不到可編輯項目";
            explanation.Text = "請調整搜尋文字，或檢查武學表及共用進度是否有缺漏、重複鍵或無法辨識的資料。";
            amount.Clear();
            return;
        }
        int value = progress.Current(item);
        selected.Text = $"{item.Title}　{item.Value} → {value}";
        explanation.Text = item.Skill == null
            ? "金元寶由全部槽位共用。請輸入非負整數。各槽銀兩與購買紀錄不變。"
            : $"原文「{item.Skill}」　共用紀錄 {item.Record?.ToString() ?? "無"}，基礎解鎖至少 10 級。" +
                "不改個人等級、殘章或事件。實際上限另受遊戲設定影響。";
        amount.Text = mode.SelectedIndex == 0 ? value.ToString() : "";
    }

    private void Stage()
    {
        if (fields.SelectedItem is not SharedProgress.Field item) return;
        progress.Stage(item, amount.Text, mode.SelectedIndex);
        RefreshChanges();
    }

    private void RefreshChanges()
    {
        changes.ItemsSource = progress.Changes;
        changes.SelectedIndex = changes.Items.Count - 1;
        if (changes.SelectedItem != null) changes.ScrollIntoView(changes.SelectedItem);
        write.IsEnabled = clear.IsEnabled = progress.Dirty;
        undo.IsEnabled = changes.SelectedItem != null;
        restore.IsEnabled = !progress.Dirty;
        SelectField();
        Notice(progress.Dirty ? $"共用草稿 {changes.Items.Count} 項，尚未寫入。只有清單中的變更會寫回。" :
            "目前沒有共用變更。確認前請先核對原值、目標值及影響範圍。");
    }

    private void Refresh()
    {
        scope.Text = $"{Impact(progress, isolated)}。只寫入共用檔，各槽內容不變。 " + string.Join(" ", progress.Issues);
        Filter();
        RefreshChanges();
    }

    private void Reload()
    {
        changed |= progress.Changed;
        progress = new SharedProgress(module);
        Refresh();
    }

    private bool AllowDiscard() => !progress.Dirty || MessageBox.Show(this, "捨棄尚未寫回的共用草稿？",
        "共用進度", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    internal static bool Confirm(Window owner, SharedProgress progress, bool isolated, string verb,
        SharedProgress.Edit[] edits, string? backup = null)
    {
        var dialog = new Window { Title = verb, Owner = owner, Width = 720, Height = 490, MinWidth = 520, MinHeight = 350,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = owner.FontFamily, FontSize = owner.FontSize,
            Background = owner.Background, Foreground = owner.Foreground };
        var panel = new DockPanel { Margin = new Thickness(18) };
        var cancel = MakeButton("返回", false);
        cancel.Click += (_, _) => dialog.DialogResult = false;
        cancel.IsCancel = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(cancel);
        var accept = MakeButton("確認" + verb, true);
        accept.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(accept);
        DockAt(panel, Dock.Bottom, buttons);
        DockAt(panel, Dock.Top, Label($"確認{verb}　共 {edits.Length} 項", 20), Label(Timing(isolated), 14));
        panel.Children.Add(new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(10),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = $"{Impact(progress, isolated)}\n只替換 {progress.Source}\n" + (backup == null ? "" : $"還原來源 {backup}\n") +
                $"原檔備份至 {progress.BackupFolder}。如有新進度，工具會停止還原。\n\n" +
                string.Join("\n", edits.Select(e => e.ToString()))
        });
        dialog.Content = panel;
        return dialog.ShowDialog() == true;
    }

    private void Write()
    {
        if (progress.Dirty && Confirm(this, progress, isolated, "寫回共用進度", progress.Changes)) CommitDraft();
    }

    internal string? CommitDraft()
    {
        if (!progress.Dirty) return null;
        string? backup = progress.Save();
        ReloadAfterCommit(backup);
        return backup;
    }

    private void StartRestore()
    {
        if (!Directory.Exists(progress.BackupFolder)) throw new IOException("目前沒有共用備份。");
        var picker = new OpenFileDialog { Title = "選擇共用進度備份", Filter = "共用備份|*.xml",
            InitialDirectory = progress.BackupFolder };
        if (picker.ShowDialog(this) != true) return;
        var plan = progress.PreviewRestore(picker.FileName);
        if (Confirm(this, progress, isolated, "還原共用進度", plan.Changes, plan.Path)) RestoreBackup(plan);
    }

    internal string RestoreBackup(SharedProgress.RestorePlan plan)
    {
        string backup = progress.Restore(plan);
        ReloadAfterCommit(backup);
        return backup;
    }

    private void ReloadAfterCommit(string? backup)
    {
        changed = true;
        string result = backup == null ? "磁碟內容相同，略過寫入。" : $"已替換並核對共用進度。備份位於 {backup}。";
        try { Reload(); }
        catch (Exception e) when (GameXml.Expected(e))
        {
            throw new IOException($"{result}重新載入失敗，請核對後再操作。{e.Message}", e);
        }
        Notice(result + (isolated ? " 只影響隔離副本。" : " 請重啟遊戲核對。"));
    }
}
