using System;
using System.IO;
using System.Text;
using System.Globalization;

namespace JyGame
{
    // 在 Unity 主執行緒短暫取樣。只接受此安裝、當前場次的數字開關，從不讀寫存檔。
    internal static partial class JxBattleLive
    {
        static BattleField active;
        static Type lastError;
        static string arena, controller, appliedPulse, directory;
        static long validUntil, nextPoll;
        static int flags;
        static int DamagePercent = 100;

        internal static void Reset()
        {
            active = null;
            arena = null;
            controller = null;
            appliedPulse = null;
            nextPoll = validUntil = flags = 0;
            DamagePercent = 100;
        }

        static bool ActiveFor(BattleSprite unit)
        {
            if (active == null || unit == null) return false;
            long now = DateTime.UtcNow.Ticks;
            return validUntil > now && validUntil - now <= 19000000L &&
                object.ReferenceEquals(active, unit.ParentBattleField) && InBattle(active);
        }

        static int FlagsFor(BattleSprite unit) { return ActiveFor(unit) ? flags : 0; }

        static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return "-";
            return (value.Length > 4096 ? value.Substring(0, 4096) : value).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        }

        static bool Token(string text)
        {
            if (text == null || text.Length != 32) return false;
            foreach (char ch in text)
                if (!(ch >= '0' && ch <= '9') && !(ch >= 'a' && ch <= 'f')) return false;
            return true;
        }

        internal static void Tick(BattleField field)
        {
            try
            {
                long now = DateTime.UtcNow.Ticks;
                if (now < nextPoll && nextPoll - now <= 2000000L) return;
                nextPoll = now + 2000000L;
                if (directory == null)
                    directory = Path.Combine(Path.GetDirectoryName(typeof(JxBattleLive).Assembly.Location), "JinYongX.Live");
                string request = Path.Combine(directory, "control.txt");
                if (!File.Exists(request) || !InBattle(field))
                {
                    if (active != null) Reset();
                    return;
                }
                ModInfo mod = GlobalData.CurrentMod;
                if (mod == null || mod.key != "SSWS" || mod.version != "19") { Reset(); return; }
                string data;
                using (FileStream file = new FileStream(request, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (file.Length > 256) { Reset(); return; }
                    using (StreamReader reader = new StreamReader(file, Encoding.UTF8)) data = reader.ReadToEnd();
                }
                string[] parts = data.Split('|');
                long sent;
                int mask, multiplier, pulse;
                if (parts.Length != 7 || !Token(parts[0]) || !long.TryParse(parts[1], out sent) ||
                    sent > now + 1000000L || sent < now - 18000000L ||
                    !int.TryParse(parts[3], out mask) || mask < 0 || mask > 63 ||
                    !int.TryParse(parts[4], out multiplier) || multiplier < 100 || multiplier > 10000 ||
                    !int.TryParse(parts[6], out pulse) || pulse < 0 || pulse > 2 ||
                    (pulse != 0 && !Token(parts[5])))
                {
                    if (active != null) Reset();
                    return;
                }
                if (!object.ReferenceEquals(active, field) || parts[0] != controller || now > validUntil)
                {
                    arena = Guid.NewGuid().ToString("N");
                    active = field;
                    controller = parts[0];
                    appliedPulse = "";
                }
                bool match = parts[2] == arena;
                string response = Path.Combine(directory, controller + ".txt");
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                    (File.GetAttributes(response) & FileAttributes.ReparsePoint) != 0) { Reset(); return; }
                flags = match ? mask : 0;
                DamagePercent = match ? multiplier : 100;
                validUntil = sent + 18000000L;
                if (!match || appliedPulse == parts[5]) pulse = 0;
                string rows = Participants(field, flags, pulse);
                if (pulse != 0) appliedPulse = parts[5];
                string stamp = now.ToString(CultureInfo.InvariantCulture);
                string header = controller + "|" + stamp + "|" + arena + "|" + flags + "|" + DamagePercent + "|" + appliedPulse;
                byte[] bytes = Encoding.UTF8.GetBytes(header + "\n" + rows + "\n!" + stamp);
                if (bytes.Length > 1048576) { Reset(); return; }
                using (FileStream output = new FileStream(response, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                {
                    output.Write(bytes, 0, bytes.Length);
                    output.SetLength(bytes.Length);
                }
            }
            catch (Exception error)
            {
                // 模組失效時回到遊戲原規則，下一次必須重新建立當局握手。
                Reset();
                nextPoll = DateTime.UtcNow.Ticks + 5000000L;
                if (error.GetType() != lastError)
                {
                    lastError = error.GetType();
                    Console.WriteLine("JinYongX.Live " + lastError.Name);
                }
            }
        }
    }
}
