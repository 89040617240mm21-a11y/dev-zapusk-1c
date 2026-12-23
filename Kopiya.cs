// Копия файловой базы в zip с проверкой и ротацией (40765, Михаил: функции Обновлятора). Групповое обновление баз остаётся за Обновлятором-1С.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace DevZapusk
{
    static class Kopiya
    {
        public const int Hranit = 5;
        static string Chisto(string n) { return Regex.Replace(n, "[\\\\/:*?\"<>|]", "_").Trim(' ', '.'); }
        public static string Sdelat(Baza b, string papka, Action<int> procent)
        {
            string src = Path.Combine(b.FilePath, "1Cv8.1CD"), imya = Chisto(b.Name), f = Path.Combine(papka, imya + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".zip"), vr = f + ".idet";
            Directory.CreateDirectory(papka); Core.Svobodna(b);
            long n = new FileInfo(src).Length; var disk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(papka)));
            if (disk.DriveType == DriveType.Fixed && disk.AvailableFreeSpace < n / 2) throw new Exception("На диске " + disk.Name + " мало места: свободно " + (disk.AvailableFreeSpace >> 20) + " МБ, база " + (n >> 20) + " МБ.");
            try
            {
                uint crc = 0;
                // FileShare.Read: пока идёт копия, в базу никто не запишет, поэтому копия цельная.
                using (var s = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)) using (var z = ZipFile.Open(vr, ZipArchiveMode.Create)) using (var o = z.CreateEntry("1Cv8.1CD", CompressionLevel.Fastest).Open()) crc = Perelit(s, o, n, p => procent(p * 7 / 10));
                using (var z = ZipFile.OpenRead(vr)) using (var s = z.Entries.Single().Open()) { long dl = z.Entries.Single().Length; uint c2 = Perelit(s, Stream.Null, n, p => procent(70 + p * 3 / 10)); if (dl != n || c2 != crc) throw new Exception("Копия не совпала с базой и удалена. Проверьте диск и повторите."); }
                File.Move(vr, f);
            }
            catch { try { File.Delete(vr); } catch { } throw; }
            // Старые копии убираем только после проверенной новой и только свои: имя базы + дата.
            var shablon = new Regex("^" + Regex.Escape(imya) + @"_\d{4}-\d\d-\d\d_\d{6}\.zip$", RegexOptions.IgnoreCase);
            foreach (var x in new DirectoryInfo(papka).GetFiles("*.zip").Where(x => shablon.IsMatch(x.Name)).OrderByDescending(x => x.Name).Skip(Hranit)) try { x.Delete(); } catch { }
            return f;
        }
        static readonly uint[] T = Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; return c; }).ToArray();
        static uint Perelit(Stream s, Stream o, long vsego, Action<int> pr)
        {
            var b = new byte[1 << 20]; int k, byl = -1; long n = 0; uint c = 0xFFFFFFFF;
            while ((k = s.Read(b, 0, b.Length)) > 0) { for (int i = 0; i < k; i++) c = T[(c ^ b[i]) & 255] ^ (c >> 8); o.Write(b, 0, k); n += k; int p = (int)(n * 100 / Math.Max(1, vsego)); if (p != byl) pr(byl = p); }
            return ~c;
        }
    }
}
