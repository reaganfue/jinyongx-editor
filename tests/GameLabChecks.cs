using System.IO;
using System.Xml.Linq;
using static JinYongX.Rules;

namespace JinYongX;

internal static class GameLabChecks
{
    private static readonly string ModulePath = Path.Combine("gamedata", "modcache", "SSWS");
    private static readonly string AssemblyPath = Path.Combine(GameLab.DataName, "Managed", "Assembly-CSharp.dll");

    public static void Run(string module)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-GameLab-Test-");
        try
        {
            string root = temp.FullName;
            string host = Directory.CreateDirectory(Path.Combine(root, "Host")).FullName;
            string installModule = Path.Combine(host, ModulePath);
            string output = Directory.CreateDirectory(Path.Combine(root, "Output")).FullName;
            var lab = ModLab.Create(Path.Combine(module, "Scripts"), root);
            string mod = Path.Combine(lab.Module, "Mod.xml");
            if (!File.Exists(mod)) Write(mod, "<mod />");
            string index = Path.Combine(lab.Module, "index.xml");
            if (!File.Exists(index)) Write(index, "<root />");
            var slots = MainWindow.FindSlots(lab.Module);
            File.AppendAllText(slots[0], "\r\n");
            string items = Path.Combine(lab.Scripts, "items.xml");
            File.AppendAllText(items, "\r\n");
            string shared = Path.Combine(lab.Module, "moddata.xml");
            File.AppendAllText(shared, "\r\n");
            string originalSlot = Path.Combine(installModule, "saves", Path.GetFileName(slots[0]));
            string extraSlot = Path.Combine(installModule, "saves", "save99");
            string originalShared = Path.Combine(host, "gamedata", "moddata.xml");
            string shadow = Path.Combine("Icons", "shared.png");
            string fallback = Path.Combine("Icons", "fallback.png");
            foreach (string path in new[] { GameLab.ExecutableName, AssemblyPath,
                         Path.Combine(GameLab.DataName, "mainData"), Path.Combine(GameLab.DataName, "resources.assets"),
                         Path.Combine(GameLab.DataName, "Mono", "mono.dll"), Path.Combine(GameLab.DataName, "StreamingAssets", "Win"),
                         Path.Combine(GameLab.DataName, "Managed", "UnityEngine.dll"), Path.Combine("gamedata", "UI", "menu.png"),
                         Path.Combine(GameLab.DataName, "output_log.txt"), "廣告.url", Path.Combine("gamedata", "global.xml") })
                Write(Path.Combine(host, path), "模擬原安裝");
            Write(originalSlot, "原安裝同名進度");
            Write(extraSlot, "原安裝其他進度");
            Write(originalShared, "原安裝共用進度");
            Write(Path.Combine(installModule, "moddata.xml"), "原安裝模組共用進度");
            Write(Path.Combine(installModule, "Scripts", "items.xml"), "原安裝定義");
            Write(Path.Combine(installModule, shadow), "原安裝同名圖示");
            Write(Path.Combine(installModule, fallback), "原安裝可補的圖示");
            Write(Path.Combine(installModule, "Icons", "廣告.url"), "無關捷徑");
            Write(Path.Combine(lab.Module, shadow), "副本圖示");
            File.Copy(lab.Module + ".xml", installModule + ".xml");
            var source = Snapshots(host).Concat(Snapshots(lab.Root)).ToArray();

            string result = GameLab.Export(lab, host, output);
            string exportedModule = Path.Combine(result, ModulePath);
            SameFile(Path.Combine(result, GameLab.ExecutableName), Path.Combine(host, GameLab.ExecutableName));
            SameFile(Path.Combine(result, AssemblyPath), Path.Combine(host, AssemblyPath));
            SameFile(Path.Combine(result, "gamedata", "UI", "menu.png"), Path.Combine(host, "gamedata", "UI", "menu.png"));
            SameFile(Path.Combine(exportedModule, "Scripts", "items.xml"), items);
            SameFile(Path.Combine(exportedModule, "moddata.xml"), shared);
            foreach (string slot in slots) SameFile(Path.Combine(exportedModule, "saves", Path.GetFileName(slot)), slot);
            SameFile(Path.Combine(exportedModule, shadow), Path.Combine(lab.Module, shadow));
            SameFile(Path.Combine(exportedModule, fallback), Path.Combine(installModule, fallback));
            Check(File.ReadAllText(Path.Combine(result, "gamedata", "moddata.xml")) == "<globalsave />", "應初始化為空的根共用設定。");
            Check(!File.Exists(Path.Combine(exportedModule, "saves", "save99")) &&
                !File.Exists(Path.Combine(result, "gamedata", "global.xml")) &&
                !File.Exists(Path.Combine(result, GameLab.DataName, "output_log.txt")) &&
                !Directory.EnumerateFiles(result, "*.url", SearchOption.AllDirectories).Any() &&
                !File.Exists(Path.Combine(result, "JinYongX-Lab.json")), "匯出夾帶了安裝進度、日誌、捷徑或編輯器識別檔。");
            Check(source.SequenceEqual(Snapshots(host).Concat(Snapshots(lab.Root))), "來源與資料副本檔案應保持一致。");

            Reject(() => GameLab.Export(lab, host, host), "匯出到原安裝路徑");
            Reject(() => GameLab.Export(lab, host, lab.Root), "匯出到隔離資料副本本身");
            Write(Path.Combine(lab.Root, AssemblyPath), "未知 DLL");
            Reject(() => GameLab.Export(lab, host, output), "採用未知的副本組件");
            File.Delete(Path.Combine(lab.Root, AssemblyPath));
            byte[] modBytes = File.ReadAllBytes(mod);
            File.Delete(mod);
            Reject(() => GameLab.Export(lab, host, output), "缺少必要的模組設定檔");
            File.WriteAllBytes(mod, modBytes);

            string slotPath = slots[0];
            byte[] slotBytes = File.ReadAllBytes(slotPath);
            File.WriteAllText(slotPath, "<not-a-save />");
            Reject(() => GameLab.Export(lab, host, output), "發佈不完整的遊戲副本");
            Check(Directory.GetFileSystemEntries(output).SequenceEqual([result]), "失敗後只能保留先前成功的副本。");
            File.WriteAllBytes(slotPath, slotBytes);
            string retry = GameLab.Export(lab, host, output);
            Check(result != retry, "重試應在獨立的目錄完成。");

            Reject(() => SandboxPackage.Create(lab, host, output, true), "將未知遊戲組件打包為主角 900");
            string engine = Path.Combine(new DirectoryInfo(module).Parent!.Parent!.Parent!.FullName, AssemblyPath);
            if (File.Exists(engine))
            {
                File.Copy(engine, Path.Combine(host, AssemblyPath), true);
                foreach (bool enable in new[] { false, true })
                {
                    string file = SandboxPackage.Create(lab, host, output, enable);
                    var config = GameXml.Load(file);
                    string game = file[..^4];
                    var map = config.Descendants("MappedFolder").Single();
                    Check(map.Element("HostFolder")?.Value == game && map.Element("ReadOnly")?.Value == "true" &&
                        config.Element("Networking")?.Value == "Disable" && config.Element("ClipboardRedirection")?.Value == "Disable"
                        && !config.Descendants("Command").Single().Value.Contains(GameLab.ExecutableName),
                        "沙箱僅可唯讀映射輸出資料夾，不應自動執行遊戲");
                    Check(new HeroLimitStore(game).Enabled == enable && !new HeroLimitStore(host).Enabled,
                        "沙箱組件設定應只影響新輸出的遊戲");
                    Reject(() => SandboxPackage.WriteConfig(game), "覆蓋既有沙箱設定");
                }
                var sourceEngine = new HeroLimitStore(host);
                var combat = new HeroCombat(2500, 600000);
                sourceEngine.SetCombat(sourceEngine.State, combat);
                string fromHost = GameLab.Export(lab, host, output);
                Check(new HeroLimitStore(fromHost).State == new HeroAssemblyState(false, HeroCombat.Default)
                    && sourceEngine.State.Combat == combat, "安裝的戰鬥設定不應混入隔離測試包");
                sourceEngine.SetCombat(sourceEngine.State, HeroCombat.Default);
                sourceEngine.SetLive(sourceEngine.State, true);
                var clean = new HeroLimitStore(GameLab.Export(lab, host, output));
                Check(!clean.State.Live && sourceEngine.State.Live, "原安裝的即時模組不應混入隔離測試包");
                var labEngine = new HeroLimitStore(lab.Root);
                Directory.CreateDirectory(Path.GetDirectoryName(labEngine.Source)!);
                File.Copy(engine, labEngine.Source);
                labEngine.SetCombat(labEngine.State, combat);
                var fromLab = new HeroLimitStore(GameLab.Export(lab, host, output));
                Check(fromLab.State == new HeroAssemblyState(false, combat), "應保留隔離副本自己的戰鬥設定");
                fromLab.SetCombat(fromLab.State, HeroCombat.Default);
                SameFile(fromLab.Source, engine);
                labEngine.SetLive(labEngine.State, true);
                var live = new HeroLimitStore(GameLab.Export(lab, host, output));
                Check(live.State == new HeroAssemblyState(false, combat, true), "保留隔離副本自己的即時模組與攻防");
                live.SetLive(live.State, false);
                Check(live.State == new HeroAssemblyState(false, combat), "輸出副本能單獨移除即時模組");
                Console.WriteLine("沙箱設定、唯讀掛載、原版、戰鬥設定隔離與主角 900 輸出檢查通過。");
            }
            string linked = Path.Combine(root, "Linked");
            bool canLink;
            try { Directory.CreateSymbolicLink(linked, output); canLink = true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { canLink = false; }
            if (canLink)
            {
                Reject(() => GameLab.Export(lab, host, linked), "匯出到連結路徑");
                Directory.CreateSymbolicLink(Path.Combine(installModule, "Icons", "Linked"), output);
                Reject(() => GameLab.Export(lab, host, output), "跟隨原安裝媒體中的資料夾連結");
            }
            else Console.WriteLine("沒有建立目錄符號連結的權限，略過連結案例。");
            Console.WriteLine("遊戲副本合併、原安裝進度排除、失敗清理與再次匯出通過。");
        }
        finally { temp.Delete(recursive: true); }
    }

