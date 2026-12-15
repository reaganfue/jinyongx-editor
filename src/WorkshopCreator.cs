using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

internal sealed partial class Workshop
{
    private MoveSource[]? creationMoves;

    private void SetupSkillCreator()
    {
        skillStyle.ItemsSource = SkillStyle.All;
        skillStyle.SelectedIndex = 0;
        createSkill.Click += (_, _) => Perform(() =>
        {
            Rules.Check(staged.Count == 0, "請先整批儲存或移出暫存道具。");
            if (skillStyle.SelectedItem is not SkillStyle style) return;
            var selected = GetTable(style.Definition);
            var design = selected.CreateSkill(style);
            if (!AllowDiscard()) return;
            table = selected;
            UpdateControls(() => tableSelector.SelectedItem = style.Definition);
            ResetFilters();
            SetSubject(design.Key, design);
            RefreshResults();
            newKey.Focus();
            message.Text = $"已開啟{style.Label}草稿。填寫武功名稱後，可在各分頁設定招式與秘籍。";
        });
        bookName.TextChanged += (_, _) => { if (!updating) InvalidatePreview(); };
        bookLimit.TextChanged += (_, _) => { if (!updating) InvalidatePreview(); };
        giveManual.Click += (_, _) => Perform(CommitManual);
    }

    private void ShowCreationTitle()
    {
        var style = SkillStyle.All.FirstOrDefault(s => s.Basis == key && s.Definition == table?.Definition);
        string type = style?.Label ?? "外功";
        subject.Text = $"{(newKey.Text.Length == 0 ? "未命名武功" : newKey.Text)}　·　{type}";
        glyph.Text = type.Split(" · ")[^1][..1];
    }

    private string ManualName => bookName.Text.Length > 0 ? bookName.Text :
        newKey.Text + (table?.Definition == Specials ? "圖譜" : "秘籍");

    private void RefreshBookSummary()
    {
        bool show = bookTab.Visibility == Visibility.Visible;
        giveManual.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        directSave.Content = show ? "只存武功" : "直接儲存";
        if (!show) return;
        string? reason = directBlock ?? (installed == null || directSlot == null ? "請從 SSWS 的實際存檔開啟工作室。" :
            staged.Count > 0 ? "請先處理暫存道具。" : null);
        giveManual.IsEnabled = reason == null;
        giveManual.ToolTip = reason ?? "同時新增武功、教學書並在目前槽位取得一冊。";
        bool special = table?.Definition == Specials;
        limitPanel.Visibility = special ? Visibility.Collapsed : Visibility.Visible;
        bookHint.Text = reason ?? "書名預設跟隨武功名稱，可自行改名。";
        string destination = directSlot == null ? "尚未綁定槽位" : "SSWS · " + Path.GetFileName(directSlot.Source);
        string level = special ? "" : $"　教學上限 {bookLimit.Text} 級";
        bool unnamed = string.IsNullOrWhiteSpace(newKey.Text);
        bookSummary.Text = unnamed ? $"請先填寫武功名稱。確認後將在 {destination} 背包加入一冊。"
            : $"《{ManualName}》 × 1　→　{destination} 背包\n傳授{table?.Definition.Title}「{newKey.Text}」{level}";
        if (reason == null)
            scope.Text = unnamed ? "請先填寫武功名稱，調整各分頁後按右下角「製成秘籍並入袋」。"
                : $"製書會把《{ManualName}》加入 {destination}。只存武功可保留背包原樣。";
    }

    private void CommitManual()
    {
        if (applying || DirectResult != null) return;
        if (directBlock != null || bookTab.Visibility != Visibility.Visible ||
            directSlot == null || installed == null || directCatalog == null || table?.Definition.SkillKind == null || staged.Count != 0)
            throw new InvalidOperationException(directBlock ?? "請從 SSWS 選取進度，並先處理暫存道具。");
        var draft = Draft();
        Rules.Check(draft.NewKey != null, "請先建立一門新武功。");
        var name = ManualName;
        int limit = table.Definition == Specials ? 0 : Rules.Number(bookLimit.Text, 1);
        HeroLimitStore.RequireGameClosed(installed.Module);
        directCatalog.VerifySources();
        SaveStore.VerifyFile(directSlot.Source, directSlot.Original, "開啟工作室時的槽位");
        var previewSkill = XElement.Parse(table.PreviewXml(draft));
        Rules.Check(!string.IsNullOrWhiteSpace(name) && name == name.Trim() &&
            !name.Any(char.IsControl) && name.IndexOfAny([',', '|', '#']) < 0, "請填寫有效的秘籍名稱。");
        Rules.Check(!directCatalog.Items.Keys.Any(k => GameXml.Traditional(k).Equals(GameXml.Traditional(name),
            StringComparison.OrdinalIgnoreCase)), "書名重複，請到「秘籍設定」另取名稱。");
        string prompt = $"新增{table.Definition.Title}「{draft.NewKey}」　分級效果 {previewSkill.Elements("trigger").Count()} 項" +
            $"　專屬絕技 {previewSkill.Elements("unique").Count()} 招\n{bookSummary.Text}\n\n" +
            $"武功與書籍定義由 SSWS 各槽共用。只在下列存檔新增一冊，不自動學習。\n{directSlot.Source}\n" +
            $"\n確認後備份並寫入 {draft.File}、items.xml 和此槽。重啟遊戲後讀取該槽。是否繼續？";
        if (!ConfirmDirect(prompt)) { message.Text = "已取消製書，草稿保留。"; return; }
        directCatalog.VerifySources();
        var saved = ManualStore.Commit(installed, directSlot, draft, name, limit);
        DirectResult = new(directSlot.Source, name, saved.ItemBackup, SkillBackup: saved.SkillBackup);
        Close();
    }

