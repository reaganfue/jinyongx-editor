using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using static JinYongX.Program;
using static JinYongX.Rules;

namespace JinYongX;

internal static class VanillaChecks
{
    internal static void Run(string gameRoot)
    {
        string source = MainWindow.FindEditableSlots(gameRoot).First(SaveStore.IsVanillaSlot);
        string sourceShared = Path.Combine(Directory.GetParent(Path.GetDirectoryName(source)!)!.FullName, "moddata.xml");
        var sample = new SaveStore(source);
        Check(sample.IsVanilla && sample.WriteBlock == null, "本機原版樣本應可辨識。" + sample.WriteBlock);
        byte[] original = sample.Original;
        byte[] originalShared = File.ReadAllBytes(sourceShared);

        var temp = Directory.CreateTempSubdirectory("JinYongX-Vanilla-");
        try
        {
            var gameData = Path.Combine(temp.FullName, "gamedata");
            var vanillaSaves = Directory.CreateDirectory(Path.Combine(gameData, "saves")).FullName;
            string vanilla = Path.Combine(vanillaSaves, "save0");
            string anotherVanilla = Path.Combine(vanillaSaves, "save9");
            string vanillaShared = Path.Combine(gameData, "moddata.xml");
            File.WriteAllBytes(vanilla, original);
            File.WriteAllBytes(anotherVanilla, original);
            File.WriteAllBytes(vanillaShared, originalShared);
            CheckVanillaOnly(temp.FullName, vanilla, anotherVanilla);

            string module = Path.Combine(gameData, "modcache", "SSWS");
            string mod = Path.Combine(Directory.CreateDirectory(Path.Combine(module, "saves")).FullName, "save0");
            string manifest = module + ".xml";
            string modShared = Path.Combine(module, "moddata.xml");
            string scripts = Directory.CreateDirectory(Path.Combine(module, "Scripts")).FullName;
            string table = Path.Combine(scripts, "items.xml");
            File.WriteAllText(manifest, "<root><mod key='SSWS' version='19'/></root>");
            File.WriteAllText(modShared, "<globalsave/>");
            File.WriteAllText(table, "<root><item name='MOD only' type='0'/></root>");
            var modDraft = new SaveDraft(original);
            modDraft.Apply(new Change("MOD", "保留模組專用資料", root => root.Add(new XElement("modOnly"))));
            File.WriteAllBytes(mod, modDraft.Encode());
            var snapshot = new[] { vanilla, anotherVanilla, vanillaShared, mod, manifest, modShared, table }
                .ToDictionary(path => path, File.ReadAllBytes);

            Check(MainWindow.FindSlots(temp.FullName).SequenceEqual([mod]) && MainWindow.FindSlots(module).SequenceEqual([mod]),
                "模組工作流程維持只掃描 SSWS。" );
            Check(MainWindow.FindEditableSlots(gameData).SequenceEqual([mod, vanilla, anotherVanilla]),
                "從 gamedata 需保留 MOD 預設並獨立列出兩個模式。" );

            var expected = new SaveDraft(original);
            int level = Different(expected.Root.Elements("Roles").First().Attr("level"));
            int silver = Different(expected.Root.ValueOf("money"));
            expected.Apply(Attribute(expected.Root, 0, "level", level, applyModLimit: false));
            expected.Apply(Money(expected.Root, silver));
            byte[] candidate = expected.Encode();
            CheckGuards(temp.FullName, vanilla, vanillaShared, mod, snapshot, candidate);
            CheckMixedWindow(temp.FullName, vanilla, mod, snapshot, candidate, level, silver);
            Check(snapshot.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),
                "還原原版後，原版和 MOD 的所有原始檔都應與快照相同。" );
            Console.WriteLine("原版存檔　實際樣本唯讀辨識、單模式啟動、雙模式切換與重載、另存、兩欄寫回、備份隔離、衝突保護及還原通過");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static void CheckVanillaOnly(string folder, string vanilla, string anotherVanilla)
    {
        Check(MainWindow.FindEditableSlots(folder).SequenceEqual([vanilla, anotherVanilla]), "只有原版的遊戲資料夾應可掃描。" );
        var window = new MainWindow(folder);
        try
        {
            Check(window.FileLabel.Text == vanilla && window.VersionLabel.Text == "原版" && !window.WorkshopButton.IsEnabled,
                "只有原版時應直接開啟進度，並關閉工作室。" );
            Click(window, "重載");
            Check(window.FileLabel.Text == vanilla && window.SlotBox.Items.Count == 2, "重載原版時應保留同一槽和完整清單。" );
        }
        finally { window.Close(); }
    }

    private static void CheckGuards(string folder, string vanilla, string vanillaShared, string mod,
        Dictionary<string, byte[]> snapshot, byte[] candidate)
    {
        var store = new SaveStore(vanilla);
        var modStore = new SaveStore(mod);
        Check(store.WriteBlock == null && modStore.WriteBlock == null && !modStore.IsVanilla,
            "原版與 SSWS 使用各自的配套檔。" );
        Check(store.Save(store.Original) == null, "原版無變更時應略過。" );
        Reject(() => store.RequireWritable(), "SSWS V19");
        Reject(() => store.Save(modStore.Original), "原版只可寫回");
        string export = Path.Combine(folder, "vanilla-copy.xml");
        store.Export(candidate, export);
        var detached = new SaveStore(export);
        Check(detached.Original.SequenceEqual(candidate) && detached.WriteBlock != null, "另存副本應可重讀且只能另存。" );
        Reject(() => store.Export(candidate, Path.Combine(Path.GetDirectoryName(mod)!, "copy.xml")), "資料夾以外");
        Reject(() => store.Export(candidate, Path.Combine(Path.GetDirectoryName(vanilla)!, "copy.xml")), "資料夾以外");

        File.WriteAllBytes(vanillaShared, [.. snapshot[vanillaShared], (byte)' ']);
        Reject(() => store.Save(candidate), "原版的 moddata.xml 已變更");
        File.WriteAllBytes(vanillaShared, snapshot[vanillaShared]);
        using (File.Open(vanilla, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Reject(() => store.Save(candidate), "占用");
        var external = new SaveDraft(store.Original);
        external.Apply(new Change("外部", "模擬遊戲更新", root => root.SetAttributeValue("external", "1")));
        File.WriteAllBytes(vanilla, external.Encode());
        Reject(() => store.Save(candidate), "存檔已變更");
        Check(!Directory.Exists(store.BackupFolder) && File.ReadAllBytes(vanilla).SequenceEqual(external.Encode()),
            "衝突、占用和不支援的修改都應在備份前停止，保留外部版本。" );
        File.WriteAllBytes(vanilla, store.Original);
    }

    private static void CheckMixedWindow(string folder, string vanilla, string mod, Dictionary<string, byte[]> snapshot,
        byte[] candidate, int level, int silver)
    {
        var window = new MainWindow(folder);
        try
        {
            Check(window.FileLabel.Text == mod && window.WorkshopButton.IsEnabled && window.SlotBox.Items.Count == 3,
                "雙模式環境應預設 SSWS 及其工作室，並列出原版進度。" );
            Check(window.SlotBox.Items[0].ToString()!.Contains("SSWS MOD　save0", StringComparison.Ordinal) &&
                window.SlotBox.Items[1].ToString()!.Contains("原版　save0", StringComparison.Ordinal), "同名槽位應標示所屬模式。" );
            window.SlotBox.SelectedIndex = 1;
            Check(window.FileLabel.Text == vanilla && !window.WorkshopButton.IsEnabled &&
                !Controls<Button>(window).Any(button => Equals(button.Content, "共用進度") || Equals(button.Content, "13　即時戰鬥")),
                "切換原版時應停用 MOD 功能。" );
            Click(window, "重載");
            Check(window.FileLabel.Text == vanilla && window.SlotBox.Items.Count == 3, "重載應保留原版槽和兩種模式。" );
            Input(window, "角色目標值").Text = level.ToString(CultureInfo.InvariantCulture);
            Click(window, "加入草稿");
            Input(window, "銀兩目標值").Text = silver.ToString(CultureInfo.InvariantCulture);
            Click(window, "調整銀兩");
            Check(window.Write.IsEnabled && snapshot.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),
                "加入原版草稿時尚未寫入任何資料。" );

            string backup = window.CommitDraft() ?? throw new InvalidOperationException("原版寫回應回傳備份。" );
            var written = new SaveStore(vanilla);
            Check(written.Original.SequenceEqual(candidate) && File.ReadAllBytes(backup).SequenceEqual(snapshot[vanilla]) &&
                Path.GetDirectoryName(backup) == written.BackupFolder && window.SlotBox.Items.Count == 3 && window.FileLabel.Text == vanilla,
                "寫回後應重新讀取原版、保留清單，並將舊進度放在原版備份資料夾。" );
            Check(snapshot.Where(pair => pair.Key != vanilla).All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),
                "原版寫回不可影響另一個原版槽、MOD 或共用進度。" );

            var modStore = new SaveStore(mod);
            Reject(() => modStore.PreviewRestore(backup), "備份資料夾");
            string copiedReceipt = Path.Combine(Directory.CreateDirectory(modStore.BackupFolder).FullName, Path.GetFileName(backup));
            File.Copy(backup, copiedReceipt);
            File.Copy(Path.ChangeExtension(backup, ".json"), Path.ChangeExtension(copiedReceipt, ".json"));
            Reject(() => modStore.PreviewRestore(copiedReceipt), "槽位或路徑");
            Check(written.PreviewRestore(backup).SequenceEqual(snapshot[vanilla]), "原版備份應可預覽原始內容。" );
            window.RestoreBackup(backup);
            Check(window.FileLabel.Text == vanilla && window.SlotBox.Items.Count == 3 && !window.Write.IsEnabled,
                "還原後應停在原版槽並清除待寫狀態。" );
            window.SlotBox.SelectedIndex = 0;
            Check(window.FileLabel.Text == mod && window.WorkshopButton.IsEnabled, "切回 SSWS 應恢復該模式的原有功能。" );
        }
        finally
        {
            if (!window.Write.IsEnabled) window.Close();
        }
    }

    private static int Different(string value)
    {
        int number = Number(value);
        return number == int.MaxValue ? number - 1 : number + 1;
    }

    private static TextBox Input(MainWindow window, string name) =>
        Controls<TextBox>(window).Single(box => AutomationProperties.GetName(box) == name);

    private static void Click(MainWindow window, string title)
    {
        var button = Controls<Button>(window).Single(control => Equals(control.Content, title));
        Check(button.IsEnabled, $"「{title}」應可操作。" );
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Reject(Action action, string fragment)
    {
        try { action(); }
        catch (Exception error) when (GameXml.Expected(error) && error.Message.Contains(fragment, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"預期拒絕操作並顯示「{fragment}」。" );
    }
}
