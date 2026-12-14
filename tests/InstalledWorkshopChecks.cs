using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.Rules;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

internal static class InstalledWorkshopChecks
{
    public static void Run(string source, string? screenshots)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Installed-");
        try
        {
            string module = Path.Combine(temp.FullName, "gamedata", "modcache", "SSWS");
            string saves = Directory.CreateDirectory(Path.Combine(module, "saves")).FullName;
            string scripts = Directory.CreateDirectory(Path.Combine(module, "Scripts")).FullName;
            foreach (var path in MainWindow.FindSlots(source))
                File.Copy(path, Path.Combine(saves, Path.GetFileName(path)));
            foreach (var path in Directory.GetFiles(Path.Combine(source, "Scripts"), "*.xml"))
                File.Copy(path, Path.Combine(scripts, Path.GetFileName(path)));
            foreach (string name in new[] { "index.xml", "moddata.xml" })
                File.Copy(Path.Combine(source, name), Path.Combine(module, name));
            File.Copy(source + ".xml", module + ".xml");
            File.WriteAllText(Path.Combine(temp.FullName, GameLab.ExecutableName), "test");
            var originals = Directory.GetFiles(module, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllBytes);
            string pathItems = Path.Combine(scripts, Items.File);
            string slot = Path.Combine(saves, "save0");
            ModLab Target() => ModLab.OpenInstalled(new SaveStore(slot));
            var target = Target();
            Check(ModLab.FromScripts(scripts) == null && target.IsInstalled, "原安裝不應辨識成隔離副本");
            var uses = target.ItemUses("小还丹");
            Check(uses.Any(row => row.Contains("shops.xml")) && uses.Any(row => row.Contains("storys.xml")), "未辨認商店或劇情引用");
            Reject(() => target.ManageItem("小还丹", null, SaveStore.Hash(originals[pathItems])), "商店引用仍可刪除");
            Reject(() => target.ManageItem("小还丹", "不可改", SaveStore.Hash(originals[pathItems])), "引用未攔截改名");
            string free = new[] { "止血草", "牛黄解毒片", "金龙鞭", "白虎宝玉", "青龙宝玉" }.First(n => target.ItemUses(n).Length == 0);
            string originalRename = target.ManageItem(free, "原品改名測試", SaveStore.Hash(originals[pathItems]));
            string originalDelete = target.ManageItem("原品改名測試", null, SaveStore.Hash(File.ReadAllBytes(pathItems)));
            target.Restore(originalDelete);
            target.Restore(originalRename);
            Check(originals[pathItems].SequenceEqual(File.ReadAllBytes(pathItems)), "無引用原品改名刪除還原不符");
            using (target.Lock())
            {
                bool blocked = Task.Run(() =>
                {
                    try { using var locked = Target().Lock(); return false; }
                    catch (IOException) { return true; }
                }).GetAwaiter().GetResult();
                Check(blocked, "跨視窗操作未共用鎖");
            }
            var main = new MainWindow(temp.FullName);
            var studio = main.CreateWorkshop();
            studio.results.SelectedItem = "木刀";
            Check(!studio.directSave.IsEnabled, "沒有修改不應儲存");
            Field<TextBox>(studio, "基礎表價").Text = "13579";
            Check(studio.directSave.IsEnabled, "原品參數未啟用直接儲存");
            studio.ConfirmDirect = prompt =>
            {
                Check(prompt.Contains("木刀") && prompt.Contains("13579") && prompt.Contains(pathItems), "原品確認資訊不足");
                return false;
            };
            Press(studio.showPreview);
            Check(studio.preview.Text.Contains("price=\"13579\""), "缺少變更後的 XML");
            Program.Render(studio, screenshots, "InstalledItem");
            Press(studio.directSave);
            Check(studio.DirectResult == null && originals[pathItems].SequenceEqual(File.ReadAllBytes(pathItems)), "取消寫入失敗");
            studio.ConfirmDirect = _ => { File.AppendAllText(pathItems, " "); return true; };
            Press(studio.directSave);
            Check(studio.DirectResult == null && originals[pathItems].Append((byte)' ').SequenceEqual(File.ReadAllBytes(pathItems))
                && studio.Draft().Values["price"] == "13579", "確認期間修改被覆寫或草稿遺失");
            File.WriteAllBytes(pathItems, originals[pathItems]);
            studio.ConfirmDirect = _ => true;
            Press(studio.directSave);
            var changed = studio.DirectResult ?? throw new InvalidOperationException(studio.message.Text);
            main.OpenDirect(changed);
            Check(main.FileLabel.Text == slot && GameXml.Load(pathItems).Elements("item")
                .Single(i => i.Attr("name") == "木刀").Attr("price") == "13579", "原品設定未寫回");
            var restore = main.CreateWorkshop();
            restore.ConfirmDirect = _ => true;
            restore.RestoreInstalled(changed.Backup);
            main.OpenDirect(restore.DirectResult!);
            Check(originals[pathItems].SequenceEqual(File.ReadAllBytes(pathItems)), "原品還原不符");

            var gear = main.CreateWorkshop();
            var expected = GameXml.Load(pathItems);
            var sample = expected.Elements("item").Last(i => i.Elements("trigger").Take(2)
                .Select(t => t.Attr("name")).SequenceEqual(["attack", "defence"]));
            gear.results.SelectedItem = sample.Attr("name");
            var attack = Field<TextBox>(gear, "道具數值 1 攻擊");
            attack.Text = "999,50";
            Check(attack.Text == sample.Element("trigger")!.Attr("argvs").Split(',')[0], "輸入不可覆蓋其他參數");
            attack.Text = "730";
            Field<TextBox>(gear, "道具數值 2 防禦").Text = "310";
            foreach (var (effect, value) in sample.Elements("trigger").Zip(new[] { "730", "310" }))
                effect.SetAttributeValue("argvs", value + "," + effect.Attr("argvs").Split(',')[1]);
            Check(gear.message.Text.Length == 0, "更正數值後仍顯示上一筆輸入警告");
            Program.Render(gear, screenshots, "SaveEquipment");
            gear.ConfirmDirect = text => text.Contains("730") && text.Contains("310");
            Press(gear.saveItem);
            var savedGear = gear.DirectResult ?? throw new InvalidOperationException(gear.message.Text);
            Check(XNode.DeepEquals(expected, GameXml.Load(pathItems)) && originals[slot].SequenceEqual(File.ReadAllBytes(slot)),
                "更改裝備數值不應影響其他參數、附帶武學、其他道具或槽位");
            Target().Restore(savedGear.Backup);

            var potion = main.CreateWorkshop();
            potion.results.SelectedItem = "小还丹";
            var hp = Field<TextBox>(potion, "道具數值 1 回復生命");
            Check(hp.Text == "1200", "回復生命數值未帶入");
            hp.Text = "2147483648";
            potion.ConfirmDirect = _ => throw new InvalidOperationException("溢位不應進入確認");
            Press(potion.directSave);
            Check(potion.DirectResult == null && hp.Text == "2147483648" &&
                originals[pathItems].SequenceEqual(File.ReadAllBytes(pathItems)), "溢位覆寫或遺失輸入");
            hp.Text = "1350";
            Check(Field<TextBox>(potion, "效果 1參數").Text == "1350", "數字未同步至效果");
            Field<TextBox>(potion, "效果 1參數").Text = "1500";
            Check(Field<TextBox>(potion, "道具數值 1 回復生命").Text == "1500", "效果未反映至數字");
            var modify = Controls<Button>(potion).Single(b => Equals(b.Content, "儲存道具修改"));
            potion.ConfirmDirect = text => text.Contains("1500");
            Press(modify);
            var updated = potion.DirectResult ?? throw new InvalidOperationException(potion.message.Text);
            var triggers = GameXml.Load(pathItems).Elements("item").Single(i => i.Attr("name") == "小还丹").Elements("trigger");
            Check(triggers.Select(t => t.Attr("argvs")).SequenceEqual(["1500", "5"]) &&
                originals[slot].SequenceEqual(File.ReadAllBytes(slot)), "藥品效果修改錯誤或變動槽位");
            Target().Restore(updated.Backup);

            var batch = main.CreateWorkshop();
            var stage = Controls<Button>(batch).Single(b => Equals(b.Content, "加入整批"));
            batch.results.SelectedItem = "木刀";
            Field<TextBox>(batch, "基礎表價").Text = "2468";
            var first = batch.Draft();
            Press(stage);
            batch.results.SelectedItem = "小还丹";
            Field<TextBox>(batch, "基礎表價").Text = "3579";
            batch.ConfirmDirect = _ => throw new InvalidOperationException("未暫存的編輯不可略過");
            Press(batch.directSave);
            Check(batch.DirectResult == null && batch.message.Text.Contains("未加入"), "未攔截未暫存變更");
            var second = batch.Draft();
            Press(stage);
            Press(batch.manageButton);
            Program.Render(batch, screenshots, "InstalledBatch");
            batch.ConfirmDirect = prompt => prompt.Contains("2468") && prompt.Contains("3579");
            Check(originals[pathItems].SequenceEqual(File.ReadAllBytes(pathItems)), "暫存時寫入遊戲");
            Reject(() => Target().ApplyItems([first, first]), "重複目標仍寫入");
            Press(batch.directSave);
            var saved = batch.DirectResult ?? throw new InvalidOperationException(batch.message.Text);
            var prices = GameXml.Load(pathItems).Elements("item");
            Check(prices.Single(e => e.Attr("name") == first.Key).Attr("price") == "2468" &&
                prices.Single(e => e.Attr("name") == second.Key).Attr("price") == "3579" &&
                Target().ApplyItems([first, second]) == saved.Backup, "整批寫入或重試不符");
            Check(Target().PreviewRestore(saved.Backup).Summary.Contains("整批 2 件"), "整批還原未列出件數");
            Target().Restore(saved.Backup);
            Check(originals[pathItems].SequenceEqual(File.ReadAllBytes(pathItems)), "整批還原不符");

            var template = main.CreateWorkshop();
            Press(template.manageButton);
            Field<ComboBox>(template, "社群物品範本").SelectedIndex = 2;
            Program.Render(template, screenshots, "InstalledManagement");
            Press(Controls<Button>(template).Single(b => Equals(b.Content, "帶入新品草稿")));
            const string created = "青山測試物品";
            template.newKey.Text = created;
            template.addToBag.IsChecked = false;
            Check(template.Draft().FromBlank && template.Draft().Effects?.First().Name == "att_atk", "範本未正確帶入效果");
            template.ConfirmDirect = _ => true;
            Press(template.directSave);
            var add = template.DirectResult ?? throw new InvalidOperationException(template.message.Text);
            main.OpenDirect(add);
            Check(originals[slot].SequenceEqual(File.ReadAllBytes(slot)), "只存定義不可入袋");
            var rename = main.CreateWorkshop();
            rename.results.SelectedItem = created;
            Field<TextBox>(rename, "原遊戲道具新名稱").Text = "青山更名";
            rename.ConfirmDirect = _ => true;
            Press(Controls<Button>(rename).Single(b => Equals(b.Content, "改名")));
            var renamed = rename.DirectResult ?? throw new InvalidOperationException(rename.message.Text);
            main.OpenDirect(renamed);
            var remove = main.CreateWorkshop();
            remove.results.SelectedItem = "青山更名";
            remove.ConfirmDirect = _ => true;
            Press(Controls<Button>(remove).Single(b => Equals(b.Content, "刪除道具")));
            var deleted = remove.DirectResult ?? throw new InvalidOperationException(remove.message.Text);
            Check(!GameXml.Load(pathItems).Elements("item").Any(e => e.Attr("name") == "青山更名"), "刪除失敗");
            foreach (string file in new[] { deleted.Backup, renamed.Backup, add.Backup }) Target().Restore(file);
            main.Close();

            foreach (var (def, basis, title) in new[]
                { (Skills, "猴抓", "霜雲手"), (Internals, "基本内功", "日月心法測試"), (Specials, "凌波微步", "雲階測試") })
            {
                var host = new MainWindow(temp.FullName);
                var skill = host.CreateWorkshop();
                skill.tableSelector.SelectedItem = def;
                skill.results.SelectedItem = basis;
                skill.custom.IsChecked = true;
                skill.newKey.Text = title;
                skill.ConfirmDirect = _ => true;
                Press(skill.directSave);
                var result = skill.DirectResult ?? throw new InvalidOperationException(skill.message.Text);
                host.OpenDirect(result);
                Check(GameXml.Load(Path.Combine(scripts, def.File)).Elements(def.Element).Last().Attr("name") == title, "新武學未加入");
                var book = host.CreateWorkshop();
                book.tableSelector.SelectedItem = def;
                book.results.SelectedItem = title;
                Press(book.manual);
                book.addToBag.IsChecked = false;
                book.ConfirmDirect = _ => true;
                Press(book.directSave);
                var manual = book.DirectResult ?? throw new InvalidOperationException(book.message.Text);
                Reject(() => Target().Restore(result.Backup), "秘籍仍在時不可撤回武學");
                Target().Restore(manual.Backup);
                Target().Restore(result.Backup);
                host.Close();
            }
            Check(originals.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))), "還原後有資料表、索引、進度與原本不同");
            Console.WriteLine("原安裝模式的原品修改、整批儲存與重試、衝突、社群範本、改名刪除、三類武學及教學書、逐檔復原通過");
        }
        finally { temp.Delete(true); }
    }

    private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T control) yield return control;
            foreach (var nested in Controls<T>(child)) yield return nested;
        }
    }

    private static T Field<T>(Workshop window, string name) where T : DependencyObject =>
        Controls<T>(window).Single(c => AutomationProperties.GetName(c) == name);

    private static void Press(Button b)
    {
        Check(b.IsEnabled && b.Visibility == Visibility.Visible, $"按鈕無法使用 {b.Content}");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (IOException) { return; }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException(reason);
    }
}
