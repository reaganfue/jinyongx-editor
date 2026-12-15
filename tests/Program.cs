using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is [var installation, "--vanilla", ..])
            {
                var instance = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                VanillaChecks.Run(installation);
                instance.Shutdown();
                return 0;
            }
            var slots = MainWindow.FindSlots(args.FirstOrDefault() ?? MainWindow.DesktopGame);
            string saves = Path.GetDirectoryName(slots[0])!;
            string module = Directory.GetParent(saves)!.FullName;
            string scripts = Path.Combine(module, "Scripts");
            string gameRoot = new DirectoryInfo(module).Parent!.Parent!.Parent!.FullName;
            if (args is [_, "--live", ..])
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                LiveBattleChecks.Run(gameRoot);
                LivePageChecks.Run(gameRoot, args.ElementAtOrDefault(2));
                app.Shutdown();
                return 0;
            }
            if (args is [_, "--workshop" or "--effects", ..])
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                EffectGuideChecks.Run(scripts, args.ElementAtOrDefault(2));
                if (args[1] == "--effects") { app.Shutdown(); return 0; }
                ManualStoreChecks.Run(module);
                SkillDesignChecks.Run(scripts);
                WorkshopChecks.Run(scripts);
                ItemTemplateChecks.Run(module);
                ItemAuditChecks.Run(module);
                InstalledWorkshopChecks.Run(module, args.ElementAtOrDefault(2));
                DirectWorkshopChecks.Run(module, args.ElementAtOrDefault(2));
                app.Shutdown();
                return 0;
            }
            if (args is [_, "--relations", ..])
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                TestRelationWindow(module, args.ElementAtOrDefault(2));
                app.Shutdown();
                return 0;
            }
            if (args is [_, "--companions", ..])
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                CompanionChecks.Run(module, args.ElementAtOrDefault(2));
                app.Shutdown();
                return 0;
            }
            if (args is [_, "--combat", ..])
            {
                HeroCombatPatchChecks.Run(File.ReadAllBytes(new HeroLimitStore(gameRoot).Source));
                HeroCombatStoreChecks.Run(gameRoot);
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                TestCombatWindow(gameRoot, module, args.ElementAtOrDefault(2));
                app.Shutdown();
                return 0;
            }
            if (args is [_, "--currency" or "--shared", ..])
            {
                if (args[1] == "--shared")
                {
                    SharedChecks.Run(module);
                    Console.WriteLine("共用進度、武學解鎖、邊界與衝突回歸通過");
                }
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                SharedChecks.TestCurrency(module, args.ElementAtOrDefault(2));
                app.Shutdown();
                return 0;
            }
            if (args is [_, "--game-lab", var parent])
            {
                string root = GameLabChecks.Real(module, new DirectoryInfo(module).Parent!.Parent!.Parent!.FullName, parent);
                Console.WriteLine(root + ".wsb");
                return 0;
            }
            if (args is [_, "--direct", ..])
            {
                DirectStoreChecks.Run(module);
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                DirectWorkshopChecks.Run(module, args.ElementAtOrDefault(2));
                app.Shutdown();
                Console.WriteLine("直接儲存、取消、背包定位與雙檔還原通過");
                return 0;
            }
            ItemDesignChecks.Run(module);
            ItemTemplateChecks.Run(module);
            ItemAuditChecks.Run(module);
            ItemSkillChecks.Run(module);
            IconIndexChecks.Run(module);
            WorkshopIconChecks.Run(module);
            if (File.Exists(new HeroLimitStore(gameRoot).Source))
            {
                HeroStoreChecks.Run(gameRoot);
                HeroCombatPatchChecks.Run(File.ReadAllBytes(new HeroLimitStore(gameRoot).Source));
                HeroCombatStoreChecks.Run(gameRoot);
                LiveBattleChecks.Run(gameRoot);
                Console.WriteLine("主角 900 組件套用、衝突與還原通過");
            }
            else Console.WriteLine("缺少遊戲組件，略過主角突破組件測試。");
            HeroLimitChecks.Run(module);
            HeroAttributeChecks.Run(module);
            EditChecks.Run(saves, scripts);
            GrowthChecks.Run(module);
            RelationChecks.Run(module);
            ChestChecks.Run(module);
            SharedChecks.Run(module);
            Console.WriteLine("好感與道德、儲物箱轉移、共用進度寫回與還原通過");
            ItemReferenceChecks.Run(module);
            Console.WriteLine("工作室道具引用與舊備份掃描通過");
            TrialChecks.Run(module);
            ModLabChecks.Run(module);
            BatchChecks.Run(module);
            SkillReferenceChecks.Run(module);
            SkillDesignChecks.Run(scripts);
            GameLabChecks.Run(module);
            DirectStoreChecks.Run(module);
            ManualStoreChecks.Run(module);
            Console.WriteLine("新品試放、藥品扣除與裝備裝卸檢查通過");
            StoreChecks.Run(saves);
            Console.WriteLine("單槽儲存、衝突與還原檢查通過");
            WorkshopChecks.Run(scripts);
            Console.WriteLine("工作室檢查通過");
            AdventureChecks.Run(scripts, GameXml.Load(Path.Combine(saves, "save0")));
            TimeGuideChecks.Run(scripts, GameXml.Load(Path.Combine(saves, "save0")));
            CompareChecks.Run(saves);
            Console.WriteLine("奧義、劇情和比較檢查通過");
            CheckWindows(module, args.ElementAtOrDefault(1));
            Console.WriteLine("WPF 整合操作、寫回重開與復原檢查通過");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    internal static IEnumerable<T> Controls<T>(DependencyObject start) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(start).OfType<DependencyObject>())
        {
            if (child is T control) yield return control;
            foreach (var nested in Controls<T>(child)) yield return nested;
        }
    }

    internal static void Render(Window window, string? folder, string name)
    {
        var body = (FrameworkElement)window.Content;
        body.Measure(new Size(window.Width - 16, window.Height - 40));
        body.Arrange(new Rect(0, 0, window.Width - 16, window.Height - 40));
        body.UpdateLayout();
        if (folder == null) return;
        var bitmap = new RenderTargetBitmap((int)window.Width - 16, (int)window.Height - 40, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var canvas = background.RenderOpen())
            canvas.DrawRectangle(window.Background, null, new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
        bitmap.Render(background);
        bitmap.Render(body);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Open(Path.Combine(folder, name + ".png"), FileMode.CreateNew);
        encoder.Save(file);
    }

    private static void CheckItemDesigner(string module, byte[] snapshot, string? screenshots, string scratch)
    {
        var scripts = Path.Combine(module, "Scripts");
        var editor = new Workshop(scripts, snapshot, 0, "save0", true);
        T Field<T>(string id) where T : DependencyObject =>
            Controls<T>(editor).Single(x => AutomationProperties.GetName(x) == id);
        void Press(string text)
        {
            var button = Controls<Button>(editor).Single(x => Equals(x.Content, text) || AutomationProperties.GetName(x) == text);
            Check(button.IsEnabled, $"無法操作 {text}");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        void Tab(string text) => Controls<TabItem>(editor).Single(t => Equals(t.Header, text)).IsSelected = true;
        Field<TextBox>("搜尋工作室資料").Text = "刀系裝備";
        Check(Field<ListBox>("工作室範本").Items.Contains("木刀"), "搜尋應包含天賦");
        Field<ComboBox>("道具類別").SelectedItem = "兵器";
        Press("新建");
        Check(editor.Draft().Key == "木刀" && editor.Draft().Values["drop"] == "false", "新建兵器的範本或掉落設定錯誤");
        Field<TextBox>("新品名稱鍵").Text = "青竹練習刀";
        var price = Field<TextBox>("基礎表價");
        price.Text = "250";
        Render(editor, screenshots, "Studio");
        Tab("圖示");
        Field<TextBox>("搜尋圖示").Text = "木刀";
        Check(Field<ListBox>("圖示清單").Items.Count > 0, "無法搜尋木刀圖示");
        Press("使用此圖示");
        Render(editor, screenshots, "Gallery");
        Tab("效果與條件");
        Field<TextBox>("效果 1參數").Text = "15,1";
        Press("新增條件");
        Field<ComboBox>("條件 2名稱").SelectedItem = "wuxing";
        Field<TextBox>("條件 2參數").Text = "10";
        Press("條件 2上移");
        Check(editor.Draft().Effects is [{ Name: "wuxing", Args: "10" }, { Name: "attack", Args: "15,1" }], "排序遺失參數");
        Render(editor, screenshots, "Effects");
        Press("新增數量條件");
        Field<ComboBox>("條件 3範圍").SelectedIndex = 6;
        Field<TextBox>("條件 3門檻").Text = "4";
        Check(editor.Draft().Effects![2].Args == "木刀,4,6", "數量條件欄位未同步");
        Press("條件 3刪除");
        Tab("附帶武學");
        Press("附加外功");
        Field<ComboBox>("外功 1名稱").SelectedItem = "南山刀法";
        Field<TextBox>("外功 1等級").Text = "3";
        Press("附加特殊技能");
        Field<ComboBox>("特殊技能 2名稱").SelectedItem = "武穆兵法";
        Render(editor, screenshots, "AttachedSkills");
        Check(editor.Draft().Skills is [{ Name: "南山刀法", Level: "3" }, { Name: "武穆兵法" }], "附帶武學草稿不同步");
        Press("檢查差異");
        Check(editor.preview.Text.Contains("青竹練習刀") && editor.preview.Text.Contains("250"), "缺少新品差異");
        Tab("新品試放");
        Press("試放並核對");
        Check(Field<TextBox>("試放結果").Text.Contains("卸下"), "試放新兵器失敗 " + editor.message.Text);
        var lab = ModLab.Create(scripts, scratch);
        var design = editor.Draft();
        var backup = lab.Apply(design);
        var table = new WorkshopTable(lab.Scripts, WorkshopDefinition.Items);
        Check(table.ItemSkills(design.NewKey!).Count == 2, "未寫入附帶武學");
        Check(table.Effects(design.NewKey!).Count == 2 && table.Effects("木刀").Single().Args == "10,1", "副本新品不應修改範本");
        var slot = Path.Combine(lab.Module, "saves", "save0");
        var book = new Catalog(lab.Scripts, null);
        var file = new SaveStore(slot);
        var draft = new SaveDraft(file.Original);
        draft.Apply(CharacterEdits.Item(draft.Root, book, design.NewKey!, -1, 1));
        int last = draft.Root.Elements("i").Count() - 1;
        draft.Apply(CharacterEdits.Equip(draft.Root, book, 0, last, true));
        string saved = file.Save(draft.Encode())!;
        Check(Role(GameXml.Load(slot), 0).Elements("e").Any(e => e.Attr("n") == design.NewKey), "試裝寫回後未重讀新品");
        try
        {
            lab.ManageItem(design.NewKey!, null, table.SourceSha256);
            throw new InvalidOperationException("不可移除穿戴中的新品");
        }
        catch (IOException ex) when (ex.Message.Contains("引用")) { }
        var restore = new SaveStore(slot);
        restore.Restore(saved);
        Check(File.Exists(saved) && File.ReadAllBytes(slot).SequenceEqual(snapshot), "未備份或還原試裝樣本");
        try
        {
            lab.ManageItem("木刀", null, table.SourceSha256);
            throw new InvalidOperationException("不可移除範本");
        }
        catch (IOException ex) when (ex.Message.Contains("原有道具")) { }
        var referencing = new WorkshopDraft(1, "items.xml", table.SourceSha256, "小还丹", "驗證條件丹", [],
            [new(-1, "require", "item", design.NewKey + ",1,0")]);
        string dependent = lab.Apply(referencing);
        var linked = new WorkshopTable(lab.Scripts, WorkshopDefinition.Items);
        try
        {
            lab.ManageItem(design.NewKey!, "改名測試", linked.SourceSha256);
            throw new InvalidOperationException("不可改名仍由數量條件引用的物品");
        }
        catch (IOException ex) when (ex.Message.Contains("數量條件")) { }
        lab.Restore(dependent);
        var renamed = lab.ManageItem(design.NewKey!, "青竹練習刀二式", table.SourceSha256);
        var next = new WorkshopTable(lab.Scripts, WorkshopDefinition.Items);
        Check(next.ItemSkills("青竹練習刀二式").Count == 2, "改名遺失武學");
        var deleted = lab.ManageItem("青竹練習刀二式", null, next.SourceSha256);
        Check(new WorkshopTable(lab.Scripts, WorkshopDefinition.Items).Search("青竹練習刀").Length == 0, "新品未移除");
        lab.Restore(deleted);
        lab.Restore(renamed);
        lab.Restore(backup, lab.PreviewRestore(backup));
        Check(File.ReadAllBytes(Path.Combine(lab.Scripts, "items.xml")).SequenceEqual(File.ReadAllBytes(Path.Combine(scripts, "items.xml"))),
            "新品定義未還原");

        Tab("附帶武學");
        Press("特殊技能 2移除");
        Press("外功 1移除");
        Tab("效果與條件");
        Press("條件 1刪除");
        Field<TextBox>("效果 1參數").Text = "10,1";
        price.Text = "200";
        editor.custom.IsChecked = false;
        Check(!editor.HasEdits(), "撤回所有變更後仍有未保存的內容");
        editor.Width = 1024;
        editor.Height = 700;
        Render(editor, screenshots, "StudioCompact");
        Field<ComboBox>("工作室資料表").SelectedIndex = 1;
        Field<ListBox>("工作室範本").SelectedItem = "南山刀法";
        Check(Field<TextBox>("基礎威力").Text == "1" && editor.effectsTab.Visibility == Visibility.Collapsed,
            "外功參數或頁籤錯誤");
        Render(editor, screenshots, "StudioSkill");
        editor.Close();
        var copyEditor = new Workshop(lab.Scripts, snapshot, 0, "save0", true);
        Check(Controls<Button>(copyEditor).Any(b => Equals(b.Content, "匯入圖示")) &&
            Controls<Button>(copyEditor).Any(b => Equals(b.Content, "移除副本新品")), "副本管理入口缺失");
        copyEditor.Close();
        Console.WriteLine("工作室介面、條件排序、數量、兵器試裝、寫回與還原通過");
    }

    private static void TestRelationWindow(string source, string? screenshots)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-Relations-");
        try
        {
            string module = Path.Combine(temp.FullName, "gamedata", "modcache", "SSWS");
            string scripts = Directory.CreateDirectory(Path.Combine(module, "Scripts")).FullName;
            string slots = Directory.CreateDirectory(Path.Combine(module, "saves")).FullName;
            File.Copy(source + ".xml", module + ".xml");
            string shared = Path.Combine(module, "moddata.xml");
            File.Copy(Path.Combine(source, "moddata.xml"), shared);
            foreach (string file in Directory.GetFiles(Path.Combine(source, "Scripts"), "*.xml"))
                File.Copy(file, Path.Combine(scripts, Path.GetFileName(file)));
            foreach (string file in MainWindow.FindSlots(source))
                File.Copy(file, Path.Combine(slots, Path.GetFileName(file)));
            var originals = Directory.GetFiles(slots).Append(shared).ToDictionary(p => p, File.ReadAllBytes);
            var window = new MainWindow(temp.FullName);
            T Find<T>(string name) where T : DependencyObject =>
                Controls<T>(window).Single(c => AutomationProperties.GetName(c) == name);
            Button Action(string name) => Controls<Button>(window).Single(c => Equals(c.Content, name));
            void Press(string name)
            {
                var button = Action(name);
                Check(button.IsEnabled, $"無法操作 {name}");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            Press("08　好感與道德");
            var list = Find<ListBox>("關係清單");
            var include = Find<CheckBox>("允許新增未記錄人物");
            var input = Find<TextBox>("關係目標值");
            var mode = Find<ComboBox>("關係調整方式");
            var search = Find<TextBox>("搜尋關係");
            var filter = Find<ComboBox>("關係篩選");
            var rows = list.Items.Cast<RelationRow>().Where(r => r.Kind == RelationKind.Person).ToArray();
            int recorded = rows.Count(r => r.Writable);
            Check(rows.Length == 100 && recorded > 1 && recorded < 100 && include.IsChecked == false,
                $"V19 人物清單不符，共 {rows.Length} 位，已記錄 {recorded} 位");
            search.Text = "黃衫女子";
            Check(list.Items.Count == 1 && ((RelationRow)list.Items[0]).Key == "HAOGAN杨念昔", "別名搜尋不符");
            list.SelectedIndex = 0;
            Check(!input.IsEnabled && !Action("加入關係草稿").IsEnabled, "預設不得建立人物好感");
            include.IsChecked = true;
            Check(input.IsEnabled && !mode.IsEnabled, "未記錄人物只能設為");
            include.IsChecked = false;
            search.Text = "郭襄";
            Press("全選可改人物");
            Check(list.SelectedItems.Count == 1 && ((RelationRow)list.SelectedItem).Key == "HAOGAN郭襄", "全選越過搜尋範圍");
            search.Text = "";
            filter.SelectedIndex = 2;
            Check(list.SelectedItems.Count == 0 && !Action("全選可改人物").IsEnabled, "篩選後殘留隱藏選取");
            filter.SelectedIndex = 0;
            Press("全選可改人物");
            Check(list.SelectedItems.Count == recorded && list.SelectedItems.Cast<RelationRow>().All(r => r.Kind == RelationKind.Person && r.Writable),
                "預設全選應限既有人物");
            mode.SelectedIndex = 1;
            input.Text = "5";
            Check(Find<ListBox>("人物好感差異").Items.Count == recorded, "既有人物逐筆預覽不符");
            include.IsChecked = true;
            Check(list.SelectedItems.Count == 100 && !mode.IsEnabled && mode.SelectedIndex == 0 && input.Text == "",
                "勾選新增時不可沿用增減量");
            include.IsChecked = false;
            Check(list.SelectedItems.Count == recorded && mode.IsEnabled, "取消新增時應移除缺欄人物");
            include.IsChecked = true;
            input.Text = "137";
            Check(Find<ListBox>("人物好感差異").Items.Count == rows.Count(r => r.Raw != "137") && !window.Write.IsEnabled,
                "全選差異數錯誤或預覽已寫入");
            Render(window, screenshots, "AllRelations");
            Press("加入關係草稿");
            Check(window.Write.IsEnabled && Find<CheckBox>("允許新增未記錄人物").IsChecked == false, window.Notice.Text);
            var target = window.FileLabel.Text;
            var backup = window.CommitDraft()!;
            var result = GameXml.Load(target);
            foreach (var row in rows)
            {
                var node = Key(result, row.Key);
                Check(node.Attr("v") == "137", $"好感重讀不符 {row.Key}");
                if (row.Present) node.SetAttributeValue("v", row.Raw);
                else node.Remove();
            }
            Check(XNode.DeepEquals(result, new SaveDraft(originals[target]).Root), "批次改到其他資料");
            Check(originals.All(pair => pair.Key == target || pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))),
                "其他槽或共用進度變更");
            window.RestoreBackup(backup);
            Check(originals[target].SequenceEqual(File.ReadAllBytes(target)), "無法逐位元還原好感批次");
            window.Close();
            Console.WriteLine($"人物好感 WPF 批次通過，已記錄 {recorded} 人，新增 {100 - recorded} 人，逐筆重讀與還原通過");
        }
        finally { temp.Delete(true); }
    }

    private static void TestCombatWindow(string gameRoot, string source, string? screenshots)
    {
        int units = HeroCombat.FromToughness(13760, 979);
        Check(units == 531495 && HeroCombat.Toughness(13760, units) == 979 && HeroCombat.Toughness(13760, 530000) == 975,
            "未保留截圖中防禦的隱藏精度");
        Check(HeroCombat.Toughness(13760, units - 1) == 978 && HeroCombat.Toughness(13760, 0) == 458, "韌性換算邊界錯誤");
        var temp = Directory.CreateTempSubdirectory("JinYongX-CombatUI-");
        try
        {
            string module = Path.Combine(temp.FullName, "gamedata", "modcache", "SSWS");
            string scripts = Directory.CreateDirectory(Path.Combine(module, "Scripts")).FullName;
            string slots = Directory.CreateDirectory(Path.Combine(module, "saves")).FullName;
            File.Copy(source + ".xml", module + ".xml");
            File.Copy(Path.Combine(source, "moddata.xml"), Path.Combine(module, "moddata.xml"));
            foreach (string file in Directory.GetFiles(Path.Combine(source, "Scripts"), "*.xml"))
                File.Copy(file, Path.Combine(scripts, Path.GetFileName(file)));
            foreach (string file in MainWindow.FindSlots(source))
                File.Copy(file, Path.Combine(slots, Path.GetFileName(file)));
            var engine = new HeroLimitStore(temp.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(engine.Source)!);
            File.Copy(new HeroLimitStore(gameRoot).Source, engine.Source);
            engine.Enable();
            var original = Directory.GetFiles(slots).Append(Path.Combine(module, "moddata.xml"))
                .ToDictionary(p => p, File.ReadAllBytes);
            var main = new MainWindow(temp.FullName);
            TextBox Field(string label) => Controls<TextBox>(main).Single(c => AutomationProperties.GetName(c) == label);
            Button Action(string label) => Controls<Button>(main).Single(c => Equals(c.Content, label));
            void Press(string label)
            {
                Button button = Action(label);
                Check(button.IsEnabled, $"按鈕未啟用 {label}");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if (main.RoleBox.Items.Count > 1)
            {
                main.RoleBox.SelectedIndex = 1;
                Check(!Controls<Button>(main).Any(b => Equals(b.Content, "套用戰鬥設定")), "隊友不應出現主角設定");
                main.RoleBox.SelectedIndex = 0;
            }
            int hp = Number(Role(GameXml.Load(main.FileLabel.Text), 0).Attr("maxhp"));
            var attack = Field("主角攻擊");
            var defence = Field("主角防禦百分比");
            var toughness = Field("主角韌性");
            Check(attack.Text == "" && defence.Text == "" && !Action("套用戰鬥設定").IsEnabled, "自然數值不可虛報為零");
            attack.Text = "2500";
            defence.Text = "100";
            Check(!Action("套用戰鬥設定").IsEnabled, "不可套用 100% 防禦");
            defence.Text = "53";
            Check(toughness.Text == HeroCombat.Toughness(hp, 530000).ToString(), "防禦未連動韌性");
            toughness.Text = "1";
            Check(!Action("套用戰鬥設定").IsEnabled, "不可送出低於最低韌性的設定");
            int target = hp == 13760 ? 979 : HeroCombat.Toughness(hp, 600000);
            toughness.Text = target.ToString();
            int rate = HeroCombat.FromToughness(hp, target);
            Check(defence.Text == HeroCombat.Percent(rate), "反推防禦不符");
            Render(main, screenshots, "Combat");
            string prompt = "";
            main.ConfirmCombat = text => { prompt = text; return false; };
            Press("套用戰鬥設定");
            Check(prompt.Contains("2500") && prompt.Contains(engine.Source) && prompt.Contains("各槽主角")
                && engine.State == new HeroAssemblyState(true, HeroCombat.Default), "取消戰鬥變更後組件應維持原狀");
            main.ConfirmCombat = _ => true;
            Press("套用戰鬥設定");
            Check(engine.State == new HeroAssemblyState(true, new HeroCombat(2500, rate)) &&
                Field("主角韌性").Text == target.ToString() && !main.Write.IsEnabled, main.Notice.Text);
            Press("恢復戰鬥原值");
            Check(SaveStore.Hash(File.ReadAllBytes(engine.Source)) == HeroLimitPatch.PatchedHash,
                "還原戰鬥設定應保留原本的 900");
            foreach (var (path, bytes) in original) Check(File.ReadAllBytes(path).SequenceEqual(bytes), "不得變更進度");
            main.Close();
            Console.WriteLine($"主角戰鬥設定、預覽與反推、取消、寫回、重讀及保留 900 還原通過，生命 {hp}，韌性 {target}，防禦 {HeroCombat.Percent(rate)}%");
        }
        finally { temp.Delete(true); }
    }

    private static void CheckWindows(string source, string? screenshots)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-UI-");
        try
        {
            var gameRoot = Path.Combine(temp.FullName, "source");
            var module = Path.Combine(gameRoot, "gamedata", "modcache", "SSWS");
            var saves = Path.Combine(module, "saves");
            var scripts = Path.Combine(module, "Scripts");
            Directory.CreateDirectory(saves);
            Directory.CreateDirectory(scripts);
            foreach (var name in new[] { "save0", "save1", "save2" })
                File.Copy(Path.Combine(source, "saves", name), Path.Combine(saves, name));
            foreach (var file in Directory.EnumerateFiles(Path.Combine(source, "Scripts"), "*.xml"))
                File.Copy(file, Path.Combine(scripts, Path.GetFileName(file)));
            File.Copy(source + ".xml", module + ".xml");
            File.Copy(Path.Combine(source, "moddata.xml"), Path.Combine(module, "moddata.xml"));
            var target = Path.Combine(saves, "save0");
            var original = File.ReadAllBytes(target);
            var shared = File.ReadAllBytes(Path.Combine(module, "moddata.xml"));

            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string host = new DirectoryInfo(source).Parent!.Parent!.Parent!.FullName;
            if (File.Exists(new HeroLimitStore(host).Source)) TestCombatWindow(host, source, screenshots);
            InstalledWorkshopChecks.Run(source, screenshots);
            TestRelationWindow(source, screenshots);
            CompanionChecks.Run(source, screenshots);
            if (File.Exists(new HeroLimitStore(host).Source)) LivePageChecks.Run(host, screenshots);
            SharedChecks.TestCurrency(source, screenshots);
            DirectWorkshopChecks.Run(source, screenshots);
            Console.WriteLine("直接儲存、取消、背包定位與雙檔還原通過");
            var window = new MainWindow(gameRoot);
            var files = new HeroLimitStore(gameRoot);
            var sampleGame = new HeroLimitStore(new DirectoryInfo(source).Parent!.Parent!.Parent!.FullName);
            if (File.Exists(sampleGame.Source))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(files.Source)!);
                File.Copy(sampleGame.Source, files.Source);
            }
            void Click(string title)
            {
                var b = Controls<Button>(window).Single(c => c.Content?.ToString()?.StartsWith(title, StringComparison.Ordinal) == true);
                Check(b.IsEnabled, "按鈕不可用 " + title);
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            T Find<T>(string name) where T : DependencyObject =>
                Controls<T>(window).Single(c => AutomationProperties.GetName(c) == name);
            bool Shows(string value) => Controls<TextBlock>(window).Any(t => t.Text.Contains(value, StringComparison.Ordinal));
            Check(window.SlotBox.Items.Count == 3 && window.RoleBox.Items.Count == 3, "找檔或角色清單失敗");
            window.SlotBox.SelectedIndex = 2;
            Check(window.RoleBox.Items.Count == 1 && !window.Write.IsEnabled, "切至早期存檔失敗");
            window.SlotBox.SelectedIndex = 0;
            Click("10　批次修改");
            Click("主角六維 900");
            Click("主角四系 900");
            Click("預覽批次");
            Check(Find<ListBox>("批次差異").Items.Count == 10 && !window.Write.IsEnabled, "預覽不應套用草稿");
            Render(window, screenshots, "Batch");
            Click("檢查主角突破");
            Click("10　批次修改");
            var inputBatch = Find<TextBox>("批次指令");
            Check(inputBatch.Text.Contains("四系"), "切頁後未保留批次");
            inputBatch.AppendText("\n主角六維 | 901");
            Click("預覽批次");
            Check(Shows("第 3 行") && !window.Write.IsEnabled, "無效批次未攔截");
            window.RoleBox.SelectedIndex = 1;
            Check(Find<TextBox>("批次指令").Text.Length == 0, "跨角色帶入舊批次");
            Click("主角六維 900");
            Click("預覽批次");
            Click("整批加入草稿");
            Click("07");
            Check(Find<ListBox>("變更清單").Items.Count == 1, "批次不是單筆草稿");
            Click("撤銷選取");
            window.RoleBox.SelectedIndex = 0;
            Click("01");
            Check(Shows("升級門檻 1502") && Shows("武學常識 320"), "主角成長預覽不符");
            Render(window, screenshots, "Roles");
            window.Width = 1024;
            window.Height = 700;
            Render(window, screenshots, "Compact");
            window.Width = 1200;
            window.Height = 825;
            Find<TextBox>("武學常識目標值").Text = "343";
            Check(Shows("無法精確達成"), "不應把無法達成的常識自動取整");
            Find<TextBox>("武學常識目標值").Text = "342";
            Click("填入角色等級");
            Check(Find<TextBox>("角色目標值").Text == "11" && !window.Write.IsEnabled, "填入等級不應動草稿");
            Click("加入草稿");
            Check(Shows("武學常識 342") && Shows("角色經驗 1493"), "常識應隨等級變更，經驗不變");
            Click("07");
            Click("撤銷選取");
            Click("01");
            Check(Shows("裝備加成") && Shows("最終數值（推算）"), "缺少屬性分欄");
            Click("悟性");
            Find<TextBox>("角色目標值").Text = "901";
            Click("加入草稿");
            Check(!window.Write.IsEnabled && Shows("最多可設為 900"), "未攔截超額基值");
            Click("填入 900");
            Check(!window.Write.IsEnabled && Find<TextBox>("角色目標值").Text == "900", "填入不應寫回");
            Click("加入草稿");
            Render(window, screenshots, "HeroDraft");
            window.Scroller.ScrollToVerticalOffset(560);
            Render(window, screenshots, "HeroAttributes");
            Click("檢查主角突破");
            if (File.Exists(files.Source))
            {
                Check(Shows(files.Source) && Shows("目前為原版組件"), "組件定位不符");
                window.ApplyHeroLimit(files, true);
                Check(Shows("已套用主角 900 組件") && window.Write.IsEnabled, "套用狀態或保留草稿失敗");
                Render(window, screenshots, "HeroLimit");
                Click("回到角色養成");
                Check(Shows("此安裝已套用主角 900"), "角色頁未核對所選進度的組件");
                Click("09");
                window.ApplyHeroLimit(files, false);
                Check(Shows("目前為原版組件") && original.SequenceEqual(File.ReadAllBytes(target)), "還原應保留存檔");
            }
            Click("回到角色養成");
            string heroBackup = window.CommitDraft() ?? throw new InvalidDataException("主角草稿未寫入");
            Check(Role(GameXml.Load(target), 0).Attr("wuxing") == "900" && Shows("悟性") &&
                Find<TextBox>("角色目標值").Text == "900", "主角悟性寫回並重開後不符");
            window.RestoreBackup(heroBackup);
            Check(original.SequenceEqual(File.ReadAllBytes(target)) && !window.Write.IsEnabled, "主角進度未還原");
            Click("01");
            window.RoleBox.SelectedIndex = 1;
            Check(Shows("升級門檻 342") && Shows("武學常識 180"), "切換角色後成長資訊未同步");
            Click("身法");
            Check(!Controls<Button>(window).Any(b => b.Content?.ToString() == "填入 900"), "隊友不應顯示主角操作");
            Find<TextBox>("角色目標值").Text = "47";
            Click("加入草稿");
            Check(window.Write.IsEnabled, "未建立角色草稿 " + window.Notice.Text);
            window.RoleBox.SelectedIndex = 0;
            Click("02");
            Find<ListBox>("已學武學").SelectedIndex = 1;
            Find<TextBox>("修練經驗").Text = "226";
            Click("加入草稿");
            Render(window, screenshots, "Skills");
            Click("03");
            Find<TextBox>("搜尋物品").Text = "小還丹";
            Find<TextBox>("物品數量").Text = "9";
            Click("修改數量");
            Render(window, screenshots, "Items");
            Click("04");
            var gear = Find<ListBox>("裝備清單");
            gear.SelectedIndex = gear.Items.Cast<object>().Select((r,i) => (r,i)).Single(v => v.r.ToString()!.Contains("銀手鐲")).i;
            Find<ComboBox>("單件詞綴").SelectedIndex = 3;
            Find<TextBox>("效果參數一").Text = "8";
            Click("套用詞綴");
            Render(window, screenshots, "Gear");
            Click("05");
            var search = Find<TextBox>("搜尋劇情時間");
            var timeList = Find<ListBox>("劇情時間清單");
            var targetTime = Find<TextBox>("目標日期時間");
            search.Text = "長安一夢";
            Check(timeList.Items.Count == 1 && Shows("未見起算紀錄") &&
                !Controls<Button>(window).Single(b => b.Content?.ToString() == "填入界線前一秒").IsEnabled,
                "缺少計時鍵時不可跳轉");
            search.Text = "大輪寺_新的一天";
            Check(timeList.Items.Count == 2 && Shows("需未完成"), "應保留大輪寺的兩個分支");
            Click("填入界線前一秒");
            Check(targetTime.Text == "0001-02-11 09:59:59", "回調至 40 日界線前一秒不符");
            Find<ComboBox>("時間篩選").SelectedIndex = 1;
            Check(timeList.Items.Count == 1 && timeList.SelectedItem!.ToString()!.Contains("回撥"), "回調的跨界篩選錯誤");
            targetTime.Text = "日期未填完";
            Check(timeList.Items.Count == 0 && Shows("暫停跨界預覽"), "無效日期不可留下舊推算");
            Click("回到原值");
            Find<ComboBox>("時間篩選").SelectedIndex = 0;
            timeList.SelectedIndex = 1;
            Click("填入界線前一天");
            Check(targetTime.Text == "0001-03-02 10:00:00", "60 日的試算時間不符");
            Render(window, screenshots, "Deadlines");
            string triggers = Path.Combine(scripts, "globaltrigger.xml");
            var originalTriggers = File.ReadAllBytes(triggers);
            File.AppendAllText(triggers, " ");
            Click("填入界線前一秒");
            Check(targetTime.Text == "0001-03-02 10:00:00" && window.Notice.Text.Contains("globaltrigger.xml"),
                "資料表外部變更後不可沿用舊時間定位");
            Click("套用時間");
            Check(window.Notice.Text.Contains("globaltrigger.xml") && window.DraftLabel.Text.Contains("4 項"),
                "已填入但來源過期的時間不可加入草稿");
            File.WriteAllBytes(triggers, originalTriggers);
            Click("回到原值");
            Click("前進");
            Click("套用時間");
            Render(window, screenshots, "Time");
            Click("06");
            Check(Find<ListBox>("進度差異").Items.Count > 0, "草稿比對清單空白");
            Click("07");
            Check(Find<ListBox>("變更清單").Items.Count == 5, window.Notice.Text);
            Render(window, screenshots, "Review");
            string table = Path.Combine(scripts, "items.xml");
            byte[] unchanged = File.ReadAllBytes(table);
            File.AppendAllText(table, " ");
            try
            {
                window.CommitDraft();
                throw new InvalidOperationException("圖鑑改動時不應接受新寫入");
            }
            catch (IOException error) when (error.Message.Contains("items.xml")) { }
            Check(window.Write.IsEnabled && original.SequenceEqual(File.ReadAllBytes(target)), "衝突時應保留草稿及來源");
            File.WriteAllBytes(table, unchanged);
            string backup = window.CommitDraft() ?? throw new InvalidDataException("未提交草稿");
            var result = GameXml.Load(target);
            Check(Role(result, 1).Attr("shenfa") == "47" && Role(result, 0).Elements("sk").ElementAt(1).Attr("exp") == "226"
                && result.Elements("i").First().Attr("c") == "9" && result.ValueOf("date") == "0001-02-20 14:00:00"
                && result.Elements("i").Single(i => i.Attr("n") == "银手镯").Elements("t").ElementAt(2).Attr("argvs") == "8,7",
                "WPF 草稿未完整寫回");
            Check(!window.Write.IsEnabled, "寫後未清空草稿");
            window.RestoreBackup(backup);
            Check(original.SequenceEqual(File.ReadAllBytes(target)) && original.SequenceEqual(File.ReadAllBytes(Path.Combine(saves, "save1")))
                && shared.SequenceEqual(File.ReadAllBytes(Path.Combine(module, "moddata.xml"))), "未精確還原或對照被更動");
            Click("08");
            Find<TextBox>("搜尋關係").Text = "田青文";
            var relations = Find<ListBox>("關係清單");
            relations.SelectedItem = relations.Items.Cast<object>().Single(r => r.ToString()!.Contains("HAOGAN田青文"));
            Find<ComboBox>("關係調整方式").SelectedIndex = 1;
            Find<TextBox>("關係目標值").Text = "5";
            Check(Find<TextBlock>("關係預覽").Text.Contains("60 → 65"), "好感預覽未更新");
            Render(window, screenshots, "Relations");
            Click("加入關係草稿");
            Click("共用進度");
            Check(window.Notice.Text.Contains("本槽草稿") && window.Write.IsEnabled, "跨槽操作不得丟失本槽草稿");
            Find<TextBox>("道德目標值").Text = "51";
            Click("加入道德草稿");
            var roleSource = Path.Combine(scripts, "roles.xml");
            var pristineRoles = File.ReadAllBytes(roleSource);
            File.AppendAllText(roleSource, " ");
            try
            {
                window.CommitDraft();
                throw new InvalidDataException("核對角色鍵的來源變動時應停止寫回關係");
            }
            catch (InvalidOperationException e) when (e.Message.Contains("roles.xml")) { }
            finally { File.WriteAllBytes(roleSource, pristineRoles); }
            Check(window.Write.IsEnabled && original.SequenceEqual(File.ReadAllBytes(target)), "關係衝突應保留草稿和原檔");
            var stageRelations = window.CommitDraft()!;
            var written = GameXml.Load(target);
            Check(written.ValueOf("HAOGAN田青文") == "65" && written.ValueOf("daode") == "51"
                && written.ValueOf("HAOGAN神水宫道德") == "112", "人物好感、本槽及門派道德應分開");
            window.RestoreBackup(stageRelations);
            Check(original.SequenceEqual(File.ReadAllBytes(target)), "好感道德未精確還原");
            Click("07");
            window.RoleBox.SelectedIndex = 1;
            var reordered = GameXml.Load(target);
            var second = Role(reordered, 1);
            second.Remove();
            Role(reordered, 1).AddAfterSelf(second);
            File.WriteAllText(target, reordered.ToString(SaveOptions.DisableFormatting));
            Click("重載");
            Check(window.RoleBox.SelectedIndex == 2 && window.RoleBox.SelectedItem.ToString()!.Contains("田青文"),
                "重載後應依角色鍵重新選取田青文");
            second.SetAttributeValue("key", "替代角色");
            File.WriteAllText(target, reordered.ToString(SaveOptions.DisableFormatting));
            Click("重載");
            Check(window.RoleBox.SelectedIndex == -1 && !window.Write.IsEnabled, "原隊員消失後需要重新選人");
            window.RoleBox.SelectedIndex = 0;
            var chestSample = GameXml.Load(Path.Combine(saves, "save1"));
            chestSample.Add(new XElement("XiangziItems", new XAttribute("n", "小还丹"), new XAttribute("c", "14")),
                new XElement("XiangziItems", new XAttribute("n", "银手镯"), new XAttribute("c", "1"),
                    new XElement("t", new XAttribute("name", "attack"), new XAttribute("argvs", "7,3"))));
            File.WriteAllText(target, chestSample.ToString(SaveOptions.DisableFormatting));
            Click("重載");
            Click("03");
            Find<TextBox>("搜尋儲物箱").Text = "銀手鐲";
            Check(Find<ListBox>("儲物箱物品").Items.Count == 1 && Shows("attack 7,3") && !window.Write.IsEnabled,
                "箱內搜尋應保留單件詞綴且不改草稿");
            Find<TextBox>("搜尋儲物箱").Text = "小還丹";
            Check(Find<ListBox>("儲物箱物品").SelectedItem!.ToString()!.Contains("× 14"), "箱內物品不應與背包合併");
            var chestOriginal = File.ReadAllBytes(target);
            Find<TextBox>("搜尋物品").Text = "小還丹";
            Find<TextBox>("存入數量").Text = "3";
            var deposit = Controls<Button>(window).Single(b => Equals(b.Content, "存入儲物箱"));
            Check(!deposit.IsEnabled, "容量未知時應停用存入");
            Find<TextBox>("儲物箱總容量").Text = "18";
            Render(window, screenshots, "Chest");
            Click("存入儲物箱");
            Check(Find<ListBox>("儲物箱物品").SelectedItem!.ToString()!.Contains("× 17"), "存入未更新箱內數量");
            Find<TextBox>("取回數量").Text = "2";
            Click("取回背包");
            var chestBackup = window.CommitDraft()!;
            var moved = GameXml.Load(target);
            Check(moved.Elements("XiangziItems").First().Attr("c") == "15" && moved.Elements("i").First().Attr("c") == "7"
                && moved.Elements("XiangziItems").Last().Element("t")!.Attr("argvs") == "7,3", "箱內分拆或詞綴錯誤");
            window.RestoreBackup(chestBackup);
            Check(chestOriginal.SequenceEqual(File.ReadAllBytes(target)), "儲物箱未精確還原");
            File.WriteAllBytes(target, original);
            Click("重載");
            Check(window.RoleBox.SelectedIndex == 0, "重選後應可再次重載");
            var workshop = new Workshop(scripts, original, 1, "save0", true);
            T WorkshopField<T>(string name) where T : DependencyObject =>
                Controls<T>(workshop).Single(c => AutomationProperties.GetName(c) == name);
            WorkshopField<TextBox>("搜尋工作室資料").Text = "小還丹";
            WorkshopField<ListBox>("工作室範本").SelectedItem = "小还丹";
            var copy = Controls<CheckBox>(workshop).Single(b => b.Content?.ToString() == "複製為新品");
            copy.IsChecked = true;
            WorkshopField<TextBox>("新品名稱鍵").Text = "試放回春散";
            Controls<TabItem>(workshop).Single(tab => tab.Header?.ToString() == "新品試放").IsSelected = true;
            var testButton = Controls<Button>(workshop).Single(b => b.Content?.ToString() == "試放並核對");
            var quantity = WorkshopField<TextBox>("試放數量");
            quantity.Text = "3";
            Check(testButton.IsEnabled, "工作室未開放新品試放");
            testButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var report = WorkshopField<TextBox>("試放結果");
            Check(report.Text.Contains("0 → 3 → 2") && report.Text.Contains("田青文") && report.Text.Contains("試放回春散"),
                "試放結果沒有使用指定數量、隊員及新品名稱");
            Render(workshop, screenshots, "Workshop");
            quantity.Text = "0";
            Check(string.IsNullOrEmpty(report.Text), "數量異動應清除舊試放結果");
            testButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(string.IsNullOrEmpty(report.Text) && original.SequenceEqual(File.ReadAllBytes(target))
                && !window.Write.IsEnabled, "試放失敗不得留下成功報告或影響進度");
            copy.IsChecked = false;
            Controls<TabItem>(workshop).Single(tab => Equals(tab.Header, "隔離套用")).IsSelected = true;
            Check(Controls<Button>(workshop).Any(b => Equals(b.Content, "新建副本並套用")) &&
                !Controls<Button>(workshop).Any(b => Equals(b.Content, "還原副本定義")), "來源只能建立新副本");
            Render(workshop, screenshots, "Lab");
            workshop.Close();
            CheckItemDesigner(source, original, screenshots, temp.FullName);
            var sharedEditor = new SharedWindow(module);
            Render(sharedEditor, screenshots, "Shared");
            sharedEditor.Close();
            window.RoleBox.SelectedIndex = 1;
            var icons = Directory.CreateDirectory(Path.Combine(module, "Icons", "test")).FullName;
            byte[] sample = [0, 41, 249, 144, 255];
            File.WriteAllBytes(Path.Combine(icons, "icon.png"), sample);
            File.WriteAllBytes(Path.Combine(icons, "skip.exe"), sample);
            var dataOnly = ModLab.Create(scripts, temp.FullName);
            Check(!Directory.Exists(Path.Combine(dataOnly.Module, "Icons")), "預設副本不得帶入額外媒體");
            Click("11　遊戲測試包");
            Check(Shows("先準備隔離副本"), "正式環境未交代測試包入口");
            window.RoleBox.SelectedIndex = 0;
            var external = new Workshop(dataOnly.Scripts, original, 0, "save0", true);
            external.tableSelector.SelectedItem = WorkshopDefinition.Skills;
            external.results.SelectedItem = "南山刀法";
            external.custom.IsChecked = true;
            external.newKey.Text = "青嵐試劍";
            T Studio<T>(string id) where T : DependencyObject =>
                Controls<T>(external).Single(x => AutomationProperties.GetName(x) == id);
            Studio<TextBox>("基礎威力").Text = "2.75";
            external.details.SelectedItem = external.bonusTab;
            Controls<Button>(external).Single(b => Equals(b.Content, "加入效果")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Studio<TextBox>("新增效果 1等級").Text = "7";
            Controls<CheckBox>(external).First(b => b.Content?.ToString()?.Contains("保留第 1 列") == true).IsChecked = false;
            Render(external, screenshots, "SkillBonus");
            var move = external.Draft();
            Check(move.Bonuses?.Single().Level == "7" && move.RemovedTriggers!.Single() == 0 &&
                move.NewKey == "青嵐試劍" && external.HasEdits(), "新武功設計或效果有誤");
            string oldMoves = dataOnly.Apply(move);
            window.OpenLab(new(dataOnly, "套用定義", oldMoves, move.NewKey, "sk"));
            Check(Find<ComboBox>("可學武學").SelectedItem?.ToString() == move.NewKey && window.RoleBox.SelectedIndex == 0,
                "自創武功應定位至原隊員的可學清單");
            Click("學習");
            string prior = window.CommitDraft()!;
            string learnedSlot = window.FileLabel.Text;
            var learnedRole = GameXml.Load(learnedSlot);
            Check(Role(learnedRole, 0).Elements("sk").Single(r => r.Attr("name") == move.NewKey).Attr("level") == "1" &&
                XNode.DeepEquals(Role(learnedRole, 1), Role(GameXml.Load(target), 1)), "主角學習或未選隊友資料不符");
            var manualStudio = new Workshop(dataOnly.Scripts, File.ReadAllBytes(learnedSlot), 0, "save0", true);
            manualStudio.tableSelector.SelectedItem = WorkshopDefinition.Skills;
            manualStudio.results.SelectedItem = move.NewKey;
            manualStudio.manual.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var book = manualStudio.Draft();
            Check(manualStudio.HasEdits() && book.File == "items.xml" && book.Effects!.Single().Args == "青嵐試劍,10",
                "秘籍應進入未儲存的道具設計並引用剛才的武功");
            Render(manualStudio, screenshots, "Manual");
            string oldBooks = dataOnly.Apply(book);
            window.OpenLab(new(dataOnly, "套用定義", oldBooks, book.NewKey));
            Find<TextBox>("物品數量").Text = "1";
            Click("加入背包");
            string preManual = window.CommitDraft()!;
            Check(GameXml.Load(learnedSlot).Elements("i").Any(e => e.Attr("n") == book.NewKey), "未收到自創秘籍");
            Click("11　遊戲測試包");
            Render(window, screenshots, "GameLab");
            window.RestoreBackup(preManual);
            window.OpenLab(new(dataOnly, "還原定義", dataOnly.Restore(oldBooks), null));
            window.RestoreBackup(prior);
            window.OpenLab(new(dataOnly, "還原定義", dataOnly.Restore(oldMoves), null));
            Check(original.SequenceEqual(File.ReadAllBytes(learnedSlot)), "自創武功與秘籍還原後槽位與原樣本不符");
            Click("返回來源進度");
            window.RoleBox.SelectedIndex = 1;
            Console.WriteLine("批次預覽與撤銷、自創武學、分級效果、主角學習、製作秘籍、入袋及還原介面通過");
            var lab = ModLab.Create(scripts, temp.FullName, true);
            var copiedIcons = Path.Combine(lab.Module, "Icons", "test");
            Check(sample.SequenceEqual(File.ReadAllBytes(Path.Combine(copiedIcons, "icon.png")))
                && !File.Exists(Path.Combine(copiedIcons, "skip.exe"))
                && !Directory.Exists(Path.Combine(lab.Module, "EditorBackups")), "媒體選項須保留子目錄並排除程式與玩家舊備份");
            var itemTable = new WorkshopTable(scripts, WorkshopDefinition.Items);
            var design = new WorkshopDraft(1, "items.xml", itemTable.SourceSha256, "小还丹", "試放回春散", new());
            var oldItems = lab.Apply(design);
            window.OpenLab(new(lab, "套用定義", oldItems, design.NewKey));
            Check(window.RoleBox.SelectedIndex == 1 && window.Title.Contains("隔離副本") &&
                window.FileLabel.Text.StartsWith(lab.Root) && Find<TextBox>("搜尋物品").Text == design.NewKey
                && window.Write.Content.ToString() == "備份並寫回副本", "副本、隊員或新品定位錯誤");
            Find<TextBox>("物品數量").Text = "2";
            Click("加入背包");
            Render(window, screenshots, "LabItems");
            var preItem = window.CommitDraft()!;
            string labSlot = window.FileLabel.Text;
            Check(GameXml.Load(labSlot).Elements("i").Single(i => i.Attr("n") == design.NewKey).Attr("c") == "2"
                && original.SequenceEqual(File.ReadAllBytes(target)), "新品只能發至隔離副本");
            window.RestoreBackup(preItem);
            string withItem = Directory.GetFiles(Path.GetDirectoryName(preItem)!, "*.xml").Single(p => p != preItem);
            var newItems = lab.Restore(oldItems);
            window.OpenLab(new(lab, "還原定義", newItems, null));
            try
            {
                window.RestoreBackup(withItem);
                throw new InvalidDataException("定義撤回後不應允許恢復持有新品的槽位");
            }
            catch (InvalidOperationException e) when (e.Message.Contains("試放回春散")) { }
            Check(original.SequenceEqual(File.ReadAllBytes(labSlot)), "拒絕還原時副本存檔已有變化");
            window.OpenLab(new(lab, "還原定義", lab.Restore(newItems), null));
            window.RestoreBackup(withItem);
            Check(GameXml.Load(labSlot).Elements("i").Any(i => i.Attr("n") == design.NewKey), "配對定義後應可復原新品");
            Click("返回來源進度");
            Check(!window.Title.Contains("隔離副本") && window.FileLabel.Text == target && window.RoleBox.SelectedIndex == 1
                && original.SequenceEqual(File.ReadAllBytes(target)) && unchanged.SequenceEqual(File.ReadAllBytes(table))
                && shared.SequenceEqual(File.ReadAllBytes(Path.Combine(module, "moddata.xml"))), "返回來源時不應把副本內容帶回");
            var adventure = new Adventure(scripts, result, 1, (_,_,_) => throw new InvalidOperationException(), "门派大轮寺_新的一天");
            adventure.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Check(Controls<TextBlock>(adventure).Any(t => t.Text.Contains("0001-02-11 10:00:00")) &&
                Controls<TextBlock>(adventure).Any(t => t.Text.Contains("0001-03-03 10:00:00")), "從期限頁帶入劇情選取失敗");
            Render(adventure, screenshots, "Adventure");
            adventure.Close();
            window.Close();
            app.Shutdown();
        }
        finally { temp.Delete(true); }
    }
}