    private void BuildMoves()
    {
        moveBody.Children.Clear();
        if (creationMoves == null || table == null || table.Definition == Specials) return;
        var options = table.Entries.SelectMany(row => row.Elements("unique").Select((node, i) => new
        {
            Move = new MoveSource(row.Attr("name"), i),
            Title = GameXml.Traditional(row.Attr("name") + " · " + node.Attr("name").Split('.').Last())
        })).ToArray();
        var picker = Named(new ComboBox { ItemsSource = options, DisplayMemberPath = "Title", Width = 275,
            SelectedIndex = Math.Max(0, Array.FindIndex(options, e => e.Move.Key == key)) }, "絕技素材");
        var add = MakeButton("新增絕技", true);
        add.IsEnabled = options.Length > 0;
        var header = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        header.Children.Add(picker);
        header.Children.Add(add);
        moveBody.Children.Add(header);
        moveBody.Children.Add(Caption("選擇動畫、音效和圖示素材，再命名並設定數值。每招的距離與形狀可到「攻擊距離與範圍」調整。"));
        add.Click += (_, _) => Perform(() =>
        {
            if (picker.SelectedIndex < 0) return;
            ChangeMoves(options[picker.SelectedIndex].Move);
            moveScroll.ScrollToEnd();
        });
        int start = XElement.Parse(sourceXml.Text).Elements("trigger").Count();
        for (int i = 0; i < creationMoves.Length; i++)
        {
            int ordinal = i;
            int node = start + i;
            string id = $"絕技 {i + 1}";
            var card = new StackPanel();
            var title = new DockPanel();
            var remove = Named(MakeButton("移除絕技"), id + " 移除");
            remove.Click += (_, _) => Perform(() => ChangeMoves(null, ordinal));
            DockPanel.SetDock(remove, Dock.Right);
            title.Children.Add(remove);
            title.Children.Add(Caption($"{id}　·　取材自{GameXml.Traditional(creationMoves[i].Key)}", true));
            card.Children.Add(title);
            var line = new WrapPanel();
            card.Children.Add(line);
            foreach (string attr in new[] { "name", "requirelv", "poweradd", "costball", "cd", "hard", "info", "buff" })
            {
                var field = fieldRows.Find(r => r.Id == $"{node}/{attr}");
                if (field == null) continue;
                string label = field.Label.Split(" · ")[^1];
                var box = Named(new TextBox { Text = field.Value }, id + " " + label);
                box.TextChanged += (_, _) =>
                {
                    field.Value = box.Text;
                    if (attr == "name") BuildRanges();
                    InvalidatePreview();
                };
                var block = new StackPanel { Margin = new Thickness(0, 3, 8, 4) };
                block.Children.Add(Caption(label));
                block.Children.Add(attr == "buff" ? MoveEffectsEditor(box, id) : box);
                if (attr is "info" or "buff") card.Children.Add(block);
                else
                {
                    block.Width = attr == "name" ? 156 : 85;
                    line.Children.Add(block);
                }
            }
            moveBody.Children.Add(new Border { Background = Brush("#F3F8F5"), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12), Margin = new Thickness(0, 4, 7, 8), Child = card });
        }
    }

    private void ChangeMoves(MoveSource? add, int remove = -1)
    {
        var draft = Draft();
        var moves = draft.Creator!.ToList();
        if (add != null) moves.Add(add);
        else
        {
            moves.RemoveAt(remove);
            int deleted = XElement.Parse(sourceXml.Text).Elements("trigger").Count() + remove;
            var values = new Dictionary<string, string>();
            foreach (var (id, value) in draft.Values)
            {
                int slash = id.IndexOf('/');
                if (slash < 0) { values.Add(id, value); continue; }
                int node = int.Parse(id[..slash], System.Globalization.CultureInfo.InvariantCulture);
                if (node != deleted) values.Add(node > deleted ? (node - 1) + id[slash..] : id, value);
            }
            draft = draft with { Values = values };
        }
        var clean = cleanDraft;
        SetSubject(draft.Key, draft with { Creator = moves.ToArray() });
        cleanDraft = clean;
        details.SelectedItem = movesTab;
    }
}
