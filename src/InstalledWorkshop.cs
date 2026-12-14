using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace JinYongX;

internal sealed partial class ModLab
{
    private SaveStore? installedSlot;
    internal bool IsInstalled => installedSlot != null;

    // 原安裝只能由已選取的 V19 槽位建立。FromScripts 仍然只辨認有標記的隔離副本。
    internal static ModLab OpenInstalled(SaveStore slot)
    {
        slot.RequireWritable();
        var module = Directory.GetParent(slot.Source)!.Parent!;
        var root = module.Parent?.Parent?.Parent
            ?? throw new InvalidDataException("無法定位遊戲根目錄。");
        string scripts = Path.Combine(module.FullName, "Scripts");
        if (!Same(Path.Combine(root.FullName, "gamedata", "modcache", "SSWS"), module.FullName)
            || FromScripts(scripts) != null || File.Exists(Path.Combine(root.FullName, Marker)))
            throw new InvalidDataException("請選擇原遊戲安裝中的 SSWS V19 槽位。");
        Unlinked(scripts);
        Unlinked(Path.Combine(root.FullName, GameLab.ExecutableName));
        Unlinked(module.FullName + ".xml");
        var manifest = SaveStore.ReadFile(module.FullName + ".xml", "SSWS.xml");
        SaveStore.ValidateManifest(manifest);
        string hash = Hash(manifest);
        string id = Hash(Encoding.UTF8.GetBytes(root.FullName.ToUpperInvariant() + "\n" + hash));
        return new ModLab(new(id, root.FullName, module.FullName, hash)) { installedSlot = slot };
    }

    internal static void RequireFinishedIcon(string root)
    {
        if (File.Exists(Path.Combine(root, "IconBackups", "pending-icon.json")))
            throw new IOException("有未完成的圖示操作，請先到圖示頁還原。");
    }

    internal void CheckOffline()
    {
        if (!IsInstalled) return;
        Unlinked(Path.Combine(Root, GameLab.ExecutableName));
        HeroLimitStore.RequireGameClosed(Module);
    }

    private sealed class InstalledLock : IDisposable
    {
        private readonly Stack<IDisposable> held = new();
        public void Hold(IDisposable resource) => held.Push(resource);
        public void Dispose()
        {
            while (held.TryPop(out var resource)) resource.Dispose();
        }
    }

    private IDisposable LockInstalled(SaveStore slot)
    {
        var gate = new InstalledLock();
        try
        {
            gate.Hold(SaveStore.AcquireMutex(Path.Combine(Scripts, "items.xml")));
            gate.Hold(SaveStore.AcquireMutex(slot.Source));
            CheckOffline();
            foreach (string path in new[] { Module + ".xml", Path.Combine(Module, "moddata.xml"), slot.Source })
            {
                Unlinked(path);
                gate.Hold(File.OpenRead(path));
            }
            if (OpenInstalled(slot).identity != identity) throw new IOException("遊戲目錄或版本已變更，請重新開啟。");
            slot.WithLockedSlot(bytes => { slot.RequireOriginal(bytes); return true; });
            DirectItemStore.RequireComplete(Module);
            return gate;
        }
        catch
        {
            gate.Dispose();
            throw;
        }
    }

    internal const string HiddenReferences = "無法判斷加密劇情、Lua、引擎及外部模組的引用。舊備份不會跟著改名，請保留原表。";

