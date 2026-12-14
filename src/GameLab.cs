using System.IO;
using System.Security.Cryptography;

namespace JinYongX;

internal static class GameLab
{
    internal const string ExecutableName = "金庸群侠传X.exe";
    internal const string DataName = "金庸群侠传X_Data";
    private const string AssemblyName = "Assembly-CSharp.dll";
    private const string BackupSuffix = ".hero900.bak";
    private static readonly string[] MediaFolders =
        ["Ani", "Animations", "Audios", "BattleBg", "CGs", "Heads", "Icons", "Items", "Maps", "Videos"];

    public static string Export(ModLab lab, string installRoot, string parent)
    {
        installRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installRoot));
        parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        SaveStore.RejectLinks(parent);
        SaveStore.RejectLinks(installRoot);
        var original = new DirectoryInfo(lab.Source);
        string sourceRoot = original.Parent?.Name.Equals("modcache", StringComparison.OrdinalIgnoreCase) == true &&
            original.Parent.Parent?.Name.Equals("gamedata", StringComparison.OrdinalIgnoreCase) == true
            ? original.Parent.Parent.Parent!.FullName : original.FullName;
        if (!Directory.Exists(parent) || Within(parent, installRoot) || Within(parent, lab.Root) ||
            Within(parent, sourceRoot) || Within(parent, MainWindow.DesktopGame) ||
            Within(installRoot, lab.Root) || Within(lab.Root, installRoot))
            throw new IOException("請選擇遊戲、進度來源和隔離資料副本以外的輸出資料夾。");

        using var gate = lab.Lock();
        var files = Collect(lab, installRoot);
        string name = $"JinYongX-GameLab-{Guid.NewGuid():N}";
        string pending = Path.Combine(parent, $".{name}.pending");
        string target = Path.Combine(parent, name);
        if (Exists(pending) || Exists(target)) throw new IOException("遊戲副本輸出位置已有檔案。");
        Directory.CreateDirectory(pending);
        try
        {
            string emptyShared = Path.Combine("gamedata", "moddata.xml");
            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (relative, source) in files)
            {
                SaveStore.RejectLinks(source);
                string destination = Path.Combine(pending, relative);
                string folder = Path.GetDirectoryName(destination)!;
                Directory.CreateDirectory(folder);
                SaveStore.RejectLinks(folder);
                using var input = File.OpenRead(source);
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    input.CopyTo(output);
                input.Position = 0;
                string hash = Convert.ToHexString(SHA256.HashData(input));
                if (Fingerprint(destination) != hash) throw new IOException($"遊戲副本檔案核對失敗。{relative}");
                hashes.Add(relative, hash);
            }
            if (!files.ContainsKey(emptyShared))
            {
                using var empty = new FileStream(Path.Combine(pending, emptyShared), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                empty.Write("<globalsave />"u8);
            }
            string copiedModule = Path.Combine(pending, "gamedata", "modcache", "SSWS");
            foreach (string slot in MainWindow.FindSlots(copiedModule))
            {
                var store = new SaveStore(slot);
                if (store.WriteBlock != null) throw new InvalidDataException(store.WriteBlock);
            }

            var current = Collect(lab, installRoot);
            if (current.Count != files.Count || files.Any(x => !current.TryGetValue(x.Key, out var path) ||
                    path != x.Value || Fingerprint(path) != hashes[x.Key]))
                throw new IOException("遊戲或副本資料在匯出期間變更，請重新匯出。");
            SaveStore.RejectLinks(pending);
            Directory.Move(pending, target);
            return target;
        }
        catch
        {
            // 工作目錄的完整路徑由已檢查的目標父目錄和本次 GUID 組成。
            SaveStore.RejectLinks(pending);
            Directory.Delete(pending, recursive: true);
            throw;
        }
    }

    private static Dictionary<string, string> Collect(ModLab lab, string installRoot)
    {
        string data = Path.Combine(installRoot, DataName);
        string hostUi = Path.Combine(installRoot, "gamedata", "UI");
        string labUi = Path.Combine(lab.Root, "gamedata", "UI");
        string installedModule = Path.Combine(installRoot, "gamedata", "modcache", "SSWS");
        string moduleSubpath = Path.Combine("gamedata", "modcache", "SSWS");
        string managedAssembly = Path.Combine(DataName, "Managed", AssemblyName);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(string relative, string source, bool optional = false)
        {
            if (optional && !Exists(source)) return;
            SaveStore.RejectLinks(source);
            if (!File.Exists(source)) throw new IOException($"找不到必要遊戲檔案。{source}");
            if (!files.TryAdd(relative, source)) throw new IOException($"副本檔案路徑重複。{relative}");
        }

        void Tree(string prefix, string directory, Func<string, bool> include, bool required = false, bool fallback = false)
        {
            if (!required && !Exists(directory)) return;
            foreach (string path in Files(directory, include))
            {
                string relative = Path.Combine(prefix, Path.GetRelativePath(directory, path));
                if (!fallback || !files.ContainsKey(relative)) Add(relative, path);
            }
        }

        Add(ExecutableName, Path.Combine(installRoot, ExecutableName));
        foreach (string relative in new[] { "mainData", "resources.assets", Path.Combine("Mono", "mono.dll"),
                     Path.Combine("StreamingAssets", "Win"), Path.Combine("Managed", "UnityEngine.dll") })
            SaveStore.RejectLinks(Path.Combine(data, relative));
        foreach (string filename in Directory.EnumerateFiles(data).Select(Path.GetFileName).OfType<string>())
        {
            if (filename.Equals("mainData", StringComparison.OrdinalIgnoreCase) ||
                Extension(filename) is ".assets" or ".ress" or ".resource" ||
                filename.StartsWith("level", StringComparison.OrdinalIgnoreCase) && filename.Length > 5 && filename[5..].All(char.IsAsciiDigit))
                Add(Path.Combine(DataName, filename), Path.Combine(data, filename));
        }
        Tree(Path.Combine(DataName, "Managed"), Path.Combine(data, "Managed"),
            path => (Extension(path) is ".dll" or ".xml") && !Path.GetFileName(path).Equals(AssemblyName, StringComparison.OrdinalIgnoreCase), true);
        Tree(Path.Combine(DataName, "Mono"), Path.Combine(data, "Mono"),
            path => Extension(path) is "" or ".dll" or ".ini" or ".config" or ".aspx" or ".map" or ".browser" or ".xml", true);
        Tree(Path.Combine(DataName, "Plugins"), Path.Combine(data, "Plugins"), path => Extension(path) is ".dll");
        Tree(Path.Combine(DataName, "Resources"), Path.Combine(data, "Resources"), path => Extension(path) is "" or ".assets" or ".ress" or ".resource");
        Tree(Path.Combine(DataName, "StreamingAssets"), Path.Combine(data, "StreamingAssets"),
            path => Extension(path) is "" or ".manifest" or ".unity3d" or ".bundle", true);

        string installedDll = Path.Combine(installRoot, managedAssembly);
        string labDll = Path.Combine(lab.Root, managedAssembly);
        string installedHash = Fingerprint(installedDll);
        static bool HasBattleModule(string root)
        {
            var state = new HeroLimitStore(root).State;
            return state.Live || state.Combat != HeroCombat.Default;
        }
        bool hasCombat = installedHash is not (HeroLimitPatch.OriginalHash or HeroLimitPatch.PatchedHash)
            && Exists(installedDll + BackupSuffix) && HasBattleModule(installRoot);
        string baseDll = installedHash == HeroLimitPatch.PatchedHash || hasCombat ? installedDll + BackupSuffix : installedDll;
        if (baseDll != installedDll && Fingerprint(baseDll) != HeroLimitPatch.OriginalHash)
            throw new InvalidDataException("遊戲安裝的主角 900 組件缺少可核對的原版備份。");
        if (Exists(labDll))
        {
            string labHash = Fingerprint(labDll);
            bool labCombat = labHash is not (HeroLimitPatch.OriginalHash or HeroLimitPatch.PatchedHash)
                && Exists(labDll + BackupSuffix) && HasBattleModule(lab.Root);
            if ((!labCombat && labHash is not (HeroLimitPatch.OriginalHash or HeroLimitPatch.PatchedHash)) ||
                Fingerprint(baseDll) != HeroLimitPatch.OriginalHash)
                throw new InvalidDataException("隔離副本的遊戲組件無法核對為 SSWS V19 原版或支援的主角 900 版本。");
            Add(managedAssembly, labDll);
            if (labHash == HeroLimitPatch.PatchedHash || labCombat)
            {
                string backup = Exists(labDll + BackupSuffix) ? labDll + BackupSuffix : baseDll;
                if (Fingerprint(backup) != HeroLimitPatch.OriginalHash)
                    throw new InvalidDataException("隔離副本的主角 900 原版備份內容不符。");
                Add(managedAssembly + BackupSuffix, backup);
            }
        }
        else Add(managedAssembly, baseDll);

        Tree(Path.Combine("gamedata", "UI"), labUi, IsMedia);
        Tree(Path.Combine("gamedata", "UI"), hostUi, IsMedia, required: true, fallback: true);
        string installedManifest = installedModule + ".xml";
        string labManifest = lab.Module + ".xml";
        SaveStore.RejectLinks(installedModule);
        SaveStore.RejectLinks(installedManifest);
        SaveStore.ValidateManifest(SaveStore.ReadFile(installedManifest, "原安裝模組描述"));
        Add(moduleSubpath + ".xml", labManifest);
        foreach (string filename in new[] { "Mod.xml", "index.xml", "moddata.xml" })
            Add(Path.Combine(moduleSubpath, filename), Path.Combine(lab.Module, filename));
        Add(Path.Combine(moduleSubpath, "poster.jpg"), Path.Combine(lab.Module, "poster.jpg"), optional: true);
        foreach (string name in new[] { "moddata.xml", "global.xml" })
            Add(Path.Combine("gamedata", name), Path.Combine(lab.Root, "gamedata", name), optional: true);

        Tree(Path.Combine(moduleSubpath, "Scripts"), lab.Scripts, path => Extension(path) is ".xml" or ".lua" or ".ogg" or ".jpg" or ".png" or ".gif", required: true);
        Tree(Path.Combine(moduleSubpath, "lua"), Path.Combine(lab.Module, "lua"), path => Extension(path) == ".lua");
        foreach (string name in MediaFolders)
        {
            string subpath = Path.Combine(moduleSubpath, name);
            Tree(subpath, Path.Combine(lab.Module, name), IsMedia);
            Tree(subpath, Path.Combine(installedModule, name), IsMedia, fallback: true);
        }
        string saves = Path.Combine(lab.Module, "saves");
        SaveStore.RejectLinks(saves);
        foreach (string slot in MainWindow.FindSlots(saves))
            Add(Path.Combine(moduleSubpath, "saves", Path.GetFileName(slot)), slot);
        return files;
    }

    private static IEnumerable<string> Files(string directory, Func<string, bool> include)
    {
        SaveStore.RejectLinks(directory);
        foreach (string path in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
                foreach (string file in Files(path, include)) yield return file;
            else if (include(path)) yield return path;
        }
    }

    private static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static bool Within(string child, string parent) =>
        child.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
        child.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static string Extension(string path) => Path.GetExtension(path).ToLowerInvariant();
    private static bool IsMedia(string path) => Extension(path) is ".jpg" or ".jpeg" or ".png" or ".gif" or ".ogg" or ".wav" or ".mp3" or ".mp4" or ".webm" or ".xml";

    private static string Fingerprint(string path)
    {
        SaveStore.RejectLinks(path);
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }
}
