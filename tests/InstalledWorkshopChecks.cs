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
            CheckSkyFist(temp.FullName, scripts, slot, Target, screenshots);
            CheckCreator(temp.FullName, scripts, slot, Target, screenshots);
            Check(originals.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))), "還原後有資料表、索引、進度與原本不同");
            Console.WriteLine("原安裝模式的原品修改、整批儲存與重試、衝突、社群範本、改名刪除、三類武學及教學書、逐檔復原通過");
        }
        finally { temp.Delete(true); }
    }

    private static void CheckCreator(string game, string scripts, string slot, Func<ModLab> target, string? screenshots)
    {
        foreach (var style in SkillStyle.All)
        {
            var table = new WorkshopTable(scripts, style.Definition);
            var start = table.CreateSkill(style) with { NewKey = "雲海試作" };
            var node = XElement.Parse(table.PreviewXml(start));
            Check((style.Type == null || node.Attr("type") == style.Type) && !node.Elements().Any() &&
                node.Attr("info") == "" && node.Attr("buff") == "", "類別錯誤或自創武功殘留範本加成");
        }
        var host = new MainWindow(game);
        var studio = host.CreateWorkshop();
        studio.skillStyle.SelectedItem = SkillStyle.All.Single(s => s.Definition == Internals);
        Press(studio.createSkill);
        Check(studio.movesTab.Visibility == Visibility.Visible && studio.bonusTab.Visibility == Visibility.Visible &&
            studio.scope.Text.Contains("武功名稱"), "自創內功應提示填寫武功名稱");
        studio.skillStyle.SelectedItem = SkillStyle.All.Single(s => s.Type == "1");
        Press(studio.createSkill);
        Check(studio.newKey.Text == "" && studio.Draft().NewSkillOnly && !studio.custom.IsEnabled &&
            studio.movesTab.Visibility == Visibility.Visible && studio.giveManual.IsEnabled, "新武學入口有誤");
        studio.newKey.Text = "雲中劍訣";
        Field<TextBox>(studio, "基礎威力").Text = "8.2";
        Field<TextBox>(studio, "普通招式 攻擊距離").Text = "5";
        Field<ComboBox>(studio, "普通招式 範圍形狀").SelectedValue = "2";
        Program.Render(studio, screenshots, "Creator");
        studio.bonusTab.IsSelected = true;
        var effect = Field<ComboBox>(studio, "武學效果範本");
        effect.SelectedItem = effect.Items.Cast<string>().First(t => t.StartsWith("攻擊　"));
        Press(Controls<Button>(studio).Single(b => Equals(b.Content, "加入效果")));
        Field<TextBox>(studio, "新增效果 1等級").Text = "6";
        Field<TextBox>(studio, "新增效果 1 攻擊力").Text = "70";
        studio.movesTab.IsSelected = true;
        void AddMove() => Press(Controls<Button>(studio).Single(b => Equals(b.Content, "新增絕技")));
        AddMove();
        var source = new WorkshopTable(scripts, Skills);
        Reject(() => source.Preview(studio.Draft()), "不得留下無名絕技");
        Field<TextBox>(studio, "絕技 1 名稱").Text = "雲湧";
        AddMove();
        Field<TextBox>(studio, "絕技 2 名稱").Text = "雲湧";
        Reject(() => source.Preview(studio.Draft()), "同門絕技重名");
        Field<TextBox>(studio, "絕技 2 名稱").Text = "流霞";
        Field<TextBox>(studio, "絕技 2 所需等級").Text = "7";
        Field<TextBox>(studio, "絕技 · 流霞 攻擊距離").Text = "4";
        Field<ComboBox>(studio, "絕技 2 新增狀態名稱").SelectedItem = "内伤";
        Press(Field<Button>(studio, "絕技 2 新增狀態"));
        Field<TextBox>(studio, "絕技 2 狀態 1 強度").Text = "3";
        Field<TextBox>(studio, "絕技 2 狀態 1 回合").Text = "2";
        Field<TextBox>(studio, "絕技 2 狀態 1 機率（%）").Text = "90";
        Press(Field<Button>(studio, "絕技 1 移除"));
        Check(studio.scope.Text.Contains("雲中劍訣秘籍") && studio.scope.Text.Contains(Path.GetFileName(slot)),
            "編輯絕技後應保留製書目標");
        Program.Render(studio, screenshots, "Moves");
        studio.bookTab.IsSelected = true;
        Check(studio.bookSummary.Text.Contains("雲中劍訣秘籍"), "書名沒有跟隨武功");
        studio.bookName.Text = "雲中劍譜";
        studio.bookLimit.Text = "18";
        Program.Render(studio, screenshots, "Book");
        var draft = studio.Draft();
        var copy = Directory.CreateTempSubdirectory("JinYongX-Creation-");
        try
        {
            string file = Path.Combine(copy.FullName, "custom.jxdraft.json");
            source.SaveDraft(file, draft);
            var saved = WorkshopTable.ReadDraft(file);
            Check(source.PreviewXml(saved) == source.PreviewXml(draft) && saved.Manual == new ManualOptions("雲中劍譜", "18"),
                "重開設計稿遺失絕技或秘籍");
        }
        finally { copy.Delete(true); }
        var before = File.ReadAllBytes(slot);
        studio.ConfirmDirect = _ => false;
        Press(studio.giveManual);
        Check(studio.DirectResult == null && studio.message.Text.Contains("取消") &&
            !GameXml.Load(Path.Combine(scripts, Skills.File)).Elements("skill").Any(s => s.Attr("name") == draft.NewKey),
            "取消時寫入了武功或沒有進入確認：" + studio.message.Text);
        studio.ConfirmDirect = text => text.Contains("雲中劍譜") && text.Contains("雲中劍訣") && text.Contains(slot);
        Press(studio.giveManual);
        var result = studio.DirectResult ?? throw new InvalidOperationException(studio.message.Text);
        var skill = GameXml.Load(Path.Combine(scripts, Skills.File)).Elements("skill").Last();
        var move = skill.Elements("unique").Single();
        Check(skill.Attr("name") == "雲中劍訣" && skill.Attr("type") == "1" && skill.Attr("basepower") == "8.2" &&
            skill.Attr("castsize") == "5" && skill.Elements("trigger").Single().Attr("lv") == "6" &&
            move.Attr("name") == "流霞" && move.Attr("castsize") == "4" && move.Attr("requirelv") == "7" &&
            move.Attr("buff") == "内伤.3.2.90", "絕技刪除錯位或資料不符");
        Check(GameXml.Load(Path.Combine(scripts, Items.File)).Elements("item").Last().Element("trigger")!.Attr("argvs") == "雲中劍訣,18" &&
            GameXml.Load(slot).Elements("i").Single(e => e.Attr("n") == "雲中劍譜").Attr("c") == "1", "教學或入袋錯誤");
        host.OpenDirect(result);
        Check(host.Notice.Text.Contains("雲中劍譜"), "入袋後重讀失敗");
        DirectItemStore.Restore(new SaveStore(slot), result.Backup);
        target().Restore(result.SkillBackup!);
        Check(before.SequenceEqual(File.ReadAllBytes(slot)), "秘籍未還原");
        host.Close();
        Console.WriteLine("自創七種類型、成長、絕技、狀態、設計稿、製書取消與一鍵入袋通過");
    }

    private static void CheckSkyFist(string game, string scripts, string slot, Func<ModLab> target, string? screenshots)
    {
        const string name = WorkshopTable.SkyFistName;
        string path = Path.Combine(scripts, Skills.File);
        byte[] before = File.ReadAllBytes(path), save = File.ReadAllBytes(slot);
        var original = GameXml.Load(path);
        var table = new WorkshopTable(scripts, Skills);
        var host = new MainWindow(game);
        var studio = host.CreateWorkshop();
        Press(studio.skyFist);
        var draft = studio.Draft();
        Check(draft.NewKey == name && draft.NewSkillOnly && studio.HasEdits() && !studio.custom.IsEnabled
            && studio.rangeTab.IsSelected, $"無法載入拳法　{studio.message.Text}");
        Check(draft.Bonuses?.Count == 7 && draft.Values["castsize"] == "3", "未載入拳法成長或距離");
        Reject(() => table.Preview(draft with { NewKey = null }), "自創拳法不應取代太極拳");
        Program.Render(studio, screenshots, "SkyFist");
        var cast = Field<TextBox>(studio, "普通招式 攻擊距離");
        var shape = Field<ComboBox>(studio, "普通招式 範圍形狀");
        var size = Field<TextBox>(studio, "普通招式 範圍大小");
        cast.Text = "-1";
        Reject(() => table.Preview(studio.Draft()), "接受負距離");
        cast.Text = "4";
        size.Text = "2.5";
        Reject(() => table.Preview(studio.Draft()), "接受非整數大小");
        size.Text = "2";
        shape.SelectedValue = "2";
        Check(studio.Draft().Values["covertype"] == "2" && studio.Draft().Values["coversize"] == "2", "形狀與大小未同步");
        Field<TextBox>(studio, "絕技 · 步踏九霄 攻擊距離").Text = "6";
        Check(studio.Draft().Values["5/castsize"] == "6", "第二絕技距離未同步");
        Press(Field<Button>(studio, "絕技 · 步踏九霄 重設範圍"));
        Press(Field<Button>(studio, "普通招式 重設範圍"));
        Check(cast.Text == "3" && size.Text == "1" && shape.SelectedValue as string == "1" &&
            Field<TextBox>(studio, "絕技 · 步踏九霄 攻擊距離").Text == "5", "重設應回到拳法草稿而非範本");
        Check(table.Preview(studio.Draft()).SequenceEqual(table.Preview(draft)), "欄位改回後差異不一致");
        var bad = new Dictionary<string, string>(draft.Values) { ["covertype"] = "9" };
        Reject(() => table.Preview(draft with { Values = bad }), "接受無效形狀");
        studio.ConfirmDirect = _ => false;
        Press(studio.directSave);
        Check(studio.DirectResult == null && before.SequenceEqual(File.ReadAllBytes(path)), "取消仍寫入");
        studio.ConfirmDirect = text => text.Contains(name) && text.Contains(path);
        Press(studio.directSave);
        var result = studio.DirectResult ?? throw new InvalidOperationException(studio.message.Text);
        host.OpenDirect(result);
        var rows = GameXml.Load(path).Elements("skill").ToArray();
        Check(rows.Take(rows.Length - 1).SequenceEqual(original.Elements("skill"), XNode.EqualityComparer),
            "新拳法連帶修改其他外功");
        var fist = rows.Last();
        Check(fist.Attr("name") == name && fist.Attr("type") == "0" && fist.Attr("castsize") == "3" &&
            fist.Attr("covertype") == "1" && fist.Attr("coversize") == "1" && fist.Attr("info").Contains("天地俱寂"),
            "拳法本體寫入錯誤");
        Check(fist.Elements("unique").Select(n => (n.Attr("name"), n.Attr("requirelv"), n.Attr("castsize"),
            n.Attr("covertype"), n.Attr("coversize"))).SequenceEqual(
            [("拳鎮山河", "5", "3", "4", "4"), ("步踏九霄", "10", "5", "2", "3")]), "兩招絕技的範圍或等級有誤");
        Check(fist.Elements("trigger").Count() == 7 && fist.Elements("trigger").Any(n => n.Attr("argvs") == "斗转星移")
            && !fist.ToString().Contains("太极拳"), "範本殘留或缺少化勁");
        var reopen = host.CreateWorkshop();
        Press(reopen.skyFist);
        Check(reopen.Draft().Key == name && !reopen.HasEdits() && !reopen.directSave.IsEnabled, "已存在時應開啟原件");
        Press(reopen.manual);
        Check(reopen.Draft().Effects?.Single().Args == name + ",10", "秘籍沒有連到新拳法");
        Check(save.SequenceEqual(File.ReadAllBytes(slot)), "武功定義改動存檔");
        target().Restore(result.Backup);
        Check(before.SequenceEqual(File.ReadAllBytes(path)), "武功表未復原");
        host.Close();

        var plain = new Workshop(scripts);
        plain.tableSelector.SelectedItem = Skills;
        plain.results.SelectedItem = "罗汉拳";
        Check(!plain.HasEdits() && Field<TextBox>(plain, "普通招式 攻擊距離").Text == "", "未指定距離時應留白");
        plain.results.SelectedItem = "天雷破";
        plain.rangeTab.IsSelected = true;
        Press(Controls<Button>(plain).Single(b => Equals(b.Content, "遊戲預設")));
        using var data = new MemoryStream(table.Candidate(plain.Draft()));
        var reset = GameXml.Read(data).Root!.Elements("skill").Single(e => e.Attr("name") == "天雷破");
        Check(new[] { "castsize", "covertype", "coversize" }.All(k => reset.Attribute(k) == null), "重設未移除本體欄位");
        var others = new Workshop(scripts);
        others.tableSelector.SelectedItem = Internals;
        others.results.SelectedItem = "龙象般若功";
        Check(others.rangeTab.Visibility == Visibility.Visible && !others.HasEdits(), "內功絕技應可設定");
        others.results.SelectedItem = "太极神功";
        Check(others.rangeTab.Visibility == Visibility.Collapsed, "無絕技的內功不應顯示無效範圍");
        others.tableSelector.SelectedItem = Specials;
        others.results.SelectedItem = "凌波微步";
        Field<TextBox>(others, "特殊技能 攻擊距離").Text = "4";
        Check(others.Draft().Values["castsize"] == "4", "特殊技能射程未同步");
        var levels = new Workshop(scripts);
        levels.tableSelector.SelectedItem = Skills;
        levels.results.SelectedItem = "野球拳";
        Field<TextBox>(levels, "第 1 級 攻擊距離").Text = "2";
        using var levelData = new MemoryStream(table.Candidate(levels.Draft()));
        var baseball = GameXml.Read(levelData).Root!.Elements("skill").Single(e => e.Attr("name") == "野球拳");
        Check(baseball.Attribute("castsize") == null && baseball.Elements("level").Single(e => e.Attribute("castsize") != null)
            .Attr("level") == "1", "分級距離影響了其他等級");
        int Count(string code, int n) => Enumerable.Range(-4, 9).Sum(x =>
            Enumerable.Range(-4, 9).Count(y => SkillRange.Hits(code, n, x, y)));
        Check(Count("0", 5) == 1 && Count("1", 1) == 5 && Count("2", 3) == 25 && Count("4", 4) == 25 &&
            Count("3", 2) == 3 && Count("5", 2) == 9 && Count("6", 2) == 8 && Count("7", 0) == 0 && Count("8", 6) == 3,
            "命中示意範圍錯誤");
        Console.WriteLine("九霄踏岳拳一鍵載入、取消、新增、重開、還原與九種範圍檢查通過");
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
