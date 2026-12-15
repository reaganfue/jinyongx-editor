using System.Globalization;
using System.IO;
using System.Text.Json;
using static JinYongX.SaveStore;
using static JinYongX.WorkshopDefinition;

namespace JinYongX;

internal static class ManualStore
{
    internal sealed record Result(string SkillBackup, string ItemBackup);

    internal static Result Commit(ModLab installed, SaveStore slot, WorkshopDraft skill, string manualName, int limit)
    {
        slot.RequireWritable();
        var def = All.SingleOrDefault(d => d.File == skill.File && d.SkillKind != null);
        if (def == null || string.IsNullOrWhiteSpace(skill.NewKey))
            throw new InvalidDataException("請先為自創武功取新名稱。");
        if (def != Specials && limit < 1)
            throw new InvalidDataException("秘籍的學習上限須為正整數。");
        if (string.IsNullOrWhiteSpace(manualName))
            throw new InvalidDataException("請填寫秘籍或技能書的名稱。");

        // 與原遊戲定義和新品入袋沿用相同的鎖定順序，兩次提交之間也保留鎖。
        string itemPath = Path.Combine(installed.Scripts, Items.File);
        string skillPath = Path.Combine(installed.Scripts, def.File);
        using var gate = AcquireMutex(itemPath);
        return slot.WithLockedSlot(current =>
        {
            slot.RequireOriginal(current);
            DirectItemStore.RequireComplete(installed.Module);
            RejectLinks(itemPath);
            RejectLinks(skillPath);
            byte[] before = ReadFile(itemPath, "道具表");
            var items = new WorkshopTable(installed.Scripts, Items);
            if (items.SourceSha256 != Hash(before)) throw new IOException("道具表已變動，請重開工作室。");
            string display = GameXml.Traditional(manualName);
            if (items.Search(manualName).Any(n => GameXml.Traditional(n).Equals(display, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"「{manualName}」與既有道具同名，請另取名稱。");
            // 先用原武功核對書名與教學範本。新增武學後才可驗證指向新名稱的教學效果。
            items.Preview(items.Manual(def, skill.Key) with { NewKey = manualName });
            var (backup, expected) = installed.InstallManualSkill(slot, skill);
            try
            {
                RejectLinks(skillPath);
                using var held = OpenLock(skillPath, def.Title, FileShare.Read);
                if (Hash(held) != expected) throw new IOException("新武功寫入後資料表已變動，請先核對。");
                var design = items.Manual(def, skill.NewKey) with { NewKey = manualName };
                if (def != Specials)
                {
                    string args = skill.NewKey + "," + limit.ToString(CultureInfo.InvariantCulture);
                    design = design with { Effects = [design.Effects!.Single() with { Args = args }] };
                }
                byte[] updated = items.Candidate(design, appendItem: true);
                using var stream = new MemoryStream(updated);
                var item = GameXml.Read(stream).Root!.Elements("item").Single(i => i.Attr("name") == manualName);
                var catalog = new Catalog(installed.Scripts, null);
                catalog.Items.Add(manualName, item);
                var draft = new SaveDraft(current);
                draft.Apply(CharacterEdits.Item(draft.Root, catalog, manualName, -1, 1));
                return new Result(backup, DirectItemStore.Commit(slot, before, updated, draft.Encode(), design));
            }
            catch (Exception error) when (GameXml.Expected(error))
            {
                try
                {
                    // 中斷收據、外部變更或任何現存引用都會阻止撤回，避免留下無效的秘籍。
                    VerifyFile(itemPath, before, "道具表");
                    slot.RequireOriginal(ReadFile(slot.Source, "目前槽位"));
                    installed.Restore(backup);
                }
                catch (Exception recovery) when (GameXml.Expected(recovery))
                {
                    throw new IOException($"請勿重複入袋。請重開原槽核對「{manualName}」，如有中斷紀錄，先用「還原上次直接儲存」處理道具與進度，" +
                        $"再用「還原原遊戲定義」核對武學備份 {backup}。{error.Message} {recovery.Message}",
                        new AggregateException(error, recovery));
                }
                throw new IOException($"「{manualName}」未入袋，已撤回本次新增的武功。{error.Message}", error);
            }
        });
    }
}

internal sealed partial class ModLab
{
    // Apply 可辨認重送並回傳舊備份。此處只接受本次確實新增的武學，失敗時才能安全撤回。
    internal (string Backup, string After) InstallManualSkill(SaveStore slot, WorkshopDraft draft)
    {
        if (installedSlot == null || !Same(installedSlot.Source, slot.Source))
            throw new InvalidOperationException("請從工作室目前綁定的原遊戲槽位製作秘籍。");
        var def = Definition(draft.File);
        if (def.SkillKind == null || draft.NewKey == null) throw new InvalidDataException("請選擇新武功設計稿。");
        using var gate = Lock();
        var table = new WorkshopTable(Scripts, def);
        byte[] updated = table.Candidate(draft);
        string backup = Replace(def, table.SourceSha256, updated, JsonSerializer.SerializeToUtf8Bytes(draft));
        return (backup, Hash(updated));
    }
}
