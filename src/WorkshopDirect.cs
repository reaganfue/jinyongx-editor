using System.IO;
using System.Windows;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal sealed partial class Workshop
{
    internal sealed record DirectSaveResult(string Source, string? Name, string Backup, string? Action = null,
        string? DefinitionKey = null, string? SkillKind = null, string? SkillBackup = null);
    internal DirectSaveResult? DirectResult { get; private set; }
    internal Func<string, bool> ConfirmDirect { get; set; }
    private SaveStore? directSlot;
    private ModLab? installed;
    private Catalog? directCatalog;
    private string? originalType;
    internal void RefreshDirectCatalog()
    {
        if (installed != null) directCatalog = new Catalog(scriptsDir, Path.Combine(installed.Module, "moddata.xml"));
    }
    private string? directBlock;
    private string? restoreFolder;

    // 只使用主視窗開啟的實際槽位。即使其他安裝有同名槽，也不另行猜測。
    internal void BindDirect(SaveStore slot, Catalog loaded, string? root, bool isolated, bool dirty)
    {
        if (isolated) return;
        directSlot = slot;
        directCatalog = loaded;
        string? exe = root == null ? null : Path.Combine(root, GameLab.ExecutableName);
        directBlock = dirty ? "請先寫回或取消主畫面草稿，避免將其他修改一起存入遊戲。"
            : slot.WriteBlock ?? (exe == null || !File.Exists(exe)
                ? "請從主畫面開啟含遊戲主程式的 SSWS V19 安裝並選擇槽位。" : null);
        if (directBlock == null)
        {
            try
            {
                SaveStore.RejectLinks(exe!);
                var target = ModLab.OpenInstalled(slot);
                Check(string.Equals(target.Scripts, scriptsDir, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(loaded.Scripts, scriptsDir, StringComparison.OrdinalIgnoreCase),
                    "工作室與選定的進度來自不同安裝，請重新開啟。");
                restoreFolder = DirectItemStore.Backups(slot).FirstOrDefault();
                installed = target;
                EnableInstalledIcons(target);
                EnableInstalledManagement(target);
            }
            catch (Exception error) when (GameXml.Expected(error)) { directBlock = error.Message; }
        }
        modeLabel.Text = directBlock == null ? $"遊戲進度　／　{Path.GetFileName(slot.Source)}" : "來源資料　／　僅供取樣";
        modeLabel.ToolTip = slot.Source;
        addToBag.Checked += (_, _) => RefreshDirectActions();
        addToBag.Unchecked += (_, _) => RefreshDirectActions();
        void SaveCurrent(object sender, RoutedEventArgs args) => Perform(() => SaveToGame(slot, directCatalog!, exe!, false));
        directSave.Click += SaveCurrent;
        saveItem.Click += SaveCurrent;
        directRestore.Click += (_, _) => Perform(() => SaveToGame(slot, directCatalog!, exe!, true));
        UpdateMode();
    }

    private void UpdateDirectMode(bool item, bool copy)
    {
        if (directSlot == null) return;
        originalType = item ? table!.Entries.First(e => e.Attr("name") == key).Attr("type") : null;
        directHint.Visibility = directBlock == null ? Visibility.Visible : Visibility.Collapsed;
        directHint.Text = !item && copy
            ? "按「製成秘籍並入袋」可同時新增武功與書籍。右上角「只存武功」會保留背包原樣。"
            : "按右上角「直接儲存」可寫回原遊戲。下方操作只用於建立獨立測試副本。";
        directSave.Visibility = key != null ? Visibility.Visible : Visibility.Collapsed;
        saveItem.Visibility = item ? Visibility.Visible : Visibility.Collapsed;
        directRestore.Visibility = item && restoreFolder != null && !copy ? Visibility.Visible : Visibility.Collapsed;
        addToBag.Visibility = item && copy && directBlock == null ? Visibility.Visible : Visibility.Collapsed;
        if (directBlock != null) directSave.ToolTip = directBlock;
        stage.Visibility = item ? Visibility.Visible : Visibility.Collapsed;
        if (managementItems != null) managementItems.IsEnabled = item && !copy && directBlock == null;
        RefreshDirectActions();
    }

    private void RefreshDirectActions()
    {
        if (directSlot == null) return;
        if (directBlock != null || installed == null || key == null || table == null)
        {
            directSave.IsEnabled = saveItem.IsEnabled = false;
            saveItem.Content = "儲存道具修改";
            saveItem.ToolTip = directBlock;
            if (directBlock != null && key != null) scope.Text = directBlock;
            return;
        }
        var draft = Draft();
        bool copy = draft.NewKey != null;
        bool item = table.Definition == WorkshopDefinition.Items;
        string? type = fieldRows.FirstOrDefault(f => f.Id == "type")?.Value;
        addToBag.IsEnabled = item && copy && type != null && type == originalType &&
            Catalog.MayAdd(new XElement("item", new XAttribute("type", type)));
        if (item && copy && !addToBag.IsEnabled) addToBag.IsChecked = false;
        directSave.IsEnabled = copy || draft.Values.Count != 0 || draft.Effects != null ||
            draft.Skills != null || draft.Bonuses != null || draft.RemovedTriggers != null;
        stage.IsEnabled = item && directSave.IsEnabled;
        saveItem.IsEnabled = stage.IsEnabled || staged.Count > 0;
        if (staged.Count != 0)
        {
            directSave.IsEnabled = true;
            scope.Text = $"已暫存 {staged.Count} 件。新變更請按「加入整批」，到「管理與還原」可檢視清單。整批不加入背包。";
            saveItem.Content = $"整批儲存 ({staged.Count})";
            saveItem.ToolTip = directSave.ToolTip = scope.Text;
            return;
        }
        bool give = addToBag.IsEnabled && addToBag.IsChecked == true;
        saveItem.Content = give ? "建立新品並入袋" : copy ? "建立新品" : "儲存道具修改";
        string target = item ? "道具" : table.Definition.Title;
        scope.Text = give ? $"備份後新增共用定義，並在 {Path.GetFileName(directSlot.Source)} 的背包加入一件。原品保留。"
            : copy ? $"新增各槽共用的{target}定義，保留原品。{(item ? addToBag.IsEnabled ? "背包不變。" : "此類別或換型僅儲存定義。" : "儲存後可到武學頁學習。")}"
            : item ? "直接改數值後按「儲存道具修改」，各槽同款都會更新。要保留原品，可勾「複製為新品」再命名。"
            : $"修改各槽共用的{target}，包含已持有或使用的角色。存檔不變。還原請到「管理與還原」。";
        saveItem.ToolTip = directSave.ToolTip = $"{scope.Text}\n{Path.Combine(scriptsDir, draft.File)}";
    }

    private void SaveToGame(SaveStore slot, Catalog loaded, string exe, bool restore)
    {
        if (applying || DirectResult != null) return;
        if (directBlock != null) throw new InvalidOperationException(directBlock);
        if (staged.Count != 0) { if (!restore) SaveBatch(); return; }
        SaveStore.RejectLinks(exe);
        HeroLimitStore.RequireGameClosed(Path.GetDirectoryName(scriptsDir));
        loaded.VerifySources();
        SaveStore.VerifyFile(slot.Source, slot.Original, "開啟工作室時的槽位");
        var tableFile = Path.Combine(scriptsDir, WorkshopDefinition.Items.File);
        string paths = $"目前槽位　{slot.Source}\n共用道具表　{tableFile}";
        if (restore)
        {
            Check(!HasEdits(), "請先儲存設計稿或撤回編輯，再還原直接儲存。");
            var folder = restoreFolder ?? throw new InvalidOperationException("此槽沒有直接儲存備份。");
            string summary = DirectItemStore.PreviewRestore(slot, folder);
            if (!ConfirmDirect($"{summary}\n\n{paths}\n備份來源　{folder}\n\n要繼續還原嗎？"))
            {
                message.Text = "已取消還原，遊戲檔案未變動。";
                return;
            }
            loaded.VerifySources();
            SaveStore.RejectLinks(exe);
            DirectResult = new(slot.Source, null, DirectItemStore.Restore(slot, folder));
        }
        else
        {
            var design = Draft();
            if (table == null || installed == null) throw new InvalidOperationException("請先選取定義。");
            var changes = table.Preview(design);
            Check(changes.Count != 0, "目前沒有可儲存的變更。");
            if (table.Definition != WorkshopDefinition.Items || design.NewKey is not string name ||
                !addToBag.IsEnabled || addToBag.IsChecked != true)
            {
                string target = design.NewKey ?? design.Key;
                string action = design.NewKey == null ? "修改" : "新增";
                string diff = string.Join("\n", changes.Take(6).Select(c => $"{c.Label}　{Short(c.Before)} → {Short(c.After)}"));
                if (changes.Count > 6) diff += $"\n另有 {changes.Count - 6} 項，請按「檢查差異」查看。";
                string warnings = string.Join("\n", table.ItemTemplateWarnings(design));
                string operation = $"{action}{table.Definition.Title}「{target}」";
                if (!ConfirmDefinition(operation, design.File, diff + "\n" + warnings)) return;
                loaded.VerifySources();
                string backup = installed.Apply(design);
                DirectResult = new(slot.Source, null, backup, operation, target, table.Definition.SkillKind);
                Close();
                return;
            }
            byte[] before = SaveStore.ReadFile(tableFile, "道具表");
            Check(SaveStore.Hash(before) == design.SourceSha256, "道具表已變動，請保留設計稿並重新載入。");
            byte[] after = table.Candidate(design, appendItem: true);
            using var stream = new MemoryStream(after);
            var item = GameXml.Read(stream).Root!.Elements("item").Single(e => e.Attr("name") == name);
            Check(Catalog.MayAdd(item), "此類別不支援發放到背包，請改用隔離套用。");
            var catalog = new Catalog(scriptsDir, null);
            Check(catalog.Items.TryGetValue(design.Key, out var template) && template.Attr("type") == item.Attr("type"),
                "直接儲存需保留範本類別。請改選同類範本，或使用隔離套用。");
            string display = GameXml.Traditional(name);
            Check(!catalog.Items.Keys.Any(n => GameXml.Traditional(n).Equals(display, StringComparison.OrdinalIgnoreCase))
                && catalog.Items.TryAdd(name, item), "此名稱與遊戲內既有道具相同，請另取新名。");
            var session = new SaveDraft(slot.Original);
            session.Apply(CharacterEdits.Item(session.Root, catalog, name, -1, 1));
            byte[] candidate = session.Encode();
            string sample = string.Join("\n", changes.Take(5).Select(c => $"{c.Label}　{Short(c.Before)} → {Short(c.After)}"));
            if (changes.Count > 5) sample += $"\n另有 {changes.Count - 5} 項，可取消後按「檢查差異」查看。";
            string prompt = $"將「{name}」加入 {Path.GetFileName(slot.Source)} 的背包 × 1，不自動穿戴。\n" +
                "新增定義由這份安裝的各槽共用，保留原品和其他槽的背包。\n\n" +
                $"{sample}\n{string.Join("\n", table.ItemTemplateWarnings(design))}\n{paths}\n\n將自動備份兩份原檔和設計稿。請確認遊戲已關閉，繼續儲存嗎？";
            if (!ConfirmDirect(prompt)) { message.Text = "已取消，尚未寫入遊戲。"; return; }
            loaded.VerifySources();
            catalog.VerifySources();
            SaveStore.RejectLinks(exe);
            DirectResult = new(slot.Source, name, DirectItemStore.Commit(slot, before, after, candidate, design));
        }
        Close();
    }
}

public partial class MainWindow
{
    internal void OpenDirect(Workshop.DirectSaveResult result)
    {
        try
        {
            Check(store?.Source == result.Source && draft?.Dirty == false, "目前開啟的槽位或草稿已變動。");
            Open(DirectoryMode ? WorkingFolder : result.Source, result.Source, true);
            string summary = "已還原直接儲存並重讀。";
            if (result.Action is string operation)
            {
                if (result.SkillKind is string kind)
                {
                    skillKind = Array.IndexOf(Catalog.SkillTypes.Keys.ToArray(), kind);
                    skillQuery = result.DefinitionKey ?? "";
                    ShowPage(1);
                }
                else
                {
                    itemName = itemQuery = result.DefinitionKey ?? "";
                    heldOnly = false;
                    itemRow = -1;
                    category = 0;
                    ShowPage(2);
                }
                Status($"已{operation}並重讀。各槽共用，存檔未變動。請重啟遊戲。\n備份　{result.Backup}");
                return;
            }
            if (result.Name is string name)
            {
                itemName = itemQuery = name;
                category = 0;
                heldOnly = true;
                itemRow = Array.FindIndex(Save.Elements("i").ToArray(), n => n.Attr("n") == name && n.Attr("c") == "1");
                Check(itemRow >= 0 && Books.Items.ContainsKey(name), "重讀時沒有找到新品或定義。");
                summary = $"已將「{name}」× 1 存入 {Path.GetFileName(result.Source)} 背包。";
            }
            ShowPage(2);
            string extra = result.SkillBackup == null ? "" : $"\n武功備份　{result.SkillBackup}";
            Status($"{summary}請重啟遊戲並讀取這一槽。\n備份　{result.Backup}{extra}");
        }
        catch (Exception error) when (GameXml.Expected(error))
        {
            Status($"已寫入磁碟，畫面未完成核對，請先重載，勿重複加入。{error.Message}\n備份　{result.Backup}", true);
        }
    }
}