    public static string Real(string module, string installRoot, string parent)
    {
        var temp = Directory.CreateTempSubdirectory("JinYongX-GameLab-Real-");
        try
        {
            var lab = ModLab.Create(Path.Combine(module, "Scripts"), temp.FullName);
            string hostAssembly = Path.Combine(installRoot, AssemblyPath);
            byte[] originalAssembly = File.ReadAllBytes(hostAssembly);
            Check(SaveStore.Hash(originalAssembly) == HeroLimitPatch.OriginalHash, "實檔驗收需要原版 V19 遊戲組件。");

            const string name = "青嵐試劍";
            var table = new WorkshopTable(lab.Scripts, WorkshopDefinition.Skills);
            lab.Apply(new WorkshopDraft(1, "skills.xml", table.SourceSha256, "南山刀法", name,
                new() { ["basepower"] = "2.75" }));

            string[] slots = MainWindow.FindSlots(lab.Module);
            var otherSlots = slots.Skip(1).Select(File.ReadAllBytes).ToArray();
            var store = new SaveStore(slots[0]);
            var draft = new SaveDraft(store.Original);
            var originalRoles = draft.Root.Elements("Roles").Select(role => new XElement(role)).ToArray();
            var hero = originalRoles.Select((role, index) => (role, index)).Single(x => x.role.Attr("key") == "主角");
            var catalog = new Catalog(lab.Scripts, Path.Combine(lab.Module, "moddata.xml"));
            draft.Apply(CharacterEdits.Skill(draft.Root, catalog, hero.index, "sk", name, 1, 0, true));
            draft.Apply(Attribute(draft.Root, hero.index, "wuxing", 900));
            Check(store.Save(draft.Encode()) != null, "實檔驗收應將武學寫入副本槽。");

            string result = SandboxPackage.Create(lab, installRoot, parent, true)[..^4];
            string copiedModule = Path.Combine(result, ModulePath);
            string[] copies = MainWindow.FindSlots(copiedModule);
            var copiedCatalog = new Catalog(Path.Combine(copiedModule, "Scripts"), Path.Combine(copiedModule, "moddata.xml"));
            Check(copiedCatalog.Skills["sk"][name].Attr("basepower") == "2.75", "匯出遊戲副本缺少新武學威力。");
            var copiedSave = GameXml.Load(copies[0]);
            var copiedHero = Role(copiedSave, hero.index);
            Check(copiedHero.Attr("wuxing") == "900" &&
                copiedHero.Elements("sk").Single(row => row.Attr("name") == name).Attr("equipped") == "1",
                "匯出槽主角的悟性或新武學啟用狀態不符。");
            for (int i = 0; i < originalRoles.Length; i++)
                if (i != hero.index) Check(XNode.DeepEquals(originalRoles[i], Role(copiedSave, i)), "未選隊友資料變動。");
            Check(slots.Length == copies.Length, "匯出槽位數量錯誤。");
            foreach (var (slot, copy) in slots.Zip(copies)) SameFile(slot, copy);
            for (int i = 0; i < otherSlots.Length; i++)
                Check(otherSlots[i].SequenceEqual(File.ReadAllBytes(copies[i + 1])), "其他遊戲槽位資料變動。");
            Check(new HeroLimitStore(result).Enabled, "未確認遊戲測試包的主角 900 組件。");
            SameFile(Path.Combine(result, AssemblyPath) + ".hero900.bak", hostAssembly);
            string restore = Path.Combine(temp.FullName, "Restore");
            string restoreAssembly = Path.Combine(restore, AssemblyPath);
            Directory.CreateDirectory(Path.GetDirectoryName(restoreAssembly)!);
            File.Copy(Path.Combine(result, AssemblyPath), restoreAssembly);
            File.Copy(Path.Combine(result, AssemblyPath) + ".hero900.bak", restoreAssembly + ".hero900.bak");
            new HeroLimitStore(restore).Restore();
            SameFile(restoreAssembly, hostAssembly);
            Check(File.ReadAllBytes(hostAssembly).SequenceEqual(originalAssembly), "原版遊戲組件有變動。");
            string installedModule = Path.Combine(installRoot, ModulePath);
            foreach (string media in Directory.EnumerateFiles(installedModule, "*", SearchOption.AllDirectories)
                         .Where(path => Path.GetExtension(path) is ".png" or ".jpg" or ".ogg" or ".gif"))
                Check(File.Exists(Path.Combine(copiedModule, Path.GetRelativePath(installedModule, media))), "匯出缺少原版媒體。");
            Console.WriteLine("實檔武學、槽位、主角 900 組件及媒體匯出通過。");
            return result;
        }
        finally { temp.Delete(recursive: true); }
    }

    private static void Write(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private static IEnumerable<(string Path, string Hash)> Snapshots(string path) => Directory
        .EnumerateFiles(path, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase)
        .Select(file => (file, SaveStore.Hash(File.ReadAllBytes(file))));

    private static void SameFile(string a, string b) => Check(File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b)), $"檔案內容不同。{a}");

    private static void Reject(Action work, string message)
    {
        try { work(); }
        catch (Exception e) when (GameXml.Expected(e)) { return; }
        throw new InvalidOperationException($"應拒絕{message}。");
    }
}
