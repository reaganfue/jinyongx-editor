using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace JinYongX;

internal sealed partial class Workshop : Window
{
    private readonly string scriptsDir;
    private readonly Dictionary<WorkshopDefinition, WorkshopTable> tables = [];
    private readonly TextBox trialResult = ReadOnlyText();
    private readonly Button tryItem = MakeButton("試放並核對", true);
    private readonly bool canApply;

    private WorkshopTable? table;
    private string? key;
    private List<FieldRow> fieldRows = [];
    private WorkshopDraft? cleanDraft;
    private bool fromBlank;
    private bool newSkillOnly;
    private bool updating;
    private bool scanning;
    private int referenceVersion;

    public Workshop(string scriptsDir, byte[]? snapshot = null, int actor = 0, string? slot = null, bool allowLab = false)
    {
        this.scriptsDir = Path.GetFullPath(scriptsDir);
        InitializeComponent();
        ConfirmDirect = text => MessageBox.Show(this, text, "確認寫回遊戲", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        canApply = allowLab;
        sourcePath.Text = this.scriptsDir;
        sourcePath.ToolTip = sourcePath.Text;
        modeLabel.Text = ModLab.FromScripts(scriptsDir) == null ? "來源資料　／　僅供取樣" : "隔離副本";
        openDesign.Click += (_, _) => Perform(OpenDesign);
        SetupSkillCreator();
        skyFist.Click += (_, _) => Perform(LoadSkyFist);
        manual.Click += (_, _) => Perform(CreateManual);
        fromType.Click += (_, _) => Perform(StartTemplate);
        revertDesign.Click += (_, _) => Perform(() =>
        {
            if (cleanDraft == null || !HasEdits() || !AllowDiscard()) return;
            SetSubject(cleanDraft.Key, cleanDraft);
            message.Text = "已回到上次儲存或開啟的設計。";
        });
        categoryFilter.SelectionChanged += (_, _) => RefreshResults();
        limitOnly.Checked += (_, _) => RefreshResults();
        limitOnly.Unchecked += (_, _) => RefreshResults();
        jumpApply.Click += (_, _) => details.SelectedItem = details.Items.Cast<TabItem>().Single(t => Equals(t.Header, "隔離套用"));
        SetupIcons();
        AddManagement();
        if (snapshot != null) AddTrial(snapshot, actor, slot);
        AddLab(allowLab);

        tableSelector.ItemsSource = WorkshopDefinition.All;
        tableSelector.DisplayMemberPath = nameof(WorkshopDefinition.Title);
        tableSelector.SelectionChanged += (_, _) => SelectTable();
        results.SelectionChanged += (_, _) => SelectResult();
        search.TextChanged += (_, _) => RefreshResults();
        custom.Checked += (_, _) => UpdateMode();
        custom.Unchecked += (_, _) => UpdateMode();
        newKey.TextChanged += (_, _) =>
        {
            if (!updating) message.Text = "";
            if (newSkillOnly) ShowCreationTitle();
            InvalidatePreview();
            InvalidateReferences();
        };

        showPreview.Click += (_, _) => Perform(ShowPreview);
        save.Click += (_, _) => Perform(SaveDesign);
        export.Click += (_, _) => Perform(ExportTest);
        scanSelected.Click += async (_, _) => await ScanReferences(key);
        scanCustom.Click += async (_, _) => await ScanReferences(newKey.Text);
        PreviewKeyDown += WorkshopShortcut;
        Closing += (_, args) => args.Cancel = applying || (Result == null && DirectResult == null && (!AllowDiscard() || !AllowDiscardBatch()));
        tableSelector.SelectedIndex = 0;
    }

    private TabItem? trialTab;

    private void AddTrial(byte[] snapshot, int actor, string? slot)
    {
        var role = Rules.Role(new SaveDraft(snapshot).Root, actor);
        var panel = new DockPanel { Background = Brushes.White, Margin = new Thickness(10) };
        DockTop(panel, new TextBlock
        {
            Text = $"目前草稿副本　{slot}　｜　{Rules.Identity(role)}",
            FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        DockTop(panel, new TextBlock
        {
            Text = "勾選「複製為新品」並取名。消耗品會模擬減少一件，兵器、防具、飾品會試穿再卸下。只測試記憶體中的副本。",
            Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap
        });
        var amount = new TextBox { Text = "1", Width = 85, Margin = new Thickness(8, 0, 6, 0),
            VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(amount, "試放數量");
        AutomationProperties.SetName(trialResult, "試放結果");
        var controls = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        controls.Children.Add(new TextBlock { Text = "試放數量", VerticalAlignment = VerticalAlignment.Center });
        controls.Children.Add(amount);
        controls.Children.Add(tryItem);
        DockTop(panel, controls);
        panel.Children.Add(trialResult);
        trialTab = new TabItem { Header = "新品試放", Content = panel };
        details.Items.Add(trialTab);
        amount.TextChanged += (_, _) => trialResult.Clear();
        tryItem.Click += (_, _) => Perform(() =>
        {
            trialResult.Clear();
            message.Text = "";
            trialResult.Text = table!.Trial(Draft(), snapshot, actor, Rules.Number(amount.Text, 1));
        });
    }

    private void SelectTable()
    {
        if (updating || tableSelector.SelectedItem is not WorkshopDefinition definition) return;
        if (!AllowDiscard())
        {
            UpdateControls(() => tableSelector.SelectedItem = table?.Definition);
            return;
        }

        table = null;
        SetSubject(null);
        message.Text = "";
        Perform(() => table = GetTable(definition));
        ResetFilters();
        RefreshResults();
        if (results.Items.Count > 0) results.SelectedIndex = 0;
    }

    private WorkshopTable GetTable(WorkshopDefinition definition)
    {
        if (!tables.TryGetValue(definition, out WorkshopTable? loaded))
            tables.Add(definition, loaded = new WorkshopTable(scriptsDir, definition));
        return loaded;
    }

    private void RefreshResults()
    {
        if (updating) return;
        UpdateControls(() =>
        {
            string[] keys = FilteredKeys();
            results.ItemsSource = keys;
            results.SelectedItem = newSkillOnly ? null : key;
            sourceCount.Text = keys.Length == 0 ? "找不到符合的範本，請調整篩選。" : $"{keys.Length} 筆　／　共 {entries.Count} 筆";
            if (!newSkillOnly && key != null && results.SelectedIndex < 0) sourceCount.Text += "\n仍在編輯原先選取的範本。";
        });
    }

    private void SelectResult()
    {
        if (updating || results.SelectedItem is not string selection || selection == key && !newSkillOnly) return;
        if (!AllowDiscard())
        {
            UpdateControls(() => results.SelectedItem = newSkillOnly ? null : key);
            return;
        }
        message.Text = "";
        SetSubject(null);
        Perform(() => SetSubject(selection));
    }

    private void SetSubject(string? selection, WorkshopDraft? draft = null)
    {
        UpdateControls(() =>
        {
            // Resolve editable fields before replacing the current selection.
            if (draft?.FromBlank == true)
                draft = draft with { Effects = draft.Effects ?? [], Skills = draft.Skills ?? [] };
            List<FieldRow> rows = table is not null && selection is not null
                ? table.Fields(selection, draft?.FromBlank == true, draft?.Creator).Where(f => table.Definition != WorkshopDefinition.Items || f.Node < 0).Select(field => new FieldRow(field, draft?.Values.GetValueOrDefault(field.Id))).ToList()
                : [];
            string? impact = null;
            string[] users = [];
            string? xml = null;
            if (table is not null && selection is not null)
            {
                if (draft?.NewSkillOnly == true)
                    impact = "新增的武學與秘籍定義由各槽共用，原有武功及使用者不變。製書只在選定的進度加入一冊，角色需自行研習。";
                else users = table.KnownUsers(selection, out impact);
                xml = table.SourceXml(selection, draft?.Creator);
            }

            fromBlank = draft?.FromBlank == true;
            newSkillOnly = draft?.NewSkillOnly == true;
            creationMoves = draft?.Creator;
            bookName.Text = draft?.Manual?.Name ?? "";
            bookLimit.Text = draft?.Manual?.Limit ?? "10";
            key = selection;
            fieldRows = rows;
            message.Text = "";
            subject.Text = key != null ? GameXml.Traditional(key) : "選擇道具或招式";
            subject.ToolTip = key;
            bool item = table?.Definition == WorkshopDefinition.Items;
            custom.IsEnabled = key is not null && !fromBlank && !newSkillOnly;
            custom.Content = item ? "複製為新品" : "複製為新武功";
            newKeyLabel.Text = item ? "新品名稱" : "武功名稱";
            AutomationProperties.SetName(newKey, item ? "新品名稱鍵" : "新武功名稱鍵");
            newKey.ToolTip = "請輸入遊戲查找這筆定義時使用的獨立名稱";
            custom.IsChecked = draft?.NewKey is not null;
            newKey.Text = draft?.NewKey ?? "";
            scope.Text = impact ?? "";
            references.Text = impact + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, users);
            sourceXml.Text = xml ?? "";
            details.SelectedIndex = 0;
            showPreview.IsEnabled = save.IsEnabled = export.IsEnabled = revertDesign.IsEnabled = key is not null;
            UpdateMode();
            BuildFields(draft);
            BuildMoves();
            BuildRanges();
            LoadBonuses(draft);
            LoadEffects(draft);
            LoadAttachedSkills(draft);
            cleanDraft = key is null ? null : Draft();
            RefreshDirectActions();
            RefreshBookSummary();
        });
    }

    internal WorkshopDraft Draft()
    {
        bool copy = custom.IsChecked == true;
        var values = fieldRows.Where(row => !removed.Contains(row.Node) && (row.Value != row.Original || copy && row.Id == "drop"))
            .ToDictionary(row => row.Id, row => row.Value);
        return new WorkshopDraft(1, table!.Definition.File, table.SourceSha256, key!,
            copy ? newKey.Text : null, values, fromBlank ? effects.ToList() : EffectChanges(),
            !fromBlank && itemSkills.SequenceEqual(originalSkills) ? null : itemSkills.ToList(),
            bonuses.Count == 0 ? null : bonuses.ToList(), removed.Count == 0 ? null : removed.Order().ToArray(), fromBlank, newSkillOnly, creationMoves,
            copy && table.Definition.SkillKind != null && (bookName.Text.Length > 0 || bookLimit.Text != "10")
                ? new ManualOptions(bookName.Text, bookLimit.Text) : null);
    }

    internal bool HasEdits()
    {
        if (key is null || cleanDraft is null) return false;
        WorkshopDraft current = Draft();
        return current.FromBlank != cleanDraft.FromBlank || current.Manual != cleanDraft.Manual ||
            !(current.Creator ?? []).SequenceEqual(cleanDraft.Creator ?? []) || current.NewKey != cleanDraft.NewKey ||
            !(current.Bonuses ?? []).SequenceEqual(cleanDraft.Bonuses ?? []) ||
            !(current.RemovedTriggers ?? []).SequenceEqual(cleanDraft.RemovedTriggers ?? []) ||
            !(current.Effects ?? originals).SequenceEqual(cleanDraft.Effects ?? originals) ||
            !(current.Skills ?? originalSkills).SequenceEqual(cleanDraft.Skills ?? originalSkills) ||
            current.Values.Count != cleanDraft.Values.Count ||
            current.Values.Any(change => cleanDraft.Values.GetValueOrDefault(change.Key) != change.Value);
    }

    private bool AllowDiscard()
    {
        if (!HasEdits()) return true;
        return MessageBox.Show(this, "目前有未儲存的變更。要捨棄這些變更並繼續嗎？", Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void UpdateMode()
    {
        bool copy = custom.IsChecked == true;
        bool item = key != null && table?.Definition == WorkshopDefinition.Items;
        tryItem.IsEnabled = copy && item;
        newKey.IsEnabled = copy;
        newKey.Visibility = newKeyLabel.Visibility = copy ? Visibility.Visible : Visibility.Collapsed;
        bool skill = key != null && table?.Definition.SkillKind != null;
        movesTab.Visibility = creationMoves != null && table?.Definition != WorkshopDefinition.Specials ? Visibility.Visible : Visibility.Collapsed;
        bookTab.Visibility = skill && copy ? Visibility.Visible : Visibility.Collapsed;
        custom.Visibility = newSkillOnly ? Visibility.Collapsed : Visibility.Visible;
        manual.Visibility = skill && !copy ? Visibility.Visible : Visibility.Collapsed;
        manual.Content = table?.Definition == WorkshopDefinition.Specials ? "製成技能書" : "製成秘籍";
        bonusTab.Visibility = skill && table?.Definition != WorkshopDefinition.Specials ? Visibility.Visible : Visibility.Collapsed;
        copyPanel.Visibility = item || skill ? Visibility.Visible : Visibility.Collapsed;
        if (itemManagement != null) itemManagement.Visibility = item && !copy ? Visibility.Visible : Visibility.Collapsed;
        effectsTab.Visibility = attachedTab.Visibility = iconsTab.Visibility =
            item ? Visibility.Visible : Visibility.Collapsed;
        if (trialTab != null) trialTab.Visibility = item ? Visibility.Visible : Visibility.Collapsed;
        if (!updating && item) SetDropMode(copy);
        if (key == null) glyph.Text = "選";
        if (skill)
        {
            scope.Text = copy ? "保留原招式。套用後可教給選定的隊員，再從這門武功製成秘籍。"
                : "修改原招式會影響各槽所有使用者。製作秘籍前請先套用武學變更。";
            if (table?.Definition == WorkshopDefinition.Specials)
                scope.Text += " 專屬腳本可能綁定原名，請實測。";
        }
        if (item)
        {
            scope.Text = copy
                ? "給新品一個獨立名稱。原品會保留，隨機掉落預設關閉。"
                : "修改同款會影響各槽。若要與原品並存，請勾選「複製為新品」。";
        }
        UpdateDirectMode(item, copy);
        InvalidateReferences();
        InvalidatePreview();
    }

    private void InvalidateReferences()
    {
        referenceVersion++;
        UpdateScanActions();
        if (table?.Definition == WorkshopDefinition.Items)
            references.Text = $"{scope.Text}\n\n掃描目前磁碟上的 SSWS 存檔與 EditorBackups。查詢使用完整原文鍵。";
    }

    private void UpdateScanActions()
    {
        bool items = table?.Definition == WorkshopDefinition.Items;
        scanActions.Visibility = items ? Visibility.Visible : Visibility.Collapsed;
        scanSelected.IsEnabled = items && key is not null && !scanning;
        scanCustom.Visibility = custom.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        scanCustom.IsEnabled = scanSelected.IsEnabled && !string.IsNullOrWhiteSpace(newKey.Text);
    }

    private async Task ScanReferences(string? requestedKey)
    {
        if (scanning || string.IsNullOrWhiteSpace(requestedKey)) return;
        int version = referenceVersion;
        scanning = true;
        UpdateScanActions();
        references.Text = $"正在掃描「{requestedKey}」的存檔引用…";
        try
        {
            string module = Path.GetDirectoryName(scriptsDir)!;
            var report = await Task.Run(() => ItemReferences.Scan(module, requestedKey));
            string dependencies = installed != null && requestedKey == key
                ? await Task.Run(() => DescribeItemUses(installed.ItemUses(requestedKey))) : "";
            if (version == referenceVersion)
            {
                references.Text = dependencies + RenderReferences(report);
                references.ScrollToHome();
            }
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            if (version == referenceVersion)
                references.Text = $"掃描未完成。{error.Message} 請保留道具定義並核對來源。";
        }
        finally
        {
            scanning = false;
            UpdateScanActions();
        }
    }

    private static string RenderReferences(ItemReferenceReport report)
    {
        var result = new StringBuilder();
        result.AppendLine($"道具名稱鍵　{report.Key}");
        result.AppendLine($"已讀取目前進度 {report.Files.Count(file => file.Read && !file.IsBackup)} 份、舊備份 {report.Files.Count(file => file.Read && file.IsBackup)} 份。");
        result.AppendLine("唯讀掃描磁碟上的背包、儲物箱及人物穿戴，未含尚未寫回的草稿。其他位置只比對完整欄位值，未確認格式仍可能有引用。");
        result.AppendLine("有引用或讀取缺口時，請先保留定義。舊備份若引用此道具，請一併保留相符的設計包。即使未找到相符記錄，也需在遊戲內查驗再決定是否停用。");
        foreach (string issue in report.Issues)
            result.AppendLine($"掃描缺口　{issue}");

        foreach (var file in report.Files)
        {
            result.AppendLine().AppendLine($"{(file.IsBackup ? "舊備份" : "目前進度")}　{file.Path}");
            if (file.Read && file.Matches.Count == 0)
                result.AppendLine("　已讀取，未找到相符記錄。");
            foreach (string issue in file.Issues)
                result.AppendLine($"　{(file.Read ? "掃描缺口" : "讀取失敗")}　{issue}");
            foreach (var match in file.Matches)
            {
                string count = match.Count is int amount ? $" × {amount}" : "　數量不明";
                string holder = match.OwnerKey is null ? "" : $"（原文鍵 {match.OwnerKey}）";
                string label = match.Kind switch
                {
                    ItemReferenceKind.Bag => $"背包{count}",
                    ItemReferenceKind.Chest => $"儲物箱{count}",
                    ItemReferenceKind.Equipment => $"穿戴・{GameXml.Traditional(match.Owner ?? "")}{holder}{count}",
                    _ => "疑似引用・用途待確認"
                };
                result.AppendLine($"　{label}　{match.Location}");
            }
        }
        return result.ToString();
    }

    private void ShowPreview()
    {
        WorkshopDraft draft = Draft();
        var changes = table!.Preview(draft);
        string summary = changes.Count == 0
            ? "目前沒有變更。"
            : string.Join(Environment.NewLine, changes.Select(change => $"{change.Label}　{change.Before} → {change.After}"));
        preview.Text = $"{draft.NewKey ?? draft.Key}{Environment.NewLine}{scope.Text}{Environment.NewLine}{Environment.NewLine}" +
            summary + "\n\n" + string.Join("\n", table.ItemTemplateWarnings(draft)) +
            "\n預計寫入的 XML\n" + table.PreviewXml(draft);
        details.SelectedItem = diffTab;
        message.Text = "";
    }

    private void SaveDesign()
    {
        WorkshopDraft draft = Draft();
        var dialog = new SaveFileDialog
        {
            Title = "儲存設計稿", Filter = "工作室設計稿 (*.jxdraft.json)|*.jxdraft.json", DefaultExt = ".jxdraft.json"
        };
        if (dialog.ShowDialog(this) != true) return;
        table!.SaveDraft(dialog.FileName, draft);
        cleanDraft = draft;
        message.Text = $"設計稿已儲存至 {dialog.FileName}";
    }

    private void OpenDesign()
    {
        var dialog = new OpenFileDialog { Title = "開啟設計稿", Filter = "工作室設計稿 (*.jxdraft.json)|*.jxdraft.json" };
        if (dialog.ShowDialog(this) != true) return;
        WorkshopDraft draft = WorkshopTable.ReadDraft(dialog.FileName);
        var definition = WorkshopDefinition.All.SingleOrDefault(definition => definition.File == draft.File)
            ?? throw new InvalidDataException("設計稿使用無法辨認的資料表。");
        WorkshopTable loaded = GetTable(definition);
        loaded.Preview(draft);
        if (!AllowDiscard()) return;
        table = loaded;
        UpdateControls(() =>
        {
            tableSelector.SelectedItem = loaded.Definition;
            search.Clear();
        });
        ResetFilters();
        SetSubject(draft.Key, draft);
        RefreshResults();
        message.Text = $"已開啟 {Path.GetFileName(dialog.FileName)}";
    }

    private void ExportTest()
    {
        ShowPreview();
        WorkshopDraft draft = Draft();
        if (table!.Preview(draft).Count == 0)
        {
            message.Text = "目前沒有可匯出的變更。";
            return;
        }
        var dialog = new OpenFolderDialog { Title = "選擇放置新測試目錄的位置" };
        if (dialog.ShowDialog(this) != true) return;
        string destination = table!.Export(draft, dialog.FolderName);
        cleanDraft = draft;
        message.Text = $"已匯出並重讀測試表。遊戲效果待實測。\n{destination}";
    }

    private void UpdateControls(Action action)
    {
        bool wasUpdating = updating;
        updating = true;
        try { action(); }
        finally { updating = wasUpdating; }
    }

    private void InvalidatePreview()
    {
        if (!updating) RefreshDirectActions();
        RefreshBookSummary();
        trialResult.Clear();
        preview.Text = "請按「檢查差異」更新預覽。";
    }

    private void Perform(Action action)
    {
        try { action(); }
        catch (Exception error) when (GameXml.Expected(error) || error is JsonException)
        {
            message.Text = error.Message;
        }
    }

    private static void DockTop(DockPanel panel, UIElement item)
    {
        DockPanel.SetDock(item, Dock.Top);
        panel.Children.Add(item);
    }

    private static SolidColorBrush Brush(string value) => new((Color)ColorConverter.ConvertFromString(value));

    private static Button MakeButton(string label, bool primary = false) => new()
    {
        Content = label, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(6, 0, 0, 0),
        Foreground = primary ? Brushes.White : Brush("#15584D"),
        Background = primary ? Brush("#15584D") : Brush("#F1F6EE"), BorderBrush = Brush("#BACCC0")
    };

    private static TextBox ReadOnlyText() => new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10), BorderThickness = new Thickness(0), Background = Brushes.White
    };

    private sealed class FieldRow(WorkshopField field, string? value)
    {
        public int Node => field.Node;
        public string Attribute => field.Attribute;
        public string Id => field.Id;
        public string? Effect => field.Effect;
        public bool Condition => field.Condition;
        public string Rule => field.Rule;
        public string Label => field.Label;
        public string Original => field.Original;
        public string Initial { get; } = value ?? field.Original;
        public string Hint => field.Hint;
        public string Value { get; set; } = value ?? field.Original;
    }
}