    // 僅檢查仍會生效的引用。既有備份由還原時的定義檢查保護。
    internal string[] ItemUses(string name, List<FileStream>? held = null, XElement? candidate = null)
    {
        var uses = new List<string>();
        var report = ItemReferences.Scan(Module, name);
        foreach (var file in report.Files.Where(file => !file.IsBackup))
        {
            if (!file.Read || file.Issues.Count > 0) uses.Add($"{file.Path} 無法完整辨認");
            foreach (var match in file.Matches) uses.Add($"{file.Path}　{match.Location}");
        }
        if (report.Files.Count(file => !file.IsBackup) != MainWindow.FindSlots(Module).Length)
            throw new IOException("目前槽位未完整掃描。");

        foreach (string required in new[] { "roles.xml", "shops.xml", "storys.xml", "items.xml" })
            if (!File.Exists(Path.Combine(Scripts, required))) uses.Add($"缺少 {required}，無法核對引用。");
        foreach (var path in Directory.EnumerateFiles(Scripts, "*.xml").Append(Path.Combine(Module, "moddata.xml")))
        {
            string file = Path.GetFileName(path);
            if (file is "resource.xml" or "resource_suggesttips.xml" or "animations.xml") continue;
            Unlinked(path);
            var stream = File.OpenRead(path);
            // 正在替換的道具表已另行鎖定，不可在此阻止其原子替換。
            bool keep = held != null && !Same(file, "items.xml");
            if (keep) held!.Add(stream);
            try
            {
                if (file is "maps.xml" or "storysCG.xml" or "storysPY.xml" && stream.ReadByte() == '@') continue;
                stream.Position = 0;
                var root = file == "items.xml" && candidate != null ? candidate : GameXml.Read(stream).Root!;
                bool Refers(string value) => value.Contains(name, StringComparison.Ordinal) &&
                    value.Split(['#', ',', '|', ';', '@', ':', '=', '*'], StringSplitOptions.TrimEntries).Contains(name);
                foreach (var node in root.DescendantsAndSelf())
                {
                    if (file == "items.xml" && node.AncestorsAndSelf("item").Any(x => x.Attr("name") == name)) continue;
                    bool match = node.Name.LocalName switch
                    {
                        "item" => node.Attr("name") == name || node.Attr("key") == name,
                        "sale" => node.Attr("name") == name,
                        "action" or "condition" or "result" =>
                            (node.Attr("type").Contains("item", StringComparison.OrdinalIgnoreCase)
                             || node.Attr("type").Contains("equip", StringComparison.OrdinalIgnoreCase))
                            && Refers(node.Attr("value")),
                        "trigger" or "require" => node.Attr("name").Contains("item", StringComparison.OrdinalIgnoreCase)
                            && Refers(node.Attr("argvs")),
                        _ => node.Attributes().Any(a => (a.Name.LocalName.Contains("item", StringComparison.OrdinalIgnoreCase)
                            || file == "moddata.xml") && Refers(a.Value))
                    };
                    if (match) uses.Add($"{file}　第 {((IXmlLineInfo)node).LineNumber} 行　{node.Name}");
                }
            }
            finally { if (!keep) stream.Dispose(); }
        }
        return uses.ToArray();
    }

    private void GuardInstalledItems(XElement current, XElement next, List<FileStream> held)
    {
        var groups = next.Elements("item").ToLookup(e => e.Attr("name"), StringComparer.Ordinal);
        var remaining = groups.Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var item in current.Elements("item"))
        {
            string name = item.Attr("name");
            if (!remaining.Contains(name))
            {
                string[] uses = ItemUses(name, held, next);
                if (uses.Length != 0)
                    throw new IOException($"「{name}」仍有引用，請先解除。\n" + string.Join("\n", uses.Take(8)));
            }
            else if (groups[name].Count() == 1 && groups[name].First().Attr("type") != item.Attr("type") &&
                ItemReferences.Scan(Module, name).Files.Any(f => !f.IsBackup && (!f.Read || f.Issues.Count > 0 ||
                    f.Matches.Any(m => m.Kind == ItemReferenceKind.Equipment))))
                throw new IOException($"「{name}」仍有人穿戴或存檔無法完整核對，請先卸下再變更類別。");
        }
        foreach (string name in remaining.Except(current.Elements("item").Select(e => e.Attr("name"))))
            if (remaining.Count(n => string.Equals(GameXml.Traditional(n), GameXml.Traditional(name), StringComparison.OrdinalIgnoreCase)) > 1)
                throw new IOException($"「{name}」與既有道具同名，請另取名稱。");
    }
}
