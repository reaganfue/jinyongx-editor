using System.Globalization;
using System.IO;
using static JinYongX.SaveStore;

namespace JinYongX;

internal sealed record LiveSnapshot(bool Connected, string Status, int AppliedFlags, int DamagePercent, LiveUnit[] Units,
    bool AwaitingPulse = false, int ConfirmedPulse = 0);
internal sealed record LiveUnit(int Team, string Name, int Hp, int MaxHp, int Mp, int MaxMp, int Balls,
    string Status, string Cooldowns, bool Current, string Action);

internal sealed class LiveBattleClient(string root) : IDisposable
{
    private readonly HeroLimitStore store = new(root);
    private string token = "";
    private string Folder => Path.Combine(Path.GetDirectoryName(store.Source)!, "JinYongX.Live");
    private string Control => Path.Combine(Folder, "control.txt");
    private string Response => Path.Combine(Folder, token + ".txt");
    private HeroAssemblyState? inspected;
    private FileStream? lease;
    private string arena = "", nonce = "";
    private int pending;

    public bool Installed
    {
        get
        {
            inspected = null;
            try { return (inspected = store.State).Live; }
            finally { if (inspected?.Live != true) Release(); }
        }
    }

    public void SetInstalled(bool enabled)
    {
        store.SetLive(inspected ?? store.State, enabled);
        if (Installed != enabled) throw new InvalidDataException("即時戰鬥組件寫入後狀態不符。");
    }

    private void Acquire()
    {
        if (lease != null) return;
        RejectLinks(Path.GetDirectoryName(store.Source)!);
        Directory.CreateDirectory(Folder);
        RejectLinks(Folder);
        string path = Path.Combine(Folder, "controller.lock");
        if (File.Exists(path)) RejectLinks(path);
        var handle = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            token = Guid.NewGuid().ToString("N");
            using (File.Open(Response, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite)) { }
            lease = handle;
        }
        catch { handle.Dispose(); throw; }
    }

    private static LiveSnapshot Waiting(string status) => new(false, status, 0, 100, []);
    public LiveSnapshot Poll(int flags, int damagePercent, int pulse)
    {
        if (inspected?.Live != true) return Waiting("尚未連線，請先檢查或安裝橋接");
        if (flags is < 0 or > 63 || damagePercent is < 100 or > 10000 || pulse is < 0 or > 2)
            throw new ArgumentException("戰鬥控制參數超出範圍。");
        try
        {
            Acquire();
            var snapshot = Read(out string current, out string applied);
            bool changed = current != arena;
            arena = current;
            if (pending != 0 && !changed && snapshot.Connected && nonce == applied)
                snapshot = snapshot with { ConfirmedPulse = pending };
            if (changed || !snapshot.Connected || nonce == applied) { nonce = ""; pending = 0; }
            if (pulse != 0 && snapshot.Connected && !changed && pending == 0)
            {
                nonce = Guid.NewGuid().ToString("N");
                pending = pulse;
            }
            else if (pulse != 0) throw new InvalidOperationException("戰場已切換或上一個操作尚未確認。");
            string stage = StagePath(Folder);
            try
            {
                string command = FormattableString.Invariant($"{token}|{DateTime.UtcNow.Ticks}|{arena}|{flags}|{damagePercent}|{nonce}|{pending}");
                using (var output = new StreamWriter(new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                    output.Write(command);
                File.Move(stage, Control, true);
            }
            finally { TryDelete(stage); }
            return pending == 0 ? snapshot : snapshot with { AwaitingPulse = true, Status = "戰鬥已連線，等待單次操作回報" };
        }
        catch (IOException error) when (lease == null && (error.HResult & 65535) == 32)
        {
            return Waiting("這份遊戲已由另一個修改器控制");
        }
        catch { Release(); throw; }
    }

    private LiveSnapshot Read(out string current, out string applied)
    {
        current = applied = "";
        var waiting = Waiting("等待 SSWS 戰鬥連線");
        using var file = new FileStream(Response, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (file.Length is 0 or > 1048576) return waiting;
        using var reader = new StreamReader(file);
        var lines = reader.ReadToEnd().Split('\n');
        var fields = lines[0].Split('|');
        long now = DateTime.UtcNow.Ticks;
        if (lines.Length < 3 || fields.Length != 6 || fields[0] != token || lines[^1] != "!" + fields[1] ||
            !long.TryParse(fields[1], out long time) || time < now - 18000000L || time > now + 1000000L ||
            !Guid.TryParseExact(fields[2], "N", out _) ||
            !int.TryParse(fields[3], out int flags) || flags is < 0 or > 63 ||
            !int.TryParse(fields[4], out int percent) || percent is < 100 or > 10000 ||
            (fields[5] != "" && !Guid.TryParseExact(fields[5], "N", out _))) return waiting;

        var units = new LiveUnit[lines.Length - 2];
        for (int i = 0; i < units.Length; i++)
        {
            var row = lines[i + 1].Split('\t');
            if (row.Length != 11 || row[0] is not ("1" or "2") || row[9] is not ("0" or "1") ||
                !int.TryParse(row[2], out int hp) || !int.TryParse(row[3], out int maxHp) ||
                !int.TryParse(row[4], out int mp) || !int.TryParse(row[5], out int maxMp) ||
                !int.TryParse(row[6], out int balls) ||
                !double.TryParse(row[10], NumberStyles.Float, CultureInfo.InvariantCulture, out double sp) ||
                !double.IsFinite(sp)) return waiting;
            units[i] = new(row[0] == "1" ? 1 : 2, GameXml.Traditional(row[1]), hp, maxHp, mp, maxMp, balls,
                GameXml.Traditional(row[7]), GameXml.Traditional(row[8]), row[9] == "1", row[10]);
        }
        current = fields[2];
        applied = fields[5];
        return new(true, "戰鬥已連線", flags, percent, units);
    }

    private void Release()
    {
        if (lease == null) return;
        arena = nonce = "";
        pending = 0;
        TryDelete(Control);
        TryDelete(Response);
        lease.Dispose();
        lease = null;
    }

    public void Dispose()
    {
        inspected = null;
        Release();
    }
}
