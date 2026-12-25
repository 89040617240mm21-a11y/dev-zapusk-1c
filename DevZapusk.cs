// ibsrv Запуск 1С (DevZapusk) - открывает базы из списка 1С через автономный сервер ibsrv.
// Только для разработки и тестов. Михаил Новиков, 2026. Исходники: https://github.com/89040617240mm21-a11y/ibsrv-zapusk-1c
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle(DevZapusk.Versiya.Imya)]
[assembly: AssemblyProduct(DevZapusk.Versiya.Imya)]
[assembly: AssemblyDescription("Открывает базы 1С через автономный сервер ibsrv. Только для разработки и тестов.")]
[assembly: AssemblyCompany("Михаил Новиков")]
[assembly: AssemblyCopyright("Михаил Новиков, 2026")]
[assembly: AssemblyVersion(DevZapusk.Versiya.Nomer)]
[assembly: AssemblyFileVersion(DevZapusk.Versiya.Nomer)]

namespace DevZapusk
{
    // Номер релиза - только здесь: из него заголовок окна и свойства exe.
    static class Versiya { public const string Nomer = "1.3.3"; public const string Imya = "ИИ-Агент oblako.tech релиз " + Nomer; public static string Okno { get { return Brend.Imya + " релиз " + Nomer; } } }

    class Baza
    {
        public string Name = "", Connect = "", Id = "", Version = "", App = "", AddParams = "", Arch = "";   // Arch - AppArch из списка 1С: x86, x86_64, x86_prt, x86_64_prt
        // SQL-база (своя запись программы, не из списка 1С)
        public string Dbms = "", DbServer = "", DbName = "", DbUser = "";
        public bool IsSql { get { return Dbms != ""; } }
        public string FilePath { get {
            var m = Regex.Match(Connect, "File=\"([^\"]+)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null; } }
        public bool CanServe { get { return IsSql || FilePath != null; } }
        public string Key { get {
            string s = IsSql ? "sql_" + DbServer + "_" + DbName : (Id != "" ? Id : Name);
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) && c < 128 ? c : '_');
            return sb.ToString(); } }
    }

    class Porty
    {
        public int K, Http, Reg, RangeLo, RangeHi, Debug, Monitor;
        public static Porty For(int k)
        {
            return new Porty { K = k, Http = 18300 + k, Reg = 19500 + k * 40, RangeLo = 19501 + k * 40, RangeHi = 19530 + k * 40, Debug = 18400 + k, Monitor = 18450 + k };
        }
        public int[] All() { var l = new List<int> { Http, Reg, Debug, Monitor }; for (int p = RangeLo; p <= RangeHi; p++) l.Add(p); return l.ToArray(); }
    }

    // Файл базы уже открыт другой программой 1С. Server - PID чужого ibsrv, который его держит (0 - не ibsrv).
    class Zanyato : Exception
    {
        public int Server;
        public Zanyato(string s, int server) : base(s) { Server = server; }
    }

    // Кто держит файл открытым (Windows Restart Manager, права администратора не нужны).
    static class Kto
    {
        [StructLayout(LayoutKind.Sequential)] struct Proc { public int Pid; public System.Runtime.InteropServices.ComTypes.FILETIME Start; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Info { public Proc P; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string App; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Svc; public int Type; public uint Status; public uint Session; [MarshalAs(UnmanagedType.Bool)] public bool Restart; }
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint h, int flags, StringBuilder key);
        [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint h);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint h, uint n, string[] files, uint a, IntPtr apps, uint sv, IntPtr svcs);
        [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint h, out uint need, ref uint n, [In, Out] Info[] info, ref uint reason);

        // Только программы 1С и веб-сервер: антивирус или копирование запуску не мешают.
        public static List<Process> Derzhit(string file)
        {
            var res = new List<Process>(); uint h;
            try
            {
                if (RmStartSession(out h, 0, new StringBuilder(64)) != 0) return res;
                try
                {
                    if (RmRegisterResources(h, 1, new[] { file }, 0, IntPtr.Zero, 0, IntPtr.Zero) != 0) return res;
                    uint need, n = 64, why = 0; var l = new Info[64];
                    if (RmGetList(h, out need, ref n, l, ref why) != 0) return res;
                    for (int i = 0; i < n; i++)
                        try { var p = Process.GetProcessById(l[i].P.Pid); if (Regex.IsMatch(p.ProcessName, "^(ibsrv|ibcmd|1cv8|rphost|w3wp|httpd|webinst)", RegexOptions.IgnoreCase)) res.Add(p); } catch { }
                }
                finally { RmEndSession(h); }
            }
            catch { }
            return res;
        }
    }

    static class Core
    {
        public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevZapusk1C");
        public static readonly string V8i = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"1C\1CEStart\ibases.v8i");
        public static readonly string SqlList = Path.Combine(Home, "sql-bazy.txt");
        public static readonly string Log = Path.Combine(Home, "zhurnal.txt");

        // Для отчёта об ошибке: строки журнала с запуска программы и все базы, которые она видела (их имена в отчёте закрываем).
        static readonly List<string> seans = new List<string>();
        public static readonly List<Baza> Videli = new List<Baza>();
        public static string Seans(int strok) { lock (seans) return string.Join("\r\n", seans.Skip(Math.Max(0, seans.Count - strok))); }

        public static void Zhurnal(string s)
        {
            lock (seans) { seans.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + s); if (seans.Count > 400) seans.RemoveRange(0, 200); }
            try { Directory.CreateDirectory(Home); File.AppendAllText(Log, DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + "  " + s + "\r\n", Encoding.UTF8); } catch { }
        }

        // Распаковывает встроенный zip-инструмент в %LOCALAPPDATA% и возвращает путь к его exe (GPL-утилита живёт отдельным процессом, в ядро не линкуется).
        // Возвращает null, если инструмент в сборку не встроен. Распаковка одна на версию.
        static readonly object instrLock = new object();
        public static string Instrument(string resZip, string mainExe)
        {
            lock (instrLock)
            {
                string baseDir = Path.Combine(Home, "instrumenty", resZip), exe = Path.Combine(baseDir, mainExe), vf = Path.Combine(baseDir, "_v.txt");
                if (File.Exists(exe) && File.Exists(vf) && File.ReadAllText(vf) == Versiya.Nomer) return exe;
                if (Directory.Exists(baseDir)) try { Directory.Delete(baseDir, true); } catch { }
                Directory.CreateDirectory(baseDir);
                string tmpZip = Path.Combine(Path.GetTempPath(), resZip + "." + Guid.NewGuid().ToString("N") + ".tmp");
                using (var st = typeof(Core).Assembly.GetManifestResourceStream(resZip))
                {
                    if (st == null) return null;
                    using (var fs = File.Create(tmpZip)) st.CopyTo(fs);
                }
                try { System.IO.Compression.ZipFile.ExtractToDirectory(tmpZip, baseDir); }
                finally { try { File.Delete(tmpZip); } catch { } }
                File.WriteAllText(vf, Versiya.Nomer);
                return File.Exists(exe) ? exe : null;
            }
        }

        static string ReadShared(string f)
        {
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs, Encoding.UTF8)) return sr.ReadToEnd();
        }

        // ---------- список баз ----------
        public static List<Baza> ReadBases()
        {
            var res = new List<Baza>();
            if (File.Exists(V8i))
            {
                Baza cur = null;
                foreach (var raw in File.ReadAllLines(V8i, Encoding.UTF8))
                {
                    var line = raw.Trim().TrimStart('\uFEFF');
                    if (line.StartsWith("[") && line.EndsWith("]")) { cur = new Baza { Name = line.Substring(1, line.Length - 2) }; res.Add(cur); continue; }
                    if (cur == null) continue;
                    int i = line.IndexOf('='); if (i <= 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    if (k == "Connect") cur.Connect = v;
                    else if (k == "ID") cur.Id = v;
                    else if (k == "Version") cur.Version = v;
                    else if (k == "App") cur.App = v;
                    else if (k == "AppArch") cur.Arch = v;
                    else if (k == "AdditionalParameters") cur.AddParams = v;
                }
                res = res.Where(b => b.Connect != "").ToList();
            }
            if (File.Exists(SqlList))
                foreach (var line in File.ReadAllLines(SqlList, Encoding.UTF8))
                {
                    var p = line.Split('|');
                    if (p.Length < 5 || line.StartsWith("#")) continue;
                    res.Add(new Baza { Name = p[0], Dbms = p[1], DbServer = p[2], DbName = p[3], DbUser = p[4], Version = p.Length > 5 ? p[5] : "",
                        AddParams = p.Length > 6 ? p[6] : "", Arch = p.Length > 7 ? p[7] : "", Connect = "SQL: " + p[1] + " " + p[2] + " / " + p[3] + " (пользователь СУБД " + p[4] + ")" });
                }
            lock (Videli) foreach (var b in res) if (!Videli.Any(x => x.Name == b.Name && x.Connect == b.Connect)) Videli.Add(b);
            return res;
        }

        // Время изменения списков баз: окно перечитывает список, если его поменяли снаружи (1С, другая программа).
        public static DateTime ListStamp()
        {
            DateTime a = File.Exists(V8i) ? File.GetLastWriteTimeUtc(V8i) : DateTime.MinValue, b = File.Exists(SqlList) ? File.GetLastWriteTimeUtc(SqlList) : DateTime.MinValue;
            return a > b ? a : b;
        }

        public static void AddFileBase(Baza b)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(V8i));
            Backup(V8i);
            var rnd = new Random();
            var sb = new StringBuilder();
            sb.Append("[" + b.Name + "]\r\nConnect=" + b.Connect + "\r\nID=" + Guid.NewGuid() + "\r\n");
            sb.Append("OrderInList=" + (40000 + rnd.Next(9999)) + "\r\nFolder=/\r\nOrderInTree=" + (40000 + rnd.Next(9999)) + "\r\nExternal=0\r\nClientConnectionSpeed=Normal\r\nApp=" + (b.App == "" ? "Auto" : b.App) + "\r\nWA=1\r\n");
            if (b.Arch != "") sb.Append("AppArch=" + b.Arch + "\r\n");
            if (b.Version != "") sb.Append("Version=" + b.Version + "\r\n");
            if (b.AddParams != "") sb.Append("AdditionalParameters=" + b.AddParams + "\r\n");
            string old = File.Exists(V8i) ? File.ReadAllText(V8i, Encoding.UTF8) : "";
            if (old.Length > 0 && !old.EndsWith("\n")) old += "\r\n";
            File.WriteAllText(V8i, old + sb.ToString(), new UTF8Encoding(true));
            Zhurnal("Добавлена файловая база " + b.Name + " = " + b.FilePath);
        }

        static string SqlLine(Baza b) { return string.Join("|", new[] { b.Name, b.Dbms, b.DbServer, b.DbName, b.DbUser, b.Version, b.AddParams }) + (b.Arch != "" ? "|" + b.Arch : ""); }

        public static void AddSqlBase(Baza b)
        {
            Directory.CreateDirectory(Home);
            File.AppendAllText(SqlList, SqlLine(b) + "\r\n", Encoding.UTF8);
            Zhurnal("Добавлена SQL-база " + b.Name + " = " + b.Dbms + " " + b.DbServer + "/" + b.DbName);
        }

        // ---------- правка и удаление (перед правкой - копия файла списка) ----------
        static void Backup(string f) { if (File.Exists(f)) File.Copy(f, f + ".bak_devzapusk_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")); }
        static bool IsHeader(string s) { s = s.Trim().TrimStart('﻿'); return s.StartsWith("[") && s.EndsWith("]"); }

        // Секция базы в ibases.v8i: заголовок [Имя] и тот же ID. Возвращает [начало, конец) строк или null.
        static int[] FindSection(List<string> lines, Baza b)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Trim().TrimStart('﻿') != "[" + b.Name + "]") continue;
                int j = i + 1; string id = "";
                for (; j < lines.Count && !IsHeader(lines[j]); j++) if (lines[j].StartsWith("ID=")) id = lines[j].Substring(3).Trim();
                if (b.Id == "" || id == b.Id) return new[] { i, j };
            }
            return null;
        }

        // nw == null - удалить базу из списка. Файлы самой базы не трогаем.
        public static void SaveBase(Baza old, Baza nw)
        {
            if (old.IsSql)
            {
                var sl = File.ReadAllLines(SqlList, Encoding.UTF8).ToList();
                int at = sl.FindIndex(l => l == SqlLine(old));
                if (at < 0) throw new Exception("Базы «" + old.Name + "» уже нет в списке. Нажмите F5.");
                Backup(SqlList);
                if (nw == null) sl.RemoveAt(at); else sl[at] = SqlLine(nw);
                File.WriteAllLines(SqlList, sl, new UTF8Encoding(true));
            }
            else
            {
                var lines = File.ReadAllLines(V8i, Encoding.UTF8).ToList();
                var r = FindSection(lines, old);
                if (r == null) throw new Exception("Базы «" + old.Name + "» уже нет в списке 1С. Нажмите F5.");
                Backup(V8i);
                if (nw == null) lines.RemoveRange(r[0], r[1] - r[0]);
                else
                {
                    lines[r[0]] = "[" + nw.Name + "]";
                    int end = r[1];
                    var vals = new[] { new[] { "Connect", nw.Connect }, new[] { "Version", nw.Version }, new[] { "App", nw.App == "" ? "Auto" : nw.App }, new[] { "AppArch", nw.Arch }, new[] { "AdditionalParameters", nw.AddParams } };
                    foreach (var kv in vals)
                    {
                        int at = -1;
                        for (int i = r[0] + 1; i < end; i++) if (lines[i].StartsWith(kv[0] + "=")) { at = i; break; }
                        if (at >= 0) { if (kv[1] == "") { lines.RemoveAt(at); end--; } else lines[at] = kv[0] + "=" + kv[1]; }
                        else if (kv[1] != "") { lines.Insert(r[0] + 1, kv[0] + "=" + kv[1]); end++; }
                    }
                }
                File.WriteAllLines(V8i, lines, new UTF8Encoding(true));
            }
            Zhurnal((nw == null ? "Удалена из списка: " : "Изменена: ") + old.Name + (nw == null ? "" : " -> " + nw.Name + " | " + nw.Connect + " | " + nw.Version + " | " + nw.App + " | " + Mask(nw.AddParams)));
        }

        // ---------- платформы 1С (только 64 бита) ----------
        public static int[] ParseVer(string s)
        {
            return Regex.Matches(s, @"\d+").Cast<Match>().Select(m => int.Parse(m.Value)).ToArray();
        }
        public static int Cmp(int[] a, int[] b) { for (int i = 0; i < Math.Max(a.Length, b.Length); i++) { int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0; if (x != y) return x.CompareTo(y); } return 0; }

        // 1С берём только отсюда: C:\Program Files\1cv8, 64 бита. Koren86 нужен, чтобы подсказать: «стоит 32-битная, в ней нет ibsrv».
        public static readonly string Koren = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "1cv8");
        static readonly string Koren86 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "1cv8");
        public static List<string> Platforms() { return Platforms(!Opcii.BezIbsrv); } // без ibsrv подходит любая 1С
        // Почему нет ни одной подходящей платформы: 1С нет совсем, 32-битная (в ней нет ibsrv) или без компонента сервера.
        public static string PochemuNet()
        {
            var est = Platforms(false);
            if (est.Count == 0) return "1С на этом компьютере не найдена.\r\n\r\nПоставьте 64-битную 1С 8.3.14 или новее. При установке включите «1С:Предприятие» и «Сервер 1С:Предприятия».";
            string n = Path.GetFileName(est[0]);
            if (!Environment.Is64BitOperatingSystem) return "Windows здесь 32-битная, а в 32-битной 1С нет автономного сервера ibsrv.exe.\r\n\r\nНужны 64-битная Windows и 64-битная 1С.";
            return Is32(est[0])
                ? "Стоит 32-битная 1С " + n + ". В ней нет автономного сервера ibsrv.exe.\r\n\r\nПоставьте рядом 64-битную 1С " + n + ". При установке включите «1С:Предприятие» и «Сервер 1С:Предприятия». 32-битную удалять не нужно."
                : "1С " + n + " стоит без автономного сервера ibsrv.exe.\r\n\r\nЗапустите установщик этой 1С ещё раз, выберите «Изменить» и включите «Сервер 1С:Предприятия».";
        }
        // sServerom: true - только 64-битные, для которых есть ibsrv; false - любые с тонким клиентом (для подсказки и значков).
        public static List<string> Platforms(bool sServerom)
        {
            var roots = new[] { Koren, Koren86 };
            var l = new List<string>();
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var d in Directory.GetDirectories(root))
                    if (File.Exists(Path.Combine(d, @"bin\1cv8c.exe")) && !l.Contains(d, StringComparer.OrdinalIgnoreCase)) l.Add(d);
            }
            if (sServerom) l = l.Where(d => !Is32(d) && ServerDir(d, l) != null).ToList();
            // сначала новее; при равной версии - 64 бита
            l.Sort((a, b) => { int c = -Cmp(ParseVer(Path.GetFileName(a)), ParseVer(Path.GetFileName(b))); return c != 0 ? c : Is32(a).CompareTo(Is32(b)); });
            return l;
        }
        // Папка с ibsrv для платформы: своя или другая папка того же релиза.
        static string ServerDir(string platform, List<string> all)
        {
            Func<string, bool> has = d => d.StartsWith(Koren + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(d, @"bin\ibsrv.exe"));
            if (has(platform)) return platform;
            var same = all.Where(d => has(d) && Cmp(Ver(d), Ver(platform)) == 0).ToList();
            return same.FirstOrDefault(d => Path.GetFileName(d).Equals(Path.GetFileName(platform), StringComparison.OrdinalIgnoreCase)) ?? same.FirstOrDefault();
        }
        public static string ServerExe(string platform)
        {
            var root = Path.GetDirectoryName(platform); var all = Directory.Exists(root) ? Directory.GetDirectories(root).ToList() : new List<string>();
            return Path.Combine(ServerDir(platform, all) ?? platform, @"bin\ibsrv.exe");
        }
        public static bool Is32(string platform) { return platform.IndexOf("(x86)", StringComparison.OrdinalIgnoreCase) >= 0; }
        public static string Title(string platform) { return Path.GetFileName(platform); }
        public static int[] Ver(string platform) { return ParseVer(Path.GetFileName(platform)); }

        // Платформа для базы, всегда 64 бита. rel - выбор в главном окне (пусто - как у базы). null - подходящей нет.
        // Разрядность из списка 1С (AppArch) не смотрим: ibsrv бывает только 64-битный.
        public static string PickPlatform(Baza b, string rel)
        {
            IEnumerable<string> q = Platforms();
            if (!string.IsNullOrEmpty(rel)) q = q.Where(p => Path.GetFileName(p).Equals(rel, StringComparison.OrdinalIgnoreCase));
            else if (!string.IsNullOrEmpty(b.Version))
            {
                var want = ParseVer(b.Version);
                q = q.Where(p => { var v = Ver(p); return want.Length <= v.Length && !want.Where((x, i) => v[i] != x).Any(); });
            }
            return q.FirstOrDefault();
        }

        // ---------- порты и сервер ----------
        public static string BaseDir(Baza b) { return Path.Combine(Home, "bazy", b.Key); }
        public static string DataDir(Baza b) { return Path.Combine(BaseDir(b), "srv"); }
        static HashSet<int> Busy() { return new HashSet<int>(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port)); }

        static HashSet<int> TakenK(Baza except)
        {
            var s = new HashSet<int>();
            var root = Path.Combine(Home, "bazy");
            if (!Directory.Exists(root)) return s;
            foreach (var d in Directory.GetDirectories(root))
            {
                if (except != null && Path.GetFileName(d) == except.Key) continue;
                var f = Path.Combine(d, "k.txt");
                int k; if (File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out k)) s.Add(k);
            }
            return s;
        }

        public static Porty GetPorts(Baza b, bool allocate)
        {
            var f = Path.Combine(BaseDir(b), "k.txt");
            int k;
            if (File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out k))
            {
                var p = Porty.For(k);
                if (!allocate || IsRunning(b) || !p.All().Any(x => Busy().Contains(x))) return p;
            }
            if (!allocate) return null;
            var busy = Busy(); var taken = TakenK(b);
            for (int i = 0; i < 50; i++)
            {
                if (taken.Contains(i)) continue;
                var p = Porty.For(i);
                if (p.All().Any(x => busy.Contains(x))) continue;
                Directory.CreateDirectory(BaseDir(b));
                File.WriteAllText(f, i.ToString());
                return p;
            }
            throw new Exception("Нет свободных портов для сервера базы (проверено 50 наборов).");
        }

        public static int ServerPid(Baza b)
        {
            try
            {
                var f = Path.Combine(DataDir(b), "lock.pid");
                if (!File.Exists(f)) return 0;
                int pid; if (!int.TryParse(ReadShared(f).Trim(), out pid)) return 0;
                var p = Process.GetProcessById(pid);
                return p.ProcessName.Equals("ibsrv", StringComparison.OrdinalIgnoreCase) ? pid : 0;
            }
            catch { return 0; }
        }
        public static bool IsRunning(Baza b) { return ServerPid(b) != 0; }
        public static string IbName(Porty p) { return "dev" + p.K; }
        public static string RunningPlatform(Baza b)
        {
            var f = Path.Combine(BaseDir(b), "platforma.txt");
            if (IsRunning(b) && File.Exists(f)) { var p = File.ReadAllText(f).Trim(); if (Directory.Exists(p)) return p; }
            return null;
        }

        public static bool Ready(Porty p)
        {
            try
            {
                var rq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + p.Http + "/");
                rq.Timeout = 3000; rq.Proxy = null;
                using (var rs = (HttpWebResponse)rq.GetResponse()) return (int)rs.StatusCode < 500;
            }
            catch (WebException e) { var r = e.Response as HttpWebResponse; return r != null && (int)r.StatusCode == 401; }
            catch { return false; }
        }

        static string Args(Baza b, Porty p, string platform, bool full)
        {
            var a = new StringBuilder();
            if (b.IsSql)
                a.Append("--dbms=" + b.Dbms + " --db-server=\"" + b.DbServer + "\" --db-name=\"" + b.DbName + "\" --db-user=\"" + b.DbUser + "\" --request-db-pwd");
            else
                a.Append("--db-path=\"" + b.FilePath + "\"");
            a.Append(" --data=\"" + DataDir(b) + "\" --name=" + IbName(p) + " --address=" + (Set.Otkryt(b) ? "any" : "localhost") + " --port=" + p.Http);
            // Прямое подключение (Конфигуратор) есть с 8.3.23. Старый ibsrv этих ключей не знает: в документации 8.3.14 их нет.
            if (full || DesignerDirect(platform)) a.Append(" --direct-regport=" + p.Reg + " --direct-range=" + p.RangeLo + ":" + p.RangeHi);
            // --schedule-jobs=deny НЕ ставим: типовые (БСП) при входе ждут фоновое задание и клиент висит на заставке (проверено 22.12.2026).
            // Защита копии - окно БСП «Это копия», оно само отключает обмены и почту.
            if (full) a.Append(" --disable-ssh-gate --debug=http --debug-port=" + p.Debug + " --monitor-port=" + p.Monitor);
            return a.ToString();
        }

        // Файл базы на месте и его не держит другая программа 1С. Иначе - понятная ошибка до запуска сервера.
        public static void Svobodna(Baza b)
        {
            string f = Path.Combine(b.FilePath, "1Cv8.1CD");
            if (!File.Exists(f)) throw new Exception("В папке базы нет файла 1Cv8.1CD: " + b.FilePath + "\r\n\r\nПроверьте папку кнопкой «Изменить...».");
            int svoj = ServerPid(b);
            var l = Kto.Derzhit(f).Where(p => p.Id != svoj).ToList();
            if (l.Count == 0)
            {
                // Держит не 1С или файл открыт на другом компьютере. ibsrv заметил бы это не сразу, уже ответив по HTTP.
                for (int i = 0; svoj == 0 && i < 4; i++)
                    try { using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return; }
                    catch (IOException ex)
                    {
                        int kod = Marshal.GetHRForException(ex) & 0xFFFF;
                        if (kod != 32 && kod != 33) return;
                        if (i == 3) { Zhurnal("Файл базы занят: " + b.Name); throw new Zanyato("Файл базы «" + b.Name + "» занят другой программой или открыт на другом компьютере.", 0); }
                        Thread.Sleep(400);
                    }
                    catch (UnauthorizedAccessException) { return; }
                return;
            }
            string kto = string.Join(", ", l.Select(p => { string t = ""; try { t = " с " + p.StartTime.ToString("dd.MM HH:mm"); } catch { } return p.ProcessName + ".exe (PID " + p.Id + t + ")"; }));
            var srv = l.FirstOrDefault(p => p.ProcessName.Equals("ibsrv", StringComparison.OrdinalIgnoreCase));
            Zhurnal("База занята: " + b.Name + " | " + kto);
            throw new Zanyato("Базу «" + b.Name + "» уже открыла другая программа: " + kto + ".", srv != null && l.Count == 1 ? srv.Id : 0);
        }
        static string Fatal(Baza b)
        {
            string f = Path.Combine(BaseDir(b), "ibsrv.log");
            if (!File.Exists(f)) return null;
            var l = Otchet.Hvost(f, 40).Replace("\r", "").Split('\n').Where(x => x.StartsWith("[FATAL]")).Select(x => x.Substring(7).Trim()).ToArray();
            return l.Length == 0 ? null : string.Join("\r\n", l);
        }

        // Запуск ibsrv; возвращает порты, когда сервер открыл базу и отвечает по HTTP.
        public static Porty StartServer(Baza b, string platform, Action<string> status, Func<string> askPassword)
        {
            if (!b.CanServe) throw new Exception("Эта база подключена к кластеру 1С (" + b.Connect + "). Откройте её обычной 1С или добавьте как SQL-базу.");
            if (!b.IsSql && !Directory.Exists(b.FilePath)) throw new Exception("Нет папки базы: " + b.FilePath);
            if (platform == null) throw new Exception("Не установлена подходящая платформа 1С. Версия базы: " + (b.Version == "" ? "любая" : b.Version) + ".");
            if (Cmp(Ver(platform), new[] { 8, 3, 14 }) < 0) throw new Exception("Автономный сервер есть в 1С с версии 8.3.14. Выбрана " + Path.GetFileName(platform) + ".");
            var p = GetPorts(b, true);
            if (IsRunning(b))
            {
                if (Ready(p)) return p;
                status("Сервер базы уже запускается, жду...");
            }
            else
            {
                if (!b.IsSql) Svobodna(b);
                string pwd = null;
                if (b.IsSql) { pwd = askPassword(); if (pwd == null) throw new OperationCanceledException(); }
                bool started = false; string tail = "";
                foreach (bool full in new[] { true, false })
                {
                    string ibsrv = ServerExe(platform);
                    Directory.CreateDirectory(DataDir(b));
                    string log = Path.Combine(BaseDir(b), "ibsrv.log");
                    string args = Args(b, p, platform, full);
                    var psi = new ProcessStartInfo("cmd.exe", "/c \"\"" + ibsrv + "\" " + args + " > \"" + log + "\" 2>&1\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WorkingDirectory = BaseDir(b);
                    psi.RedirectStandardInput = b.IsSql;
                    Zhurnal("Старт сервера: " + b.Name + " | " + Title(platform) + " | " + args);
                    status("Запускаю сервер базы (" + Title(platform) + ")...");
                    var cmd = Process.Start(psi);
                    if (b.IsSql) { cmd.StandardInput.WriteLine(pwd); cmd.StandardInput.Close(); }
                    File.WriteAllText(Path.Combine(BaseDir(b), "platforma.txt"), platform);
                    for (int i = 0; i < 40 && !IsRunning(b) && !cmd.HasExited; i++) Thread.Sleep(500);
                    if (IsRunning(b) || !cmd.HasExited) { started = true; break; }
                    tail = Otchet.Hvost(log, 8);
                    Zhurnal("Сервер не поднялся (" + (full ? "полные" : "простые") + " параметры): " + tail.Replace("\r\n", " / "));
                }
                if (!started)
                    throw new Exception("Сервер базы не запустился." + (b.IsSql ? " Проверьте сервер СУБД, имя базы, пользователя и пароль, и лицензию разработчика." : " Возможно, база открыта в обычной 1С - закройте её.") + "\r\n\r\n" + tail);
            }
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 180)
            {
                // ibsrv отвечает по HTTP раньше, чем открыл базу. Поэтому ответа мало: смотрим его журнал и ждём, что он не закрылся.
                string fatal = Fatal(b);
                if (fatal == null && Ready(p)) { Thread.Sleep(1500); fatal = Fatal(b); if (fatal == null && IsRunning(b)) { Zhurnal("Сервер готов: " + b.Name + " порт " + p.Http); return p; } }
                if (fatal != null)
                {
                    if (!b.IsSql) Svobodna(b);
                    throw new Exception("Сервер базы не смог её открыть.\r\n\r\n" + fatal + (fatal.IndexOf("блокировки", StringComparison.OrdinalIgnoreCase) >= 0 ? "\r\n\r\nБаза открыта в другой программе или на другом компьютере. Закройте её там и попробуйте снова." : ""));
                }
                if (!IsRunning(b) && sw.Elapsed.TotalSeconds > 20) throw new Exception("Сервер базы остановился при запуске. Журнал сервера: " + Path.Combine(BaseDir(b), "ibsrv.log"));
                status("Сервер загружает базу... " + (int)sw.Elapsed.TotalSeconds + " с");
                Thread.Sleep(1500);
            }
            throw new Exception("Сервер базы не ответил за 3 минуты.");
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr h, bool add);
        [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint ev, uint group);
        static readonly object ConsoleLock = new object();

        static bool CtrlC(Process pr, int zhdat)
        {
            bool soft = false;
            lock (ConsoleLock)
            {
                FreeConsole();
                if (AttachConsole((uint)pr.Id))
                {
                    SetConsoleCtrlHandler(IntPtr.Zero, true);
                    soft = GenerateConsoleCtrlEvent(0, 0);
                    Thread.Sleep(500);
                    FreeConsole();
                }
            }
            bool ok = pr.WaitForExit(soft ? zhdat : 0);
            lock (ConsoleLock) SetConsoleCtrlHandler(IntPtr.Zero, false);
            return ok;
        }
        // Чужой ibsrv (не из этой программы) просим закрыться, но силой не завершаем.
        public static bool StopChuzhoj(int pid)
        {
            Process pr; try { pr = Process.GetProcessById(pid); } catch { return true; }
            bool ok = CtrlC(pr, 60000);
            Zhurnal("Другой сервер ibsrv, PID " + pid + (ok ? ": остановлен" : ": не остановился"));
            return ok;
        }

        // Штатная остановка: Ctrl+C в консоль ibsrv (как просит сам сервер), через 20 с - принудительно.
        public static bool StopServer(Baza b)
        {
            int pid = ServerPid(b);
            if (pid == 0) return true;
            Process pr; try { pr = Process.GetProcessById(pid); } catch { return true; }
            bool ok = CtrlC(pr, 20000);
            // Сервер уже написал «stopped» (база закрыта), но процесс ещё дочищает сеансы, например после убитого клиента. Ждём ещё 40 с.
            bool closed = false;
            try { closed = ReadShared(Path.Combine(BaseDir(b), "ibsrv.log")).Contains("Server stopped"); } catch { }
            if (!ok && closed) ok = pr.WaitForExit(40000);
            if (ok) { Zhurnal("Сервер остановлен штатно: " + b.Name); return true; }
            try { pr.Kill(); pr.WaitForExit(5000); } catch { }
            Zhurnal(closed ? "Сервер закрыл базу штатно, процесс завершён принудительно: " + b.Name : "Сервер остановлен принудительно: " + b.Name);
            return closed;
        }

        public static bool DesignerDirect(string platform) { return Cmp(Ver(platform), new[] { 8, 3, 23 }) >= 0; }

        // Пароль из параметров (/P...) в журнал не пишем.
        public static string Mask(string s) { return Regex.Replace(s ?? "", "(/P)\\s*(\"[^\"]*\"|\\S+)", "$1 ***", RegexOptions.IgnoreCase); }

        // Веб-клиент в браузере. url - навигационная ссылка e1cib/...: так 1С открывает её надёжно (проверено 22.12.2026,
        // тонкий клиент с /URL ссылку не открыл). Пользователь берётся из /N параметров базы, пароль в адрес не кладём.
        public static void OpenWeb(Baza b, Porty p, string url)
        {
            var m = Regex.Match(b.AddParams ?? "", "/N\\s*(\"([^\"]*)\"|(\\S+))", RegexOptions.IgnoreCase);
            string user = m.Success ? (m.Groups[2].Success && m.Groups[2].Value != "" ? m.Groups[2].Value : m.Groups[3].Value) : "";
            string web = "http://127.0.0.1:" + p.Http + "/ru_RU/" + (user != "" ? "?N=" + Uri.EscapeDataString(user) : "") + (url != null ? "#" + url : "");
            Zhurnal("Веб-клиент: " + b.Name + " | " + web);
            Process.Start(web);
        }

        // url - навигационная ссылка e1cib/... (кнопка «Перейти по ссылке»), открывается в веб-клиенте.
        public static void RunClient(Baza b, string platform, Porty p, bool designer, string url = null)
        {
            string bin = Path.Combine(platform, "bin");
            string exe, args;
            if (!designer && (url != null || b.App.Equals("WebClient", StringComparison.OrdinalIgnoreCase))) { OpenWeb(b, p, url); return; }
            if (designer)
            {
                exe = Path.Combine(bin, "1cv8.exe");
                args = "DESIGNER /S\"127.0.0.1:" + p.Reg + "\\" + IbName(p) + "\"";
            }
            else
            {
                // Толстый клиент с автономным сервером не работает (документация 1С 8.3.14, глава 7.2; проверено 23.12.2026) - всегда тонкий.
                exe = Path.Combine(bin, "1cv8c.exe");
                args = "ENTERPRISE /WS\"http://127.0.0.1:" + p.Http + "\"";
            }
            // Файловой базе через ibsrv своя лицензия на этом ПК не нужна: не ищем её, тогда 1С не показывает окно «Отключить использование локальной лицензии?».
            if (!designer && !b.IsSql && (b.AddParams ?? "").IndexOf("UseHwLicenses", StringComparison.OrdinalIgnoreCase) < 0) args += " /UseHwLicenses-";
            if (!string.IsNullOrEmpty(b.AddParams)) args += " " + b.AddParams;
            Zhurnal((designer ? "Конфигуратор: " : "Предприятие: ") + b.Name + " | " + exe + " " + Mask(args));
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }

        // Режим «без ibsrv» (40734, Михаил, 23.12.2026): обычный запуск 1С, лицензия берётся как всегда. Открывает и базы кластера.
        public static void RunObychno(Baza b, string platform, bool designer)
        {
            string exe = Path.Combine(platform, "bin", designer || b.App.Equals("ThickClient", StringComparison.OrdinalIgnoreCase) ? "1cv8.exe" : "1cv8c.exe");
            string args = (designer ? "DESIGNER" : "ENTERPRISE") + " /IBConnectionString \"" + b.Connect.Replace("\"", "\"\"") + "\"" + (string.IsNullOrEmpty(b.AddParams) ? "" : " " + b.AddParams);
            Zhurnal((designer ? "Конфигуратор" : "Предприятие") + " без ibsrv: " + b.Name + " | " + exe + " " + Mask(b.AddParams ?? "")); // строку подключения в журнал не пишем
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }

        // Конфигуратор напрямую в файловую базу (старые платформы, где нет прямого подключения к ibsrv).
        public static void RunDesignerFile(Baza b, string platform)
        {
            string exe = Path.Combine(platform, @"bin\1cv8.exe");
            string args = "DESIGNER /F\"" + b.FilePath + "\"" + (string.IsNullOrEmpty(b.AddParams) ? "" : " " + b.AddParams);
            Zhurnal("Конфигуратор (файл): " + b.Name + " | " + exe + " " + Mask(args));
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }
    }

    // ---------- окно согласия ----------
    class Soglasie : Form
    {
        public static string Flag { get { return Path.Combine(Core.Home, "soglasie.txt"); } }
        public Soglasie()
        {
            Text = "Только для разработчиков";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(580, 400);
            Font = new Font("Segoe UI", 9.5f); BackColor = Color.White;
            var t = new Label
            {
                Left = 20, Top = 16, Width = 540, Height = 250,
                Text = "Программа открывает базы 1С через автономный сервер ibsrv, который входит в платформу 1С.\r\n\r\n" +
                       "Без лицензии так работают только файловые базы и только до 3 сеансов на базу. SQL-базы требуют лицензию: бесплатную лицензию разработчика (на физлицо, с платформы 8.3.23) или купленную серверную.\r\n\r\n" +
                       "Работать так можно ТОЛЬКО для разработки, отладки и тестов: на копиях и учебных базах. Вести реальный учёт через эту программу нельзя: это нарушает лицензионный договор 1С. За это грозит иск правообладателя, штраф по КоАП 7.12, при крупном ущербе статья 146 УК РФ.\r\n\r\n" +
                       "Ответственность за способ использования несёт тот, кто запускает программу."
            };
            var cb = new CheckBox { Left = 20, Top = 272, Width = 540, Height = 44, Text = "Я разработчик. Использую программу только для разработки и тестов, ответственность беру на себя." };
            var ok = new Button { Text = "Принимаю", Left = 350, Top = 332, Width = 100, Height = 30, Enabled = false, DialogResult = DialogResult.OK };
            var no = new Button { Text = "Выход", Left = 460, Top = 332, Width = 100, Height = 30, DialogResult = DialogResult.Cancel };
            cb.CheckedChanged += (s, e) => ok.Enabled = cb.Checked;
            Controls.AddRange(new Control[] { t, cb, ok, no, Ssylka.Make(20, 372, 540) });
            AcceptButton = ok; CancelButton = no;
        }
    }

    // ---------- подсказка при запуске: без сервера 1С программа не работает ----------
    // 40722 (Михаил, 23.12.2026): ibsrv есть на компьютере - окно при запуске не показываем. Не найден - показываем.
    class Podskazka : Form
    {
        public static bool Nuzhna { get { return Core.Platforms().Count == 0; } }
        public static PictureBox Kart(string imya, int x, int y, int w, int h)
        {
            var p = new PictureBox { Left = x, Top = y, Width = w, Height = h, SizeMode = PictureBoxSizeMode.Zoom };
            using (var s = typeof(Podskazka).Assembly.GetManifestResourceStream(imya)) if (s != null) using (var im = Image.FromStream(s)) p.Image = new Bitmap(im);
            return p;
        }
        public Podskazka()
        {
            var est = Core.Platforms(); bool net = est.Count == 0;
            Text = "Что нужно для работы программы";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(516, 316);
            Font = new Font("Segoe UI", 9f); BackColor = Color.White;
            var z = new Label { Left = 12, Top = 8, Width = 492, Height = 24, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = Color.Firebrick, Text = "Для работы через ibsrv нужен «Сервер 1С:Предприятия»" };
            var t = new Label { Left = 12, Top = 66, Width = 492, Height = 18, Text = "1. Скачайте 64-битную платформу 1С 8.3.14 или новее, строка в красной рамке:" };
            var t2 = new Label { Left = 12, Top = 142, Width = 492, Height = 18, Text = "2. При установке включите «Сервер 1С:Предприятия» и нажмите «Далее»:" };
            var st = new Label { Left = 12, Top = 32, Width = 492, Height = 34, ForeColor = net ? Color.Firebrick : Color.FromArgb(0, 128, 60),
                Text = net ? Core.PochemuNet().Split('\r')[0] + "\r\nИскал ibsrv.exe в папке " + Core.Koren : "На этом компьютере всё есть: 1С " + Core.Title(est[0]) + " с сервером." };
            var sk = new Button { Text = "Скачать 8.3", Left = 168, Top = 275, Width = 124, Height = 32 };
            Ikonki.Na(sk, "strelka"); sk.Click += (s, e) => Ssylka.Otkryt(Ssylka.Skachat83);
            var sk5 = new Button { Text = "Скачать 8.5", Left = 296, Top = 275, Width = 124, Height = 32 };
            Ikonki.Na(sk5, "strelka"); sk5.Click += (s, e) => Ssylka.Otkryt(Ssylka.Skachat85);
            var ok = new Button { Text = "Понятно", Left = 424, Top = 275, Width = 80, Height = 32, DialogResult = DialogResult.OK, UseVisualStyleBackColor = true };
            Controls.AddRange(new Control[] { z, st, t, Kart("skachat.png", 12, 88, 450, 46), t2, Kart("komponent.png", 12, 164, 300, 100), Kart("dalee.png", 340, 192, 114, 45), sk, sk5, ok });
            if (Core.Platforms(false).Count > 0)
            {
                var bez = new Button { Text = "Работать без ibsrv", Left = 12, Top = 275, Width = 150, Height = 32, DialogResult = DialogResult.OK };
                bez.Click += (s, e) => { Opcii.BezIbsrv = true; try { Opcii.Save(); } catch { } };
                Controls.Add(bez);
            }
            AcceptButton = ok; CancelButton = ok; ActiveControl = ok;
        }
    }

    // ---------- лицензии 1С и проверка COM ----------
    // Число рабочих мест программа не пишет: в файле .lic и в ключе HASP оно без утилит 1С не читается. Показываем только то, что видно точно.
    class Licenzii : Form
    {
        readonly Baza b; readonly string platform;
        public static List<string> Fajly()
        {
            Func<Environment.SpecialFolder, string> p = Environment.GetFolderPath;
            var papki = new[] { Path.Combine(p(Environment.SpecialFolder.CommonApplicationData), @"1C\licenses"), Path.Combine(p(Environment.SpecialFolder.CommonApplicationData), @"1C\1cv8\conf"),
                Path.Combine(p(Environment.SpecialFolder.LocalApplicationData), @"1C\1cv8\conf"), Path.Combine(p(Environment.SpecialFolder.ApplicationData), @"1C\1cv8\conf") };
            var l = new List<string>();
            foreach (var d in papki) try { if (Directory.Exists(d)) l.AddRange(Directory.GetFiles(d, "*.lic")); } catch { }
            return l;
        }
        public static int Klyuchej() // ключи HASP в USB; -1 - Windows не ответила
        {
            try { using (var q = new System.Management.ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB\\\\VID_0529%'")) using (var r = q.Get()) return r.Count; }
            catch { return -1; }
        }
        public static string Svodka()
        {
            var f = Fajly(); int k = Klyuchej(); var sb = new StringBuilder();
            sb.AppendLine("Программные лицензии (.lic) на этом компьютере: " + (f.Count == 0 ? "нет" : f.Count.ToString()));
            foreach (var x in f.Take(5)) sb.AppendLine("    " + x + ", от " + File.GetLastWriteTime(x).ToString("dd.MM.yyyy"));
            sb.AppendLine("USB-ключ HASP: " + (k < 0 ? "проверить не удалось" : k == 0 ? "не вставлен" : "вставлен" + (k > 1 ? ", устройств " + k : "")));
            if (f.Count == 0 && k == 0) sb.AppendLine("Лицензию может раздавать другой компьютер или сервер 1С, отсюда её не видно.");
            foreach (var v in new[] { "V83", "V85" }) sb.AppendLine("COM " + v + ": " + (Type.GetTypeFromProgID(v + ".COMConnector") != null ? "зарегистрирован" : "не зарегистрирован"));
            return sb.ToString();
        }
        public Licenzii(Baza b, string platform)
        {
            this.b = b; this.platform = platform;
            Text = "Лицензии 1С"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(620, 372); Font = new Font("Segoe UI", 9.5f); BackColor = Color.White;
            Controls.Add(new TextBox { Left = 12, Top = 12, Width = 596, Height = 150, Multiline = true, ReadOnly = true, BackColor = Color.White, ScrollBars = ScrollBars.Vertical, Text = Svodka(), TabStop = false });
            Controls.Add(new Label { Left = 12, Top = 172, Width = 596, Height = 40, Text = "Проверка базы: базовая или ПРОФ, есть ли доступ по COM (нужен ИИ-агентам и обработкам).\r\nБаза: " + (b == null ? "не выбрана" : b.Name) });
            var u = new TextBox { Left = 130, Top = 218, Width = 200 }; var pw = new TextBox { Left = 130, Top = 248, Width = 200, UseSystemPasswordChar = true };
            var go = new Button { Text = "Проверить COM", Left = 344, Top = 217, Width = 150, Height = 28, Enabled = b != null && !b.IsSql && platform != null };
            var itog = new TextBox { Left = 12, Top = 280, Width = 596, Height = 48, Multiline = true, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, TabStop = false, Text = "Пароль нигде не сохраняется." };
            var ok = new Button { Text = "Закрыть", Left = 508, Top = 334, Width = 100, Height = 28, DialogResult = DialogResult.OK };
            Controls.AddRange(new Control[] { new Label { Left = 12, Top = 221, Width = 116, Text = "Пользователь 1С" }, u, new Label { Left = 12, Top = 251, Width = 116, Text = "Пароль" }, pw, go, itog, ok });
            CancelButton = ok;
            go.Click += (s, e) =>
            {
                if (Core.IsRunning(b)) { itog.Text = "Базу держит сервер ibsrv. Остановите его кнопкой «Остановить сервер» и проверьте снова."; return; }
                string str = b.Connect.TrimEnd(';') + ";" + (u.Text != "" ? "Usr=\"" + u.Text.Replace("\"", "\"\"") + "\";Pwd=\"" + pw.Text.Replace("\"", "\"\"") + "\";" : "");
                go.Enabled = false; itog.Text = "Подключаюсь к базе по COM, до 2 минут...";
                new Thread(() => { string t = Proverit(str, Core.Ver(platform)); try { BeginInvoke(new Action(() => { itog.Text = t; go.Enabled = true; })); } catch (InvalidOperationException) { } }) { IsBackground = true }.Start();
            };
        }
        // COM 1С загружается в процесс, поэтому проверяет отдельная копия программы: упадёт она, а не окно. Строка с паролем идёт через stdin.
        public static string Proverit(string str, int[] ver)
        {
            string prog = (ver.Length > 1 && ver[1] >= 5 ? "V85" : "V83") + ".COMConnector";
            try
            {
                var psi = new ProcessStartInfo(typeof(Licenzii).Assembly.Location, "--com " + prog) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                using (var p = Process.Start(psi))
                {
                    var bb = Encoding.UTF8.GetBytes(str); p.StandardInput.BaseStream.Write(bb, 0, bb.Length); p.StandardInput.Close();
                    var chit = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } return "База не ответила за 2 минуты."; }
                    string t = chit.Result.Trim('\uFEFF', '\r', '\n', ' ');
                    return t != "" ? t : "Проверка оборвалась, код " + p.ExitCode + ".";
                }
            }
            catch (Exception ex) { return "Проверить не удалось: " + ex.Message; }
        }
        public static int ComDochernij(string prog)
        {
            string t; int kod = 1;
            try
            {
                string str; using (var r = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8)) str = r.ReadToEnd();
                var tip = Type.GetTypeFromProgID(prog);
                if (tip == null) t = prog + " не зарегистрирован на этом компьютере. Его регистрирует администратор: regsvr32 comcntr.dll из папки bin платформы.";
                else
                {
                    Func<object, string, BindingFlags, object[], object> v = (o, n, f, a) => o.GetType().InvokeMember(n, f, null, o, a);
                    object c = v(Activator.CreateInstance(tip), "Connect", BindingFlags.InvokeMethod, new object[] { str });
                    object m = v(c, "Metadata", BindingFlags.GetProperty, null);
                    string imya = Convert.ToString(v(m, "Name", BindingFlags.GetProperty, null)), vers = Convert.ToString(v(m, "Version", BindingFlags.GetProperty, null));
                    bool baz = imya.IndexOf("Базовая", StringComparison.OrdinalIgnoreCase) >= 0;
                    t = "COM работает: программы и ИИ-агенты могут читать базу.\r\nКонфигурация: " + (imya == "" ? "пустая" : imya) + (vers == "" ? "" : " " + vers) + (imya == "" ? "" : baz ? ". Она базовая." : ". Она не базовая."); kod = 0;
                }
            }
            catch (Exception ex) { var e = ex; while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; int hr = Marshal.GetHRForException(e); bool dll = e.Message.IndexOf("8007007e", StringComparison.OrdinalIgnoreCase) >= 0 || hr == unchecked((int)0x8007007E);
                t = dll ? prog + " зарегистрирован, но его файла comcntr.dll на месте нет. Администратору: regsvr32 comcntr.dll из папки bin нужной платформы."
                    : "COM не подключился. Ответ 1С: " + e.Message.Trim() + (e.Message.Contains("не обнаружена") ? "" : "\r\nПроверьте имя и пароль. Если они верны: в базовой версии доступа по COM нет, нужна ПРОФ."); }
            using (var o = Console.OpenStandardOutput()) { var bb = Encoding.UTF8.GetBytes(t); o.Write(bb, 0, bb.Length); }
            return kod;
        }
    }

    // ---------- адреса компьютера и доступ по сети (40727, Михаил, 23.12.2026) ----------
    class Adres
    {
        public string Ip, Vid;
        public override string ToString() { return Ip + "  -  " + Vid; }
    }
    static class Set
    {
        // Метка в папке базы: сервер слушает все сетевые карты. Нет метки - только этот компьютер (так по умолчанию).
        static string Flag(Baza b) { return Path.Combine(Core.BaseDir(b), "set.txt"); }
        public static bool Otkryt(Baza b) { return File.Exists(Flag(b)); }
        public static void Zapisat(Baza b, bool otkryt)
        {
            Directory.CreateDirectory(Core.BaseDir(b));
            if (otkryt) File.WriteAllText(Flag(b), "Доступ по сети включён " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"), Encoding.UTF8);
            else if (File.Exists(Flag(b))) File.Delete(Flag(b));
        }
        // Как сервер слушает на самом деле, а не что записано в настройке.
        public static bool SlushaetVse(int port)
        {
            try { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x => x.Port == port && !IPAddress.IsLoopback(x.Address)); }
            catch { return false; }
        }
        public static bool Seryj(IPAddress a) // адрес внутренней сети: из интернета напрямую не виден
        {
            var x = a.GetAddressBytes();
            return x[0] == 10 || x[0] == 127 || (x[0] == 172 && x[1] >= 16 && x[1] <= 31) || (x[0] == 192 && x[1] == 168) || (x[0] == 169 && x[1] == 254) || (x[0] == 100 && x[1] >= 64 && x[1] <= 127);
        }
        static bool Est(string s, params string[] chto) { return chto.Any(c => s.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0); }
        public static string Vid(IPAddress a, string karta, bool? dhcp)
        {
            var x = a.GetAddressBytes();
            string vydan = dhcp == null ? "" : dhcp.Value ? ", выдаёт роутер (DHCP), может смениться" : ", задан вручную";
            if (Est(karta, "Radmin")) return "Radmin VPN, постоянный";
            if (Est(karta, "ZeroTier", "Tailscale", "Hamachi", "WireGuard", "Amnezia", "OpenVPN", "TAP-", "Wintun", "VPN")) return "VPN: " + karta.Split('|')[0].Trim();
            if (Est(karta, "VirtualBox", "VMware", "Hyper-V", "vEthernet", "WSL", "Docker")) return "виртуальная сеть этого компьютера";
            if (x[0] == 100 && x[1] >= 64 && x[1] <= 127) return "внутренний адрес провайдера" + vydan;
            return (Seryj(a) ? "локальный IP" : "выделенный IP на сетевой карте") + vydan;
        }
        // Опрос всех включённых сетевых карт. Первые два - этот компьютер и его имя.
        public static List<Adres> Vse()
        {
            var l = new List<Adres> { new Adres { Ip = "127.0.0.1", Vid = "только этот компьютер" }, new Adres { Ip = Environment.MachineName, Vid = "имя компьютера, для своей сети" } };
            var n = new List<KeyValuePair<int, Adres>>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var pr = ni.GetIPProperties();
                    bool? dhcp = null; try { dhcp = pr.GetIPv4Properties().IsDhcpEnabled; } catch { }
                    foreach (var u in pr.UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        var x = u.Address.GetAddressBytes(); if (x[0] == 169 && x[1] == 254) continue; // карта адреса не получила
                        var a = new Adres { Ip = u.Address.ToString(), Vid = Vid(u.Address, ni.Name + " | " + ni.Description, dhcp) };
                        n.Add(new KeyValuePair<int, Adres>(a.Vid.StartsWith("локальный") ? 0 : a.Vid.StartsWith("выделенный") ? 1 : a.Vid.StartsWith("Radmin") ? 2 : a.Vid.StartsWith("виртуальная") ? 4 : 3, a));
                    }
                }
            }
            catch (Exception ex) { Core.Zhurnal("Опрос сетевых карт: " + ex.Message); }
            l.AddRange(n.OrderBy(k => k.Key).Select(k => k.Value));
            return l;
        }
        // Внешний IP видно только снаружи: спрашиваем сайт. Ничего, кроме самого запроса, не отправляем.
        public static string Vneshnij()
        {
            foreach (var u in new[] { "https://api.ipify.org", "https://ipv4.icanhazip.com", "https://ifconfig.me/ip" })
                try
                {
                    var rq = (HttpWebRequest)WebRequest.Create(u); rq.Timeout = 6000; rq.UserAgent = "curl/8";
                    using (var rs = rq.GetResponse()) using (var r = new StreamReader(rs.GetResponseStream()))
                    {
                        string t = r.ReadToEnd().Trim(); IPAddress a;
                        if (Regex.IsMatch(t, @"^\d{1,3}(\.\d{1,3}){3}$") && IPAddress.TryParse(t, out a)) return t;
                    }
                }
                catch { }
            return null;
        }
        // Статичный ли внешний IP, изнутри узнать нельзя. Помним, с какого дня он один и тот же.
        public static string NeMenyalsya(string ip)
        {
            string f = Path.Combine(Core.Home, "vneshnij-ip.txt"), segodnya = DateTime.Now.ToString("dd.MM.yyyy");
            try
            {
                if (File.Exists(f)) { var t = File.ReadAllText(f).Split('\t'); if (t.Length == 2 && t[0] == ip) return t[1] == segodnya ? "запомнили сегодня" : "не менялся с " + t[1]; if (t.Length == 2) { File.WriteAllText(f, ip + "\t" + segodnya); return "сменился, раньше был " + t[0]; } }
                File.WriteAllText(f, ip + "\t" + segodnya);
            }
            catch { }
            return "запомнили сегодня";
        }
        // Проверка снаружи: наш сервер 16 пробует достучаться до портов этого компьютера из интернета.
        // Чужой адрес указать нельзя - сервер стучит только на того, кто его позвал. Возвращает «порт -> open/refused/timeout».
        public static Dictionary<int, string> Snaruzhi(out string ip, params int[] porty)
        {
            ip = null;
            try
            {
                string u = "https://16.oblako.tech/pc/?port=" + string.Join(",", porty.Select(x => x.ToString()).ToArray());
                var rq = (HttpWebRequest)WebRequest.Create(u); rq.Timeout = 15000; rq.UserAgent = "ibsrv";
                using (var rs = rq.GetResponse()) using (var r = new StreamReader(rs.GetResponseStream()))
                {
                    string t = r.ReadToEnd();
                    var m = Regex.Match(t, "\"ip\":\"([^\"]+)\""); if (m.Success) ip = m.Groups[1].Value;
                    var d = new Dictionary<int, string>();
                    foreach (Match mm in Regex.Matches(t, "\"port\":(\\d+),\"state\":\"([^\"]+)\""))
                        d[int.Parse(mm.Groups[1].Value)] = mm.Groups[2].Value;
                    return d;
                }
            }
            catch { ip = null; return null; }
        }
        // Правило брандмауэра Windows на порты этой базы. Windows спросит разрешение администратора. false - человек отказался.
        public static bool Brandmauer(Porty p, bool otkryt)
        {
            string imya = "ibsrv Запуск 1С " + p.Http, del = "netsh advfirewall firewall delete rule name=\"" + imya + "\"";
            string add = "netsh advfirewall firewall add rule name=\"" + imya + "\" dir=in action=allow protocol=TCP localport=" + p.Http + "," + p.Reg + "," + p.RangeLo + "-" + p.RangeHi;
            try
            {
                using (var c = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + del + (otkryt ? " & " + add : "")) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })) return c.WaitForExit(20000) && (!otkryt || c.ExitCode == 0);
            }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }
    }

    // ---------- окно публикации ----------
    // DialogResult.Retry - человек сменил доступ по сети, сервер базы надо перезапустить.
    class Publikaciya : Form
    {
        readonly ComboBox adr = new ComboBox { Left = 236, Top = 12, Width = 370, DropDownWidth = 560, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label info = new Label { Left = 14, Top = 74, Width = 592, Height = 54, ForeColor = Color.DimGray };
        readonly List<Action> obnovit = new List<Action>();
        readonly bool vse;
        string Host { get { return ((Adres)adr.SelectedItem).Ip; } }
        public Publikaciya(Baza b, Porty p)
        {
            vse = Set.SlushaetVse(p.Http);
            Text = "Публикация: " + b.Name;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(620, 418);
            Font = new Font("Segoe UI", 9.5f); BackColor = Color.White;
            Controls.Add(new Label { Left = 14, Top = 16, Width = 220, Text = "Адрес в ссылках" });
            foreach (var a in Set.Vse()) adr.Items.Add(a);
            // Внешний IP, узнанный раньше, сразу в список - чтобы его было видно без нажатий.
            try { string vf = Path.Combine(Core.Home, "vneshnij-ip.txt"); if (File.Exists(vf)) { var tp = File.ReadAllText(vf).Split('\t'); if (tp.Length == 2 && adr.Items.Cast<Adres>().All(x => x.Ip != tp[0])) adr.Items.Add(new Adres { Ip = tp[0], Vid = "внешний IP (узнан " + tp[1] + ")" }); } } catch { }
            var dostup = new CheckBox { Left = 14, Top = 44, Width = 340, Height = 26, Text = "Доступ с других компьютеров", Checked = vse, AutoCheck = false };
            var vn = new Button { Left = 416, Top = 42, Width = 190, Height = 28, Text = "Доступ из интернета..." };
            Controls.AddRange(new Control[] { adr, dostup, vn, info });
            Func<string> root = () => "http://" + Host + ":" + p.Http;
            var rows = new[] {
                new KeyValuePair<string, Func<string>>("Веб-клиент (браузер)", () => root() + "/ru_RU/"),
                new KeyValuePair<string, Func<string>>("Тонкий клиент «На веб-сервере»", root),
                new KeyValuePair<string, Func<string>>("OData", () => root() + "/odata/standard.odata/"),
                new KeyValuePair<string, Func<string>>("HTTP-сервисы", () => root() + "/hs/<имя сервиса>/"),
                new KeyValuePair<string, Func<string>>("Веб-сервисы", () => root() + "/ws/<имя сервиса>?wsdl"),
                new KeyValuePair<string, Func<string>>("Конфигуратор (с 8.3.23)", () => "Srvr=\"" + Host + ":" + p.Reg + "\";Ref=\"" + Core.IbName(p) + "\";"),
            };
            int y = 132;
            foreach (var r in rows)
            {
                var f = r.Value; bool otkr = r.Key.StartsWith("Веб-клиент") || r.Key.StartsWith("Тонкий") || r.Key == "OData";
                Controls.Add(new Label { Left = 14, Top = y + 4, Width = 220, Text = r.Key });
                var tb = new TextBox { Left = 236, Top = y, Width = 266, ReadOnly = true, BackColor = Color.White }; Controls.Add(tb);
                obnovit.Add(() => tb.Text = f());
                var bc = new Button { Left = 508, Top = y - 1, Width = 98, Height = 26, Text = otkr ? "Открыть" : "Копировать" };
                bc.Click += (s, e) => { if (otkr) Process.Start(f()); else Clipboard.SetText(f()); };
                Controls.Add(bc);
                y += 34;
            }
            Controls.Add(new Label { Left = 14, Top = y + 2, Width = 592, Height = 38, ForeColor = Color.DimGray,
                Text = "Публикует сам сервер базы, IIS и Apache не нужны. OData отвечает, если в базе включён состав OData. HTTPS сервер 1С не умеет: нужен веб-сервер перед ним (nginx, IIS ARR)." });
            var close = new Button { Text = "Закрыть", Left = 506, Top = 380, Width = 100, Height = 28, DialogResult = DialogResult.OK };
            Controls.Add(close); AcceptButton = CancelButton = close;
            adr.SelectedIndexChanged += (s, e) => Pokazat(); adr.SelectedIndex = 0;
            dostup.Click += (s, e) =>
            {
                string t = vse ? "Закрыть доступ с других компьютеров?" : "Открыть базу для других компьютеров?\r\n\r\nЕё увидят все, кто достаёт до этого компьютера по сети. Если у пользователей базы нет паролей, войдёт любой. Связь идёт по HTTP, без шифрования. В интернет без VPN так базу не открывайте.\r\n\r\nWindows спросит разрешение администратора для брандмауэра.";
                if (MessageBox.Show(this, t + "\r\n\r\nСервер базы перезапустится, открытые сеансы закроются. Сначала сохраните работу.", Text, MessageBoxButtons.YesNo, vse ? MessageBoxIcon.Question : MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (!Set.Brandmauer(p, !vse) && !vse) { MessageBox.Show(this, "Правило брандмауэра не добавлено, доступ не открыт.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                Set.Zapisat(b, !vse); DialogResult = DialogResult.Retry;
            };
            vn.Click += (s, e) =>
            {
                using (var d = new ProverkaInterneta(p, vse)) { d.ShowDialog(this); if (d.NajdenIp != null) Vneshnij(d.NajdenIp); }
            };
        }
        void Vneshnij(string ip)
        {
            if (ip == null) { MessageBox.Show(this, "Сайты не ответили. Проверьте интернет.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var est = adr.Items.Cast<Adres>().FirstOrDefault(a => a.Ip == ip);
            if (est == null) { est = new Adres { Ip = ip, Vid = "внешний IP роутера, " + Set.NeMenyalsya(ip) }; adr.Items.Add(est); }
            adr.SelectedItem = est; Pokazat();
        }
        void Pokazat()
        {
            foreach (var a in obnovit) a();
            var v = (Adres)adr.SelectedItem; string t;
            if (v.Ip == "127.0.0.1") t = "Ссылки работают только на этом компьютере.";
            else if (v.Vid.StartsWith("внешний")) t = "Этот IP у роутера или VPN, а не у компьютера. Чтобы войти из интернета, на роутере нужен проброс порта. Статичный ли IP, точно скажет провайдер.";
            else if (v.Vid.StartsWith("выделенный")) t = "Этот IP стоит прямо на сетевой карте: компьютер виден из интернета.";
            else if (v.Vid.StartsWith("Radmin") || v.Vid.StartsWith("VPN")) t = "Ссылки откроются у тех, кто в той же сети VPN.";
            else if (v.Vid.StartsWith("виртуальная")) t = "Ссылки откроются только в виртуальных машинах этого компьютера.";
            else if (v.Vid.StartsWith("имя")) t = "Ссылки откроются в своей сети. Если имя не находится, возьмите локальный IP.";
            else t = "Ссылки откроются в своей локальной сети.";
            bool nado = v.Ip != "127.0.0.1" && !vse;
            info.Text = t + (nado ? "\r\nСейчас сервер отвечает только этому компьютеру. Поставьте галочку «Доступ с других компьютеров»." : "");
            info.ForeColor = nado ? Color.Firebrick : Color.DimGray;
        }
    }

    // ---------- проверка: видно ли базу из интернета ----------
    // Наш сервер 16 пробует достучаться до портов этого компьютера снаружи - так же, как это сделал бы чужой.
    class ProverkaInterneta : Form
    {
        public string NajdenIp;
        readonly Porty p; readonly bool vse;
        readonly Label vnesh = new Label { Left = 14, Top = 90, Width = 562, Height = 38, ForeColor = Color.DimGray };
        readonly Label itog = new Label { Left = 14, Top = 134, Width = 562, Height = 186 };
        readonly Button pr;
        public ProverkaInterneta(Porty porty, bool slushaetVse)
        {
            p = porty; vse = slushaetVse;
            Text = "Доступ из интернета"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(590, 388);
            Font = new Font("Segoe UI", 9.5f); BackColor = Color.White; ShowInTaskbar = false;
            Controls.Add(new Label { Left = 14, Top = 14, Width = 562, Height = 54, ForeColor = Color.DimGray,
                Text = "Проверяем, видно ли эту базу из интернета. Наш сервер снаружи пробует достучаться до вашего компьютера на порты базы - так же, как это сделал бы чужой. Никаких данных базы при этом не передаётся." });
            pr = new Button { Left = 14, Top = 68, Width = 190, Height = 28, Text = "Проверить сейчас" };
            Controls.AddRange(new Control[] { pr, vnesh, itog });
            var close = new Button { Text = "Закрыть", Left = 476, Top = 350, Width = 100, Height = 28, DialogResult = DialogResult.OK };
            Controls.Add(close); AcceptButton = CancelButton = close;
            // Показываем, что помним с прошлого раза, без запроса в сеть.
            string f = Path.Combine(Core.Home, "vneshnij-ip.txt");
            try { if (File.Exists(f)) { var t = File.ReadAllText(f).Split('\t'); if (t.Length == 2) vnesh.Text = "Внешний IP (с прошлой проверки): " + t[0] + ", запомнили " + t[1]; } } catch { }
            if (vnesh.Text == "") vnesh.Text = "Внешний IP пока не узнавали - нажмите «Проверить сейчас».";
            pr.Click += (s, e) =>
            {
                pr.Enabled = false; pr.Text = "Проверяю..."; itog.Text = ""; vnesh.Text = "Спрашиваю сервер...";
                new Thread(() =>
                {
                    string ipVnesh = Set.Vneshnij(), ipSrv; var st = Set.Snaruzhi(out ipSrv, p.Http, p.Reg);
                    try { BeginInvoke(new Action(() => Pokazat(ipVnesh, ipSrv, st))); } catch (InvalidOperationException) { }
                }) { IsBackground = true }.Start();
            };
        }
        static string Sost(Dictionary<int, string> st, int port)
        {
            string v = st != null && st.ContainsKey(port) ? st[port] : null;
            if (v == "open") return "ВИДЕН из интернета";
            if (v == "refused") return "закрыт";
            if (v == "timeout") return "нет ответа (закрыт)";
            return "не проверен";
        }
        void Pokazat(string ipVnesh, string ipSrv, Dictionary<int, string> st)
        {
            pr.Enabled = true; pr.Text = "Проверить ещё раз";
            NajdenIp = ipVnesh;
            if (ipVnesh != null) vnesh.Text = "Внешний IP: " + ipVnesh + " - " + Set.NeMenyalsya(ipVnesh) + ". Статичный ли он, точно скажет провайдер.";
            else vnesh.Text = "Внешний IP узнать не удалось (нет интернета?).";

            bool httpOpen = st != null && st.ContainsKey(p.Http) && st[p.Http] == "open";
            bool regOpen = st != null && st.ContainsKey(p.Reg) && st[p.Reg] == "open";
            var sb = new StringBuilder();
            sb.AppendLine("Веб-клиент и OData (порт " + p.Http + "): " + Sost(st, p.Http));
            sb.AppendLine("Конфигуратор (порт " + p.Reg + "): " + Sost(st, p.Reg));
            sb.AppendLine();
            if (ipSrv != null && ipVnesh != null && ipSrv != ipVnesh)
                sb.AppendLine("⚠ Трафик идёт через VPN или прокси: снаружи вас видно как " + ipSrv + ", а не как " + ipVnesh + ". Проверка не про ваш домашний роутер.\r\n");

            Color c;
            if (st == null) { sb.Append("Не удалось связаться с сервером проверки. Проверьте интернет и попробуйте ещё раз."); c = Color.DimGray; }
            else if (httpOpen || regOpen)
            {
                string kakie = httpOpen && regOpen ? "видны порты " + p.Http + " (веб-клиент, OData) и " + p.Reg + " (Конфигуратор)"
                    : httpOpen ? "виден порт " + p.Http + " (веб-клиент, OData)" : "виден порт " + p.Reg + " (Конфигуратор)";
                sb.Append("⚠ ОПАСНО. Из интернета " + kakie + " - до базы может стучаться кто угодно. Связь по HTTP, без шифрования; пароль можно подбирать перебором.");
                if (regOpen) sb.Append(" Открытый Конфигуратор - это полный доступ к базе.");
                if (!vse) sb.Append("\r\n\r\nПричём сервер этой базы слушает только ваш компьютер - значит на вашем адресе отвечает что-то другое (роутер, другая программа или VPN). Проверьте, что именно там открыто.");
                else sb.Append("\r\n\r\nТак открывать базу в интернет нельзя. Безопасно - только через VPN (одна сеть для своих).");
                c = Color.Firebrick;
            }
            else if (!vse)
            {
                sb.Append("Сейчас сервер базы отвечает только этому компьютеру (галочка «Доступ с других компьютеров» снята). Из интернета в базу не войти - это безопасно.\r\n\r\nЧтобы раздавать базу по сети, сначала включите доступ, потом проверьте проброс здесь.");
                c = Color.Green;
            }
            else
            {
                sb.Append("База открыта в вашей локальной сети, но из интернета порты " + p.Http + " и " + p.Reg + " закрыты: проброса на роутере нет, либо внешний IP «серый» или динамический.\r\n\r\nЧтобы впустить из интернета, нужен проброс порта на роутере - но безопаснее раздавать базу через VPN.");
                c = Color.DarkGreen;
            }
            itog.Text = sb.ToString(); itog.ForeColor = c;
        }
    }

    // ---------- выбрали 1С без ibsrv: что сделать ----------
    class KakDobavit : Form
    {
        public KakDobavit(string platform)
        {
            string n = Path.GetFileName(platform); bool x86 = Core.Is32(platform) || !Environment.Is64BitOperatingSystem;
            Text = "В 1С " + n + " нет ibsrv"; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f); BackColor = Color.White; int h = x86 ? 128 : 330; ClientSize = new Size(612, h);
            var ok = new Button { Text = "Понятно", Left = 520, Top = h - 40, Width = 80, Height = 30, DialogResult = DialogResult.OK };
            Controls.Add(ok); AcceptButton = CancelButton = ok;
            if (x86)
            {
                Controls.Add(new Label { Left = 12, Top = 12, Width = 588, Height = 70, Text = "Это 32-битная 1С. В ней нет автономного сервера ibsrv, кнопка «Изменить» в установщике его не добавит.\r\n\r\nПоставьте 64-битную 1С и при установке включите «Сервер 1С:Предприятия». Эту удалять не нужно." });
                var a = new Button { Text = "Скачать 8.3", Left = 256, Top = h - 40, Width = 124, Height = 30 }; Ikonki.Na(a, "strelka"); a.Click += (s, e) => Ssylka.Otkryt(Ssylka.Skachat83);
                var b = new Button { Text = "Скачать 8.5", Left = 388, Top = h - 40, Width = 124, Height = 30 }; Ikonki.Na(b, "strelka"); b.Click += (s, e) => Ssylka.Otkryt(Ssylka.Skachat85);
                Controls.AddRange(new Control[] { a, b }); return;
            }
            Controls.Add(new Label { Left = 12, Top = 10, Width = 588, Height = 34, Text = "1. Откройте «Приложения» Windows, найдите «1С:Предприятие 8 (x86-64) (" + n.TrimEnd('+') + ")» и нажмите «Изменить»." });
            Controls.Add(new Label { Left = 12, Top = 48, Width = 276, Height = 18, Text = "2. Выберите «Изменить», потом «Далее»:" });
            Controls.Add(new Label { Left = 300, Top = 48, Width = 300, Height = 18, Text = "3. Включите «Сервер 1С:Предприятия», «Далее»:" });
            Controls.Add(Podskazka.Kart("izmenit.png", 12, 68, 276, 210)); Controls.Add(Podskazka.Kart("komponent.png", 300, 68, 300, 100)); Controls.Add(Podskazka.Kart("dalee.png", 300, 176, 114, 45));
            var pr = new Button { Text = "Открыть «Приложения»", Left = 336, Top = h - 40, Width = 176, Height = 30 };
            pr.Click += (s, e) => { try { Process.Start("ms-settings:appsfeatures"); } catch { try { Process.Start("appwiz.cpl"); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); } } };
            Controls.Add(pr);
        }
    }

    // ---------- простые диалоги ----------
    static class Dlg
    {
        public static string Password(IWin32Window owner, string title)
        {
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(380, 120), Font = new Font("Segoe UI", 9.5f) })
            {
                f.Controls.Add(new Label { Left = 14, Top = 14, Width = 350, Text = "Пароль пользователя СУБД (не сохраняется):" });
                var tb = new TextBox { Left = 14, Top = 40, Width = 350, UseSystemPasswordChar = true };
                var ok = new Button { Text = "ОК", Left = 182, Top = 80, Width = 88, DialogResult = DialogResult.OK };
                var no = new Button { Text = "Отмена", Left = 276, Top = 80, Width = 88, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { tb, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                return f.ShowDialog(owner) == DialogResult.OK ? tb.Text : null;
            }
        }

        static Form NewDlg(string title, int w, int h)
        {
            return new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(w, h), Font = new Font("Segoe UI", 9.5f) };
        }

        // Строки «подпись - поле», кнопки ОК/Отмена внизу справа.
        static void Layout(Form f, Control[][] rows, string okText, int labelW)
        {
            int y = 14, fieldW = f.ClientSize.Width - labelW - 28;
            foreach (var r in rows)
            {
                r[0].Left = 14; r[0].Top = y + 3; r[0].Width = labelW - 6;
                r[1].Left = 14 + labelW; r[1].Top = y; r[1].Width = r.Length > 2 ? fieldW - 40 : fieldW;
                if (r.Length > 2) { r[2].Left = 14 + labelW + fieldW - 34; r[2].Top = y - 1; r[2].Width = 34; r[2].Height = 27; }
                f.Controls.AddRange(r); y += 34;
            }
            var ok = new Button { Text = okText, Left = f.ClientSize.Width - 202, Top = f.ClientSize.Height - 40, Width = 92, Height = 28, DialogResult = DialogResult.OK };
            var no = new Button { Text = "Отмена", Left = f.ClientSize.Width - 104, Top = f.ClientSize.Height - 40, Width = 92, Height = 28, DialogResult = DialogResult.Cancel };
            f.Controls.AddRange(new Control[] { ok, no }); f.AcceptButton = ok; f.CancelButton = no;
        }

        static ComboBox Versions(string cur, List<string> platforms)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Text = cur };
            c.Items.Add(""); c.Items.Add("8.3"); c.Items.Add("8.5");
            foreach (var p in platforms) { var n = Path.GetFileName(p); if (!c.Items.Contains(n)) c.Items.Add(n); }
            c.Text = cur; return c;
        }

        static readonly string[][] Apps = { new[] { "Auto", "Выбирать автоматически" }, new[] { "ThinClient", "Тонкий клиент" }, new[] { "ThickClient", "Толстый клиент (здесь откроется тонкий)" }, new[] { "WebClient", "Веб-клиент (браузер)" } };

        // SQL-база: добавить (old == null) или изменить.
        public static Baza SqlBase(IWin32Window owner, List<string> platforms, Baza old = null)
        {
            using (var f = NewDlg(old == null ? "Добавить SQL-базу (нужна лицензия разработчика)" : "Изменить: " + old.Name, 500, 330))
            {
                var dbms = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; dbms.Items.AddRange(new object[] { "MSSQLServer", "PostgreSQL" });
                dbms.SelectedIndex = old != null && old.Dbms == "PostgreSQL" ? 1 : 0;
                var name = new TextBox { Text = old != null ? old.Name : "" }; var srv = new TextBox { Text = old != null ? old.DbServer : "localhost" };
                var db = new TextBox { Text = old != null ? old.DbName : "" }; var user = new TextBox { Text = old != null ? old.DbUser : "sa" };
                var ver = Versions(old != null ? old.Version : "", platforms); var add = new TextBox { Text = old != null ? old.AddParams : "" };
                Layout(f, new[] { new Control[] { new Label { Text = "Название в списке" }, name }, new Control[] { new Label { Text = "СУБД" }, dbms },
                    new Control[] { new Label { Text = "Сервер СУБД" }, srv }, new Control[] { new Label { Text = "Имя базы в СУБД" }, db },
                    new Control[] { new Label { Text = "Пользователь СУБД" }, user }, new Control[] { new Label { Text = "Релиз 1С (пусто - новейший)" }, ver },
                    new Control[] { new Label { Text = "Доп. параметры (/N Имя)" }, add } }, old == null ? "Добавить" : "Сохранить", 200);
                if (f.ShowDialog(owner) != DialogResult.OK || db.Text.Trim() == "") return null;
                return new Baza { Name = name.Text.Trim() == "" ? db.Text.Trim() + " (SQL)" : name.Text.Trim(), Dbms = (string)dbms.SelectedItem,
                    DbServer = srv.Text.Trim(), DbName = db.Text.Trim(), DbUser = user.Text.Trim(), Version = ver.Text.Trim(), AddParams = add.Text.Trim(), Arch = old != null ? old.Arch : "",
                    Connect = "SQL: " + dbms.SelectedItem + " " + srv.Text.Trim() + " / " + db.Text.Trim() };
            }
        }

        // Путь к базе из того, что вставил человек: папка, файл 1Cv8.1CD, кавычки или строка File="...";
        static string Papka(string s)
        {
            s = s.Trim();
            var m = Regex.Match(s, "File=\"?([^\";]+)", RegexOptions.IgnoreCase);
            if (m.Success) s = m.Groups[1].Value;
            s = s.Trim(' ', '"', ';').Replace('/', '\\');
            if (s.EndsWith("\\1Cv8.1CD", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 9);
            s = s.TrimEnd('\\');
            return s.EndsWith(":") ? s + "\\" : s;
        }

        // b == null - добавить файловую базу. Иначе база из списка 1С: изменить название, папку (или строку подключения), версию, вид клиента, параметры.
        public static Baza EditBase(IWin32Window owner, Baza b, List<string> platforms)
        {
            bool isNew = b == null;
            if (isNew) b = new Baza();
            if (b.IsSql) return SqlBase(owner, platforms, b);
            bool file = isNew || b.FilePath != null;
            using (var f = NewDlg(isNew ? "Добавление информационной базы" : "Изменить: " + b.Name, 560, 250))
            {
                var name = new TextBox { Text = b.Name };
                var where = new TextBox { Text = file ? b.FilePath ?? "" : b.Connect };
                var pick = new Button { Text = "...", Visible = file };
                pick.Click += (s, e) => { using (var fb = new FolderBrowserDialog { Description = "Папка файловой базы 1С (где лежит 1Cv8.1CD)", SelectedPath = Papka(where.Text) }) if (fb.ShowDialog(f) == DialogResult.OK) where.Text = fb.SelectedPath; };
                // имя не заполнено - подставляем имя папки
                where.TextChanged += (s, e) => { if (isNew && !name.Modified) { try { name.Text = Path.GetFileName(Papka(where.Text)); } catch { } } };
                var ver = Versions(b.Version, platforms);
                var app = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (var a in Apps) app.Items.Add(a[1]);
                app.SelectedIndex = Math.Max(0, Array.FindIndex(Apps, a => a[0].Equals(b.App, StringComparison.OrdinalIgnoreCase)));
                var add = new TextBox { Text = b.AddParams };
                Layout(f, new[] { new Control[] { new Label { Text = "Наименование базы" }, name }, new Control[] { new Label { Text = file ? "Каталог базы" : "Строка подключения" }, where, pick },
                    new Control[] { new Label { Text = "Релиз 1С (пусто - новейший)" }, ver }, new Control[] { new Label { Text = "Основной режим запуска" }, app },
                    new Control[] { new Label { Text = "Доп. параметры (/N Имя)" }, add } }, isNew ? "Добавить" : "Сохранить", 200);
                while (true)
                {
                    if (f.ShowDialog(owner) != DialogResult.OK) return null;
                    string w = file ? Papka(where.Text) : where.Text.Trim();
                    if (name.Text.Trim() == "" || w == "") { MessageBox.Show(f, "Заполните наименование и " + (file ? "каталог базы." : "строку подключения."), f.Text); continue; }
                    if (file && !File.Exists(Path.Combine(w, "1Cv8.1CD")) &&
                        MessageBox.Show(f, "В папке «" + w + "» нет файла 1Cv8.1CD. " + (isNew ? "Добавить" : "Сохранить") + " всё равно?", f.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) continue;
                    return new Baza { Name = name.Text.Trim(), Id = b.Id, Connect = file ? "File=\"" + w + "\";" : w, Version = ver.Text.Trim(),
                        App = Apps[app.SelectedIndex][0], AddParams = add.Text.Trim(), Arch = b.Arch };
                }
            }
        }

        public static string Ask(IWin32Window owner, string title, string prompt)
        {
            using (var f = NewDlg(title, 560, 130))
            {
                f.Controls.Add(new Label { Left = 14, Top = 12, Width = 530, Text = prompt });
                var tb = new TextBox { Left = 14, Top = 38, Width = 530 };
                f.Controls.Add(tb);
                Layout(f, new Control[0][], "Перейти", 0);
                return f.ShowDialog(owner) == DialogResult.OK ? tb.Text.Trim() : null;
            }
        }

        // Настройка: что делать с серверами при выходе, журнал и папки.
        public static bool Nastrojka(IWin32Window owner, List<string> platforms)
        {
            using (var f = NewDlg("Настройка", 520, 194))
            {
                var exit = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                exit.Items.AddRange(new object[] { "Спрашивать", "Останавливать серверы", "Оставлять работать" });
                exit.SelectedIndex = Opcii.OnExit == "stop" ? 1 : Opcii.OnExit == "keep" ? 2 : 0;
                var otch = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                otch.Items.AddRange(new object[] { "Спрашивать, отправить ли разработчику", "Отправлять разработчику сразу", "Не отправлять" });
                otch.SelectedIndex = Opcii.Otchety == "da" ? 1 : Opcii.Otchety == "net" ? 2 : 0;
                Layout(f, new[] { new Control[] { new Label { Text = "При выходе из программы" }, exit }, new Control[] { new Label { Text = "Журнал при ошибке" }, otch } }, "Сохранить", 190);
                int x = 14;
                foreach (var b in new[] { new[] { "Журнал", Core.Log }, new[] { "Папка программы", Core.Home }, new[] { "Папка списка 1С", Path.GetDirectoryName(Core.V8i) } })
                {
                    string target = b[1]; bool log = b[0] == "Журнал";
                    var bt = new Button { Text = b[0], Left = x, Top = 100, Width = 150, Height = 28 };
                    bt.Click += (s, e) => { try { if (log) Process.Start("notepad.exe", "\"" + target + "\""); else Process.Start("explorer.exe", "\"" + target + "\""); } catch (Exception ex) { MessageBox.Show(f, ex.Message); } };
                    f.Controls.Add(bt); x += 162;
                }
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                Opcii.OnExit = new[] { "ask", "stop", "keep" }[exit.SelectedIndex]; Opcii.Otchety = new[] { "ask", "da", "net" }[otch.SelectedIndex];
                Opcii.Save(); return true;
            }
        }
    }

    // Настройки программы: nastrojka.txt в папке программы.
    static class Opcii
    {
        static string F { get { return Path.Combine(Core.Home, "nastrojka.txt"); } }
        // Platform - релиз (имя папки платформы). Otchety - журнал ошибки: ask - спрашивать, da - отправлять сразу, net - не отправлять
        public static string Platform = "", OnExit = "ask", Otchety = "ask", Kopii = "";
        public static bool BezIbsrv; // базы открывает обычная 1С, автономный сервер не нужен
        public static void Load()
        {
            try
            {
                if (!File.Exists(F)) return;
                foreach (var l in File.ReadAllLines(F, Encoding.UTF8))
                {
                    int i = l.IndexOf('='); if (i < 0) continue;
                    string k = l.Substring(0, i).Trim().TrimStart('﻿'), v = l.Substring(i + 1).Trim();
                    if (k == "platforma") Platform = v.Contains("\\") ? Path.GetFileName(v) : v;
                    else if (k == "vyhod") OnExit = v; else if (k == "otchety") Otchety = v; else if (k == "kopii") Kopii = v; else if (k == "rezhim") BezIbsrv = v == "bez_ibsrv";
                }
            }
            catch { }
        }
        public static void Save() { File.WriteAllLines(F, new[] { "platforma=" + Platform, "vyhod=" + OnExit, "otchety=" + Otchety, "kopii=" + Kopii, "rezhim=" + (BezIbsrv ? "bez_ibsrv" : "ibsrv") }, new UTF8Encoding(true)); }
    }

    // ---------- журнал ошибки разработчику ----------
    // Уходит только с согласия человека: кнопка в окне ошибки или «Отправлять сразу» в настройках.
    // Перед отправкой имена и пути баз, пользователи, серверы, адреса и пароли закрываются (Skryt), человек видит весь текст.
    static class Otchet
    {
        public static readonly string Adres = Brend.Zhurnaly;
        static string Avariya { get { return Path.Combine(Core.Home, "avariya.txt"); } }

        // Прячем буквы, но оставляем вид строки: по нему видно кириллицу, пробелы и длину пути.
        static string Forma(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (i == 0 && s.Length > 1 && s[1] == ':') sb.Append(c);
                else sb.Append(char.IsDigit(c) ? '0' : !char.IsLetter(c) ? c : c < 128 ? 'x' : 'я');
            }
            return sb.ToString();
        }
        static string Zamena(string t, string chto)
        {
            if (chto == null || chto.Length < 3 || chto == "localhost" || chto == "127.0.0.1") return t;
            string f = Forma(chto);
            return Regex.Replace(t, Regex.Escape(chto), m => f, RegexOptions.IgnoreCase);
        }
        public static string Skryt(string t)
        {
            const RegexOptions io = RegexOptions.IgnoreCase;
            t = Regex.Replace(t, "(?<=\\s)/([NP])\\s*(\"[^\"]*\"|[^\\s\"]+)", "/$1 ***", io);
            t = Regex.Replace(t, "\\?N=[^#\\s]*", "?N=***", io);
            t = Regex.Replace(t, "\\b(pwd|password|usr|uid|пароль)\\s*[=:]\\s*(\"[^\"]*\"|[^\\s;]+)", "$1=***", io);
            t = Regex.Replace(t, "(--db-(?:path|server|name|user)=)\"([^\"]*)\"", m => m.Groups[1].Value + "\"" + (m.Groups[2].Value == "localhost" ? "localhost" : Forma(m.Groups[2].Value)) + "\"", io);
            t = Regex.Replace(t, "(\\\\Users\\\\)[^\\\\\"|\\r\\n]+", "$1***", io);
            t = Regex.Replace(t, "[A-Z]:\\\\[^\"|\\r\\n;<>*?]*", m => m.Value.IndexOf("\\1cv8\\", StringComparison.OrdinalIgnoreCase) > 0 || m.Value.Contains("DevZapusk1C") ? m.Value : Forma(m.Value), io);
            t = Regex.Replace(t, "\\\\\\\\[^\\s\"|;]+", m => Forma(m.Value));
            var slova = new List<string> { Environment.MachineName };
            if (Environment.UserName.Length > 3) slova.Add(Environment.UserName);
            lock (Core.Videli) foreach (var b in Core.Videli) slova.AddRange(new[] { b.Name, b.FilePath, b.DbServer, b.DbName, b.DbUser });
            foreach (var s in slova.Where(x => !string.IsNullOrEmpty(x)).Distinct().OrderByDescending(x => x.Length)) t = Zamena(t, s);
            t = Regex.Replace(t, "[^\\s@\"]+@[^\\s@\"]+\\.[^\\s@\"]+", "***@***");
            t = Regex.Replace(t, "(?<![\\d.])(?!127\\.0\\.0\\.1\\b)(?!8\\.|(?:3\\.[01]|2\\.[0-5]|1\\.6|11\\.[345])\\.)\\d{1,3}(\\.\\d{1,3}){3}(?![\\d.])", "0.0.0.0");
            t = Regex.Replace(t, "(?<!\\d)(?:\\+?7|8)[\\s(-]*\\d{3}[\\s)-]*\\d{3}[\\s-]*\\d{2}[\\s-]*\\d{2}(?!\\d)", "[телефон]");
            return Regex.Replace(t, "\\d{10,}", m => new string('0', m.Length));
        }

        public static string Hvost(string f, int strok)
        {
            try
            {
                byte[] b;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length > 40000) fs.Seek(-40000, SeekOrigin.End);
                    using (var ms = new MemoryStream()) { fs.CopyTo(ms); b = ms.ToArray(); }
                }
                string t = Encoding.UTF8.GetString(b);
                if (t.Count(c => c == '\uFFFD') > 3) t = Encoding.GetEncoding(866).GetString(b);
                return string.Join("\r\n", t.Replace("\r\n", "\n").Split('\n').Where(x => x.Trim() != "").Reverse().Take(strok).Reverse());
            }
            catch (Exception ex) { return "(не прочитан: " + ex.GetType().Name + ")"; }
        }

        // Весь отчёт, уже без личных данных.
        public static string Sobrat(Exception ex, Baza b)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Программа: " + Versiya.Imya);
            sb.AppendLine("Ошибка: " + (ex == null ? "сообщение человека" : ex.GetType().Name + ": " + ex.Message));
            sb.AppendLine("Время: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss zzz"));
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    sb.AppendLine("Windows: " + (k == null ? "" : k.GetValue("ProductName") + " сборка " + k.GetValue("CurrentBuildNumber")) + (Environment.Is64BitOperatingSystem ? ", 64 бита" : ", 32 бита") + ", .NET " + Environment.Version);
            }
            catch { sb.AppendLine("Windows: " + Environment.OSVersion); }
            try { sb.AppendLine("1С с ibsrv: " + string.Join(", ", Core.Platforms().Select(p => Path.GetFileName(p))) + " | вся 1С: " + string.Join(", ", Core.Platforms(false).Select(p => Path.GetFileName(p) + (Core.Is32(p) ? " x86" : "")))); } catch { }
            sb.AppendLine("Выбран релиз: " + (Opcii.Platform == "" ? "как у базы" : Opcii.Platform));
            if (b != null)
            {
                sb.AppendLine("База: " + (b.IsSql ? "SQL " + b.Dbms : b.FilePath != null ? "файловая" : "кластер 1С") + ", версия в списке: " + (b.Version == "" ? "любая" : b.Version) + ", режим: " + b.App + ", параметры: " + Core.Mask(b.AddParams) + ", сервер " + (Core.IsRunning(b) ? "работает" : "не работает"));
                if (b.FilePath != null) sb.AppendLine("Папка базы: \"" + b.FilePath + "\"" + (Directory.Exists(b.FilePath) ? "" : " (папки нет)"));
            }
            if (ex != null) sb.AppendLine().AppendLine("--- где случилось ---").AppendLine(ex.ToString());
            sb.AppendLine().AppendLine("--- журнал программы с её запуска ---").AppendLine(Core.Seans(120));
            if (b != null && b.CanServe) sb.AppendLine().AppendLine("--- журнал ibsrv ---").AppendLine(Hvost(Path.Combine(Core.BaseDir(b), "ibsrv.log"), 60));
            return Skryt(sb.ToString());
        }

        // Отправка в фоне. gotovo(номер или null, причина) вызывается из фонового потока.
        public static void Otpravit(string tekst, Action<string, string> gotovo)
        {
            new Thread(() =>
            {
                string nomer = null, pochemu = "";
                try
                {
                    var data = Encoding.UTF8.GetBytes(tekst.Length > 90000 ? tekst.Substring(0, 90000) : tekst);
                    var rq = (HttpWebRequest)WebRequest.Create(Adres);
                    rq.Method = "POST"; rq.ContentType = "text/plain; charset=utf-8"; rq.Timeout = rq.ReadWriteTimeout = 15000; rq.UserAgent = "ibsrv-zapusk-1C/" + Versiya.Nomer; rq.ContentLength = data.Length;
                    using (var s = rq.GetRequestStream()) s.Write(data, 0, data.Length);
                    using (var rs = rq.GetResponse()) using (var sr = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) nomer = sr.ReadToEnd().Trim();
                    if (!Regex.IsMatch(nomer, "^[\\w-]{3,40}$")) { nomer = null; pochemu = "непонятный ответ сервера"; }
                }
                catch (Exception ex) { nomer = null; pochemu = ex.Message; }
                Core.Zhurnal(nomer != null ? "Журнал ошибки отправлен, номер " + nomer : "Журнал ошибки не отправлен: " + pochemu);
                try { gotovo(nomer, pochemu); } catch { }
            }) { IsBackground = true }.Start();
        }

        // Программа падает: окно показать нельзя. Сохраняем отчёт и предлагаем отправить при следующем запуске.
        public static void Upala(Exception ex)
        {
            Core.Zhurnal("Программа закрылась из-за ошибки: " + ex);
            try { File.WriteAllText(Avariya, Sobrat(ex, null), Encoding.UTF8); } catch { }
        }
        public static void PoslePadeniya()
        {
            string t; try { if (!File.Exists(Avariya)) return; t = File.ReadAllText(Avariya, Encoding.UTF8); File.Delete(Avariya); } catch { return; }
            if (Opcii.Otchety == "net") return;
            if (Opcii.Otchety == "da") { Otpravit(t, (n, p) => { }); return; }
            using (var f = new OshibkaOkno("В прошлый раз программа закрылась из-за ошибки.", t)) f.ShowDialog();
        }
    }

    // Окно ошибки с кнопкой «Отправить журнал». oshibka == null - человек сам пишет, что не так.
    class OshibkaOkno : Form
    {
        readonly string tekst;
        readonly TextBox komm = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 3000 }, kont = new TextBox { MaxLength = 200 };
        readonly Label itog = new Label();
        readonly CheckBox cb = new CheckBox { Text = "Дальше отправлять сразу, без вопроса" };
        Button ok, no;
        public OshibkaOkno(string oshibka, string otchet)
        {
            tekst = otchet;
            Text = oshibka == null ? "Сообщить об ошибке" : Versiya.Okno; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f); BackColor = Color.White; const int w = 496; int y = 12;
            string zag = oshibka ?? "Опишите, что не получилось. Вместе с сообщением уйдёт журнал программы.";
            int h = Math.Min(190, TextRenderer.MeasureText(zag, Font, new Size(w, 0), TextFormatFlags.WordBreak).Height + 6);
            Controls.Add(new Label { Left = 12, Top = y, Width = w, Height = h, Text = zag, AutoEllipsis = true, ForeColor = oshibka == null ? Color.Black : Color.Firebrick, UseMnemonic = false }); y += h + 6;
            Controls.Add(new Label { Left = 12, Top = y, Width = w, Height = 17, Text = oshibka == null ? "Что не так:" : "Что вы делали (можно не писать):" }); y += 18;
            komm.SetBounds(12, y, w, 48); y += 54;
            Controls.Add(new Label { Left = 12, Top = y + 3, Width = 250, Height = 17, Text = "Телефон или Телеграм, если нужен ответ:" }); kont.SetBounds(262, y, 246, 23); y += 29;
            itog.SetBounds(12, y, w, 34); itog.ForeColor = Color.FromArgb(90, 80, 110);
            itog.Text = "Журнал уйдёт разработчику программы, чтобы исправить ошибку в новом релизе. Имена и пути баз, пользователи и пароли закрыты."; y += 38;
            var chto = new LinkLabel { Left = 12, Top = y + 7, Width = 150, Height = 18, Text = "Посмотреть, что уйдёт", LinkColor = Color.FromArgb(110, 60, 170) };
            chto.LinkClicked += (s, e) => Pokazat();
            ok = new Button { Text = "Отправить журнал", Left = 212, Top = y, Width = 172, Height = 30 }; no = new Button { Text = "Не отправлять", Left = 390, Top = y, Width = 118, Height = 30, DialogResult = DialogResult.Cancel };
            Ikonki.Na(ok, "pismo"); y += 34; cb.SetBounds(12, y, w, 22); if (oshibka != null) y += 26;
            cb.Visible = oshibka != null;
            ok.Click += (s, e) => Poslat();
            Controls.AddRange(new Control[] { komm, kont, itog, chto, ok, no, cb });
            ClientSize = new Size(w + 24, y + 6); AcceptButton = ok; CancelButton = no; ActiveControl = oshibka == null ? (Control)komm : ok;
        }
        string Vse() { return tekst + (komm.Text.Trim() == "" ? "" : "\r\n--- слова человека ---\r\n" + Otchet.Skryt(komm.Text.Trim()) + "\r\n") + (kont.Text.Trim() == "" ? "" : "\r\nКонтакт: " + kont.Text.Trim() + "\r\n"); }
        void Pokazat()
        {
            using (var f = new Form { Text = "Что уйдёт разработчику", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(760, 420), ShowInTaskbar = false, MinimizeBox = false, Font = Font })
            {
                f.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Text = Vse(), Font = new Font("Consolas", 9f), BackColor = Color.White });
                f.ShowDialog(this);
            }
        }
        void Poslat()
        {
            if (cb.Checked) { Opcii.Otchety = "da"; try { Opcii.Save(); } catch { } }
            ok.Enabled = false; itog.Text = "Отправляю...";
            string t = Vse();
            Otchet.Otpravit(t, (n, p) => BeginInvoke(new Action(() =>
            {
                no.Text = "Закрыть"; AcceptButton = no; no.Focus();
                if (n != null) { itog.ForeColor = Color.FromArgb(0, 128, 60); itog.Text = "Отправлено, номер " + n + ". Спасибо! Учтём в новом релизе."; return; }
                bool kop = true; try { Clipboard.SetText(t); } catch { kop = false; }
                itog.ForeColor = Color.Firebrick; ok.Enabled = true;
                itog.Text = "Не отправилось: " + p + (kop ? "\r\nЖурнал скопирован: вставьте его в WhatsApp " + Ssylka.Tel : "");
            })));
        }
    }

    // ---------- главное окно ----------
    // Активная ссылка на открытый проект GitHub: щелчок открывает браузер.
    static class Ssylka
    {
        public static readonly string Git = Brend.Git;
        public static readonly string Url = Brend.Sajt;
        public const string Skachat83 = "https://releases.1c.ru/project/Platform83";
        public const string Skachat85 = "https://releases.1c.ru/project/Platform85";
        public const string Obnov = "https://helpme1s.ru/obnovlyator-1s-gruppovoe-paketnoe-obnovlenie-vsex-baz-za-odin-raz";
        public const string Bekap = "https://helpme1s.ru/bekuper-1s-rezervnye-kopii-buxgalterii";
        public static readonly string Tel = Brend.Tel;
        public static readonly string Agent = Brend.Agent;
        public static readonly string ServerRf = Brend.Server;
        public const string Top = "https://16.oblako.tech/pereplata/";
        public static readonly string Vk = Brend.Stranica;
        public static readonly string WhatsApp = Brend.WhatsApp;
        public static readonly string Telegram = Brend.Telegram;
        // У MAX нет ссылки на чат по номеру телефона, поэтому копируем номер.
        public static void Max(IWin32Window w)
        {
            string n = Tel.Replace("-", "");
            try { Clipboard.SetText(n); MessageBox.Show(w, "Номер " + n + " скопирован.\r\nОткройте MAX и вставьте номер в поиск.", "Написать в MAX"); }
            catch { MessageBox.Show(w, "Наш номер в MAX: " + n, "Написать в MAX"); }
        }
        public const string Kupit = "https://market.yandex.ru/category/programmy-1s";
        public static bool Otkryt(string url)
        {
            try { Process.Start(url); return true; }
            catch (Exception ex) { MessageBox.Show("Не открылся браузер: " + ex.Message + "\r\nАдрес: " + url); return false; }
        }
        public static LinkLabel Make(int left, int top, int width)
        {
            const string pre = "Новые версии, исходники и статьи 1С: ";
            var l = new LinkLabel { Left = left, Top = top, Width = width, Height = 18, Text = pre + Url.Replace("https://", "").TrimEnd('/') };
            l.LinkArea = new LinkArea(pre.Length, l.Text.Length - pre.Length);
            l.LinkColor = Color.FromArgb(110, 60, 170); l.ActiveLinkColor = Color.FromArgb(150, 90, 210);
            l.LinkClicked += (s, e) => { if (Otkryt(Url)) l.LinkVisited = true; };
            return l;
        }
    }

    // Значки кнопок: рисуем сами, чтобы не зависеть от шрифтов и версии Windows. Поле рисунка - 16 x 16.
    static class Ikonki
    {
        public static void Na(Button b, string imya) { Na(b, Risunok(imya, 20)); }
        public static void Na(Button b, Image img)
        {
            // справа от значка пустое поле, чтобы текст не прилипал
            var pole = new Bitmap(img.Width + 5, img.Height); using (var g = Graphics.FromImage(pole)) g.DrawImage(img, 0, 0, img.Width, img.Height);
            b.UseVisualStyleBackColor = true; b.Image = pole; b.ImageAlign = ContentAlignment.MiddleLeft; b.TextAlign = ContentAlignment.MiddleLeft;
            b.TextImageRelation = TextImageRelation.ImageBeforeText; b.Padding = new Padding(6, 0, 0, 0);
        }
        static PointF[] T(params float[] a) { var r = new PointF[a.Length / 2]; for (int i = 0; i < r.Length; i++) r[i] = new PointF(a[2 * i], a[2 * i + 1]); return r; }
        static Pen Pero(Color c, float t) { return new Pen(c, t) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; }
        static GraphicsPath Kvadrat(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath(); p.AddArc(x, y, r, r, 180, 90); p.AddArc(x + w - r, y, r, r, 270, 90); p.AddArc(x + w - r, y + h - r, r, r, 0, 90); p.AddArc(x, y + h - r, r, r, 90, 90); p.CloseFigure(); return p;
        }
        public static Bitmap Risunok(string imya, int razmer)
        {
            Color zel = Color.FromArgb(0, 150, 70), sin = Color.FromArgb(30, 110, 210), kr = Color.FromArgb(210, 45, 45), ser = Color.FromArgb(95, 100, 115),
                fiol = Color.FromArgb(110, 60, 170), oranzh = Color.FromArgb(235, 135, 20), vk = Color.FromArgb(0, 119, 255);
            var bmp = new Bitmap(razmer, razmer);
            using (var g = Graphics.FromImage(bmp))
            using (var bel = Pero(Color.White, 1.8f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.ScaleTransform(razmer / 16f, razmer / 16f);
                Action<Color, float, float[]> lin = (c, t, a) => { using (var p = Pero(c, t)) g.DrawLines(p, T(a)); };
                Action<Color, float[]> mn = (c, a) => { using (var b = new SolidBrush(c)) g.FillPolygon(b, T(a)); };
                Action<Color, float, float, float, float> kr_ = (c, x, y, w, h) => { using (var b = new SolidBrush(c)) g.FillEllipse(b, x, y, w, h); };
                Action<Color, float, float, float, float, float> kv = (c, x, y, w, h, r) => { using (var b = new SolidBrush(c)) using (var p = Kvadrat(x, y, w, h, r)) g.FillPath(b, p); };
                switch (imya)
                {
                    case "plus": kr_(zel, 1, 1, 14, 14); g.DrawLine(bel, 8, 4.8f, 8, 11.2f); g.DrawLine(bel, 4.8f, 8, 11.2f, 8); break;
                    case "karandash":
                        mn(oranzh, new[] { 10.4f, 2.2f, 13.8f, 5.6f, 6f, 13.4f, 2.6f, 10f }); mn(ser, new[] { 2.6f, 10f, 6f, 13.4f, 1.4f, 14.6f });
                        mn(kr, new[] { 10.4f, 2.2f, 11.8f, .8f, 15.2f, 4.2f, 13.8f, 5.6f }); break;
                    case "korzina":
                        kv(kr, 3, 4.6f, 10, 10.4f, 2.5f); kv(kr, 1.6f, 2.4f, 12.8f, 1.7f, 1.2f); kv(kr, 5.6f, .8f, 4.8f, 2.4f, 1.2f);
                        using (var p = Pero(Color.White, 1.1f)) { g.DrawLine(p, 6, 7, 6, 12.5f); g.DrawLine(p, 10, 7, 10, 12.5f); } break;
                    case "shesterenka":
                        using (var p = new Pen(ser, 3f)) for (int i = 0; i < 8; i++) { double u = i * Math.PI / 4; g.DrawLine(p, 8, 8, 8 + (float)(7.3 * Math.Cos(u)), 8 + (float)(7.3 * Math.Sin(u))); }
                        kr_(ser, 2.7f, 2.7f, 10.6f, 10.6f); kr_(Color.White, 5.6f, 5.6f, 4.8f, 4.8f); break;
                    case "globus":
                        kr_(sin, 1, 1, 14, 14);
                        using (var p = new Pen(Color.White, 1f)) { g.DrawEllipse(p, 5, 1, 6, 14); g.DrawLine(p, 1, 8, 15, 8); g.DrawLine(p, 2.4f, 4.5f, 13.6f, 4.5f); g.DrawLine(p, 2.4f, 11.5f, 13.6f, 11.5f); } break;
                    case "stop": kr_(kr, 1, 1, 14, 14); kv(Color.White, 5, 5, 6, 6, 1); break;
                    case "kod":
                        kv(fiol, .8f, 1.6f, 14.4f, 12.8f, 3.5f); lin(Color.White, 1.4f, new[] { 5.4f, 5.4f, 3f, 8f, 5.4f, 10.6f }); lin(Color.White, 1.4f, new[] { 10.6f, 5.4f, 13f, 8f, 10.6f, 10.6f });
                        lin(Color.White, 1.3f, new[] { 9f, 4.8f, 7f, 11.2f }); break;
                    case "strelka":
                        lin(sin, 2.4f, new[] { 8f, 2f, 8f, 8f }); mn(sin, new[] { 3.6f, 6.6f, 12.4f, 6.6f, 8f, 11.4f }); lin(sin, 1.8f, new[] { 1.8f, 11f, 1.8f, 14.2f, 14.2f, 14.2f, 14.2f, 11f }); break;
                    case "telezhka":
                        mn(oranzh, new[] { 3.6f, 4f, 15.2f, 4f, 13.4f, 10f, 5f, 10f }); lin(oranzh, 1.5f, new[] { .9f, 1.8f, 3f, 1.8f, 5f, 10f, 5.6f, 11.4f, 13f, 11.4f });
                        kr_(ser, 4.6f, 12.2f, 3, 3); kr_(ser, 10.8f, 12.2f, 3, 3); break;
                    case "krug":
                        using (var p = new Pen(zel, 2.2f)) { g.DrawArc(p, 2.6f, 2.6f, 10.8f, 10.8f, 190, 130); g.DrawArc(p, 2.6f, 2.6f, 10.8f, 10.8f, 10, 130); }
                        mn(zel, new[] { 15.2f, 2.4f, 14.4f, 8f, 9.6f, 5.4f }); mn(zel, new[] { .8f, 13.6f, 1.6f, 8f, 6.4f, 10.6f }); break;
                    case "disk":
                        kv(sin, 1.2f, 1.2f, 13.6f, 13.6f, 2.5f); g.FillRectangle(Brushes.White, 4.4f, 1.2f, 7.2f, 4.6f); g.FillRectangle(Brushes.White, 3.6f, 8.4f, 8.8f, 6.4f);
                        using (var b = new SolidBrush(sin)) g.FillRectangle(b, 8.8f, 1.8f, 1.7f, 3.2f); lin(ser, .9f, new[] { 5.2f, 10.5f, 10.8f, 10.5f }); lin(ser, .9f, new[] { 5.2f, 12.6f, 10.8f, 12.6f }); break;
                    case "server":
                        for (int i = 0; i < 3; i++) { float y = 1.2f + i * 4.8f; kv(ser, 1, y, 14, 4, 1.6f); kr_(Color.FromArgb(110, 230, 130), 3, y + 1.1f, 1.9f, 1.9f); lin(Color.White, 1, new[] { 8.4f, y + 2, 12.8f, y + 2 }); } break;
                    case "vk":
                        kv(vk, .8f, .8f, 14.4f, 14.4f, 5); lin(Color.White, 1.5f, new[] { 3f, 5.2f, 5.2f, 10.8f, 7.4f, 5.2f }); lin(Color.White, 1.5f, new[] { 9.4f, 5.2f, 9.4f, 10.8f });
                        lin(Color.White, 1.5f, new[] { 12.8f, 5.2f, 9.8f, 8f, 12.8f, 10.8f }); break;
                    case "pismo":
                        kv(fiol, .8f, 2.6f, 14.4f, 10.8f, 2.5f); lin(Color.White, 1.4f, new[] { 3f, 5f, 8f, 9.2f, 13f, 5f }); break;
                    case "dver":
                        kv(ser, 1.4f, 1.2f, 7.8f, 13.6f, 1.5f); kr_(Color.White, 6.4f, 7.2f, 1.6f, 1.6f); lin(kr, 1.8f, new[] { 10.2f, 8f, 14.4f, 8f }); lin(kr, 1.8f, new[] { 12.4f, 5.6f, 14.8f, 8f, 12.4f, 10.4f }); break;
                    case "kubok":
                        using (var p = new Pen(oranzh, 1.4f)) { g.DrawEllipse(p, 1.4f, 2.6f, 5, 5); g.DrawEllipse(p, 9.6f, 2.6f, 5, 5); }
                        mn(oranzh, new[] { 3.8f, 1.2f, 12.2f, 1.2f, 11.6f, 7f, 9f, 9.8f, 9f, 12.4f, 7f, 12.4f, 7f, 9.8f, 4.4f, 7f }); kv(ser, 4, 12.2f, 8, 2.8f, 1.2f); break;
                    case "robot":
                        lin(fiol, 1.2f, new[] { 8f, 3.8f, 8f, 1.6f }); kr_(fiol, 6.8f, .4f, 2.4f, 2.4f); kv(fiol, 1.4f, 3.8f, 13.2f, 10.6f, 4.5f); kv(Color.White, 3.2f, 6f, 9.6f, 5.4f, 3);
                        kr_(sin, 4.8f, 7.4f, 2.2f, 2.6f); kr_(sin, 9f, 7.4f, 2.2f, 2.6f); break;
                }
            }
            return bmp;
        }
    }

    class Glavnoe : Form
    {
        ListView list = new ListView();
        Label conn = new Label(), status = new Label(), warn = new Label();
        DateTime stamp;
        List<Baza> bases = new List<Baza>();
        List<string> platforms = Core.Platforms();
        Button bEnt, bDes, bPub, bStop, bEdit, bDel, bRezh, bKop;
        bool busy;

        public Glavnoe()
        {
            Text = Versiya.Okno;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(818, 560);
            MinimumSize = new Size(834, 599);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var cap = new Label { Text = "Информационные базы", Left = 9, Top = 5, AutoSize = true, ForeColor = Color.FromArgb(0, 128, 60) };
            // Рамка списка - своя, тёмно-серая со всех сторон: стандартная почти не видна.
            var ramka = new Panel { Left = 12, Top = 26, Width = 340, Height = 356, Padding = new Padding(1), BackColor = Color.FromArgb(120, 120, 120),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            list.BorderStyle = BorderStyle.None; list.Dock = DockStyle.Fill; ramka.Controls.Add(list);
            list.View = View.Details; list.FullRowSelect = true; list.HideSelection = false; list.MultiSelect = false;
            list.HeaderStyle = ColumnHeaderStyle.None; list.Columns.Add("Имя", 225); list.Columns.Add("Сервер", 90);
            list.SelectedIndexChanged += (s, e) => { ShowSel(); list.Invalidate(); };
            // выделение жёлтым, как в окне запуска 1С
            list.OwnerDraw = true;
            list.DrawColumnHeader += (s, e) => e.DrawDefault = true;
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += (s, e) =>
            {
                bool sel = e.Item.Selected;
                var rowRect = new Rectangle(0, e.Bounds.Top, list.ClientSize.Width, e.Bounds.Height);
                if (e.ColumnIndex == 0)
                {
                    using (var bg = new SolidBrush(sel ? Color.FromArgb(255, 230, 150) : list.BackColor)) e.Graphics.FillRectangle(bg, rowRect);
                    if (sel) using (var pen = new Pen(Color.FromArgb(240, 180, 40))) e.Graphics.DrawRectangle(pen, rowRect.X, rowRect.Y, rowRect.Width - 1, rowRect.Height - 1);
                }
                var col = e.ColumnIndex == 1 && e.SubItem.Text.StartsWith("●") ? Color.FromArgb(0, 128, 60) : (e.ColumnIndex == 1 ? Color.DimGray : Color.Black);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, list.Font, new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height), col, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            list.Font = new Font("Segoe UI", 9.5f);
            list.DoubleClick += (s, e) => Go(false);

            conn.Left = 10; conn.Top = 387; conn.Width = 342; conn.AutoEllipsis = true; conn.Height = 18; conn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            status.Left = 10; status.Top = 405; status.Width = 342; status.AutoEllipsis = true; status.Height = 32; status.ForeColor = Color.FromArgb(110, 60, 170);
            status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            warn.Left = 10; warn.Top = 440; warn.Width = 342; warn.Height = 48; warn.ForeColor = Color.Firebrick;
            warn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            // Реклама ИИ-агента и контакты, справа под кнопками.
            var rek = new Panel { Left = 366, Top = 422, Width = 440, Height = 100, BackColor = Color.FromArgb(240, 232, 252), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var fiol = Color.FromArgb(110, 60, 170);
            try { rek.Controls.Add(new PictureBox { Left = 6, Top = 5, Width = 66, Height = 66, SizeMode = PictureBoxSizeMode.Zoom, Image = Image.FromStream(typeof(Glavnoe).Assembly.GetManifestResourceStream("maskot.png")) }); } catch { }
            rek.Controls.Add(new Label { Text = Brend.Imya, Left = 78, Top = 4, AutoSize = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = fiol });
            rek.Controls.Add(new Label { Text = "Бесплатно отвечает на вопросы по 1С, читает базу и файлы.", Left = 80, Top = 27, Width = 212, Height = 34 });
            var bAg = new Button { Text = "Спросить ИИ", Left = 300, Top = 8, Width = 132, Height = 32, Font = new Font(Font, FontStyle.Bold), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            bAg.Click += (s, e) => { var b = Sel(); using (var f = new IiOkno(b, b == null ? null : PlatformaIi(b))) f.ShowDialog(this); RefreshState(); }; Ikonki.Na(bAg, "robot"); rek.Controls.Add(bAg);
            var podr = new LinkLabel { Text = "Личный агент", Left = 326, Top = 46, AutoSize = true, LinkColor = fiol, Visible = Ssylka.Agent != "", Anchor = AnchorStyles.Top | AnchorStyles.Right }; podr.LinkClicked += (s, e) => Ssylka.Otkryt(Ssylka.Agent); rek.Controls.Add(podr);
            var tel = new Label { Text = "Все вопросы: " + Ssylka.Tel, Left = 10, Top = 77, AutoSize = true, Font = new Font(Font, FontStyle.Bold) }; rek.Controls.Add(tel);
            int lx = 214;
            foreach (var k in new[] { "WhatsApp", "MAX", "Телеграм" })
            {
                string kan = k;
                var l = new LinkLabel { Text = k, Left = lx, Top = 77, AutoSize = true, LinkColor = fiol, ActiveLinkColor = Color.FromArgb(150, 90, 210) };
                l.LinkClicked += (s, e) => { if (kan == "MAX") Ssylka.Max(this); else Ssylka.Otkryt(kan == "WhatsApp" ? Ssylka.WhatsApp : Ssylka.Telegram); };
                l.Visible = kan == "MAX" ? Ssylka.Tel != "" : (kan == "WhatsApp" ? Ssylka.WhatsApp : Ssylka.Telegram) != "";
                rek.Controls.Add(l); lx += k == "MAX" ? 44 : 72;
            }

            // Кнопки в два столбца, у каждой свой значок. Верхние - как в окне запуска 1С.
            int x = 366, w = 218, x2 = x + w + 4;
            bEnt = Btn("1С:Предприятие", "", x, 26, w, (s, e) => Go(false)); bEnt.Font = new Font(Font, FontStyle.Bold);
            bDes = Btn("Конфигуратор", "", x2, 26, w, (s, e) => Go(true));
            Znachok(bEnt, "1cv8c.exe", false); Znachok(bDes, "1cv8.exe", true);
            var bAdd = Btn("Добавить...", "plus", x, 60, w, null);
            var menu = new ContextMenuStrip();
            menu.Items.Add("Файловую базу...", null, (s, e) => Add());
            menu.Items.Add("SQL-базу (нужна лицензия разработчика)...", null, (s, e) => AddSql());
            bAdd.Click += (s, e) => menu.Show(bAdd, new Point(0, bAdd.Height));
            bEdit = Btn("Изменить...", "karandash", x2, 60, w, (s, e) => Edit());
            bDel = Btn("Удалить", "korzina", x, 89, w, (s, e) => Del());
            Btn("Настройка...", "shesterenka", x2, 89, w, (s, e) => { if (Dlg.Nastrojka(this, platforms)) Status("Настройка сохранена."); });
            var link = new LinkLabel { Text = "Перейти по ссылке", Left = x2, Top = 150, Width = w, Height = 18, TextAlign = ContentAlignment.MiddleCenter, Anchor = AnchorStyles.Top | AnchorStyles.Right,
                LinkColor = Color.Black, ActiveLinkColor = Color.FromArgb(110, 60, 170) };
            link.LinkClicked += (s, e) => GoLink();
            bPub = Btn("Публикация...", "globus", x, 118, w, (s, e) => Pub());
            bStop = Btn("Остановить сервер", "stop", x2, 118, w, (s, e) => StopSel());
            // Чем открывать базы: релиз платформы. По умолчанию - как записано у базы.
            var lp = new Label { Text = "Платформа 1С: нужна 64-битная", Left = x - 3, Top = 147, AutoSize = true, ForeColor = Color.FromArgb(0, 128, 60), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            cbRel.DropDownStyle = ComboBoxStyle.DropDownList; cbRel.SetBounds(x, 170, w, 23); cbRel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var bosh = Btn("Сообщить об ошибке", "pismo", x2, 168, w, (s, e) => { using (var f = new OshibkaOkno(null, Otchet.Sobrat(null, Sel()))) f.ShowDialog(this); });
            Relizy();
            cbRel.DropDown += (s, e) => { platforms = Core.Platforms(); Relizy(); };   // 1С могли поставить или изменить, пока окно открыто
            cbRel.SelectedIndexChanged += (s, e) => { if (zapoln) return;
                int net = cbRel.SelectedIndex - (cbRel.Items.Count - bezIbsrv.Count);
                if (net >= 0) { string p = bezIbsrv[net]; Relizy(); BeginInvoke(new Action(() => { using (var f = new KakDobavit(p)) f.ShowDialog(this); })); return; }
                Opcii.Platform = cbRel.SelectedIndex <= 0 ? "" : (string)cbRel.SelectedItem; Vybor(); };
            var tip = new ToolTip();
            tip.SetToolTip(bosh, "Напишите, что не получилось. Журнал программы уйдёт разработчику,\r\nошибку исправим в новом релизе.");
            var br = Btn("Скачать 1С 8.3 (64 бита)", "strelka", x, 200, w, (s, e) => Ssylka.Otkryt(Ssylka.Skachat83));
            tip.SetToolTip(br, "Берите 64-битную: в 32-битной 1С нет автономного сервера ibsrv.\r\nСайт релизов 1С, нужен логин портала 1С.\r\n" + Ssylka.Skachat83);
            var bs = Btn("Скачать 1С 8.5 (64 бита)", "strelka", x2, 200, w, (s, e) => Ssylka.Otkryt(Ssylka.Skachat85));
            var bk = Btn("Купить 1С", "telezhka", x, 229, w, (s, e) => Ssylka.Otkryt(Ssylka.Kupit));
            tip.SetToolTip(bs, "Берите 64-битную: в 32-битной 1С нет автономного сервера ibsrv.\r\nСайт релизов 1С, нужен логин портала 1С.\r\n" + Ssylka.Skachat85);
            tip.SetToolTip(bk, "Программы 1С на Яндекс Маркете.\r\n" + Ssylka.Kupit);
            var bo = Btn("Скачать Обновлятор 1С", "krug", x, 258, w, (s, e) => Ssylka.Otkryt(Ssylka.Obnov));
            tip.SetToolTip(bo, "Обновлятор-1С: обновление и копии всех баз сразу.\r\n" + Ssylka.Obnov);
            var bb = Btn("Скачать Бэкапер 1С", "disk", x2, 258, w, (s, e) => Ssylka.Otkryt(Ssylka.Bekap));
            tip.SetToolTip(bb, "Бэкапер 1С: резервные копии баз.\r\n" + Ssylka.Bekap);
            var brf = Btn("Арендовать сервер", "server", x2, 229, w, (s, e) => Ssylka.Otkryt(Ssylka.ServerRf));
            tip.SetToolTip(brf, "Серверы в России и других странах: тарифы и заказ.\r\nСсылка реферальная, скидка 20% на первый заказ.\r\n" + Ssylka.ServerRf);
            var btop = Btn("Топ ИИ-агентов", "kubok", x, 316, w, (s, e) => Ssylka.Otkryt(Ssylka.Top));
            tip.SetToolTip(btop, "Рейтинг ИИ-агентов.\r\n" + Ssylka.Top);
            var bvk = Btn("ВК разработчика", "vk", x2, 316, w, (s, e) => Ssylka.Otkryt(Ssylka.Vk));
            tip.SetToolTip(bvk, "Страница разработчика ВКонтакте.\r\n" + Ssylka.Vk);
            bRezh = Btn("", "server", x, 287, w, (s, e) => Rezhim(!Opcii.BezIbsrv));
            tip.SetToolTip(bRezh, "Через ibsrv: базу открывает автономный сервер, есть веб-клиент, OData и публикация.\r\nБез ibsrv: базу открывает обычная 1С с вашей лицензией, ставить ничего не нужно.");
            var bLic = Btn("Лицензии 1С", "kod", x2, 287, w, (s, e) => { var b = Sel(); using (var f = new Licenzii(b, b == null ? null : Core.PickPlatform(b, Opcii.Platform))) f.ShowDialog(this); });
            tip.SetToolTip(bLic, "Какие лицензии видны на этом компьютере, базовая база или ПРОФ, работает ли COM.");
            bKop = Btn("Копия базы...", "disk", x, 345, w, (s, e) => Kopirovat());
            tip.SetToolTip(bKop, "Копия файловой базы в zip, с проверкой. Хранятся " + Kopiya.Hranit + " последних.\r\nПока идёт копия, в базе работать нельзя.");
            var bHar = Btn("Агент для компьютера", "robot", x2, 345, w, (s, e) => { using (var f = new HarnessOkno()) f.ShowDialog(this); });
            tip.SetToolTip(bHar, "DeepSeek Harness с бесплатным ИИ и навыками 1С:\r\nсам читает и пишет файлы, запускает команды.");
            var bConv = Btn("Размер и конвертация базы", "disk", x, 374, w, (s, e) => Instrument("konverter.zip", "1CD-Converter.exe"));
            tip.SetToolTip(bConv, "1С Мастер БД: размер таблиц базы, конвертация формата 8.2↔8.3,\r\nобслуживание PostgreSQL/MS SQL, очистка размера базы.");
            var bPwd = Btn("Сменить пароль 1С", "kod", x2, 374, w, (s, e) => Instrument("parol.zip", "smena-parolya-1c.exe"));
            tip.SetToolTip(bPwd, "Задать новый пароль пользователю 1С, если прежний забыт.\r\nТолько на копии базы. Подбор чужих паролей не делается.");
            NadpisiRezhima();
            var bx = Btn("Выход", "dver", x + 440 - 92, 488, 92, (s, e) => Close()); bx.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;

            var git = Ssylka.Make(10, 494, 342); git.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.AddRange(new Control[] { cap, lp, cbRel, ramka, rek, conn, status, warn, link, git });
            if (platforms.Count > 0) status.Text = (Opcii.BezIbsrv ? "Режим без ibsrv: 1С " : "Найден ibsrv: 1С ") + Core.Title(platforms[0]) + (platforms.Count > 1 ? " и ещё " + (platforms.Count - 1) : "") + ".";
            if (platforms.Count == 0) status.Text = Core.PochemuNet().Split('\r')[0];
            Reload();
            var t = new System.Windows.Forms.Timer { Interval = 4000 };
            t.Tick += (s, e) => { if (busy) return; if (Core.ListStamp() != stamp) Reload(); else RefreshState(); };
            t.Start();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F5) Reload(); else if (e.KeyCode == Keys.Delete && list.Focused) Del(); else if (e.KeyCode == Keys.Enter && list.Focused) Go(false); };
            FormClosing += OnClosing;
        }

        Button Btn(string text, string ikonka, int x, int y, int w, EventHandler h)
        {
            var b = new Button { Text = text, Left = x, Top = y, Width = w, Height = 27, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            if (ikonka != "") Ikonki.Na(b, ikonka);
            if (h != null) b.Click += h;
            Controls.Add(b); return b;
        }

        // Значок из exe платформы 1С на кнопке, как в окне запуска 1С. У Конфигуратора поверх - шестерёнка.
        void Znachok(Button b, string exe, bool konf)
        {
            var bmp = new Bitmap(20, 20);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                try { using (var ic = Icon.ExtractAssociatedIcon(Path.Combine((platforms.Count > 0 ? platforms : Core.Platforms(false))[0], "bin", exe))) using (var big = ic.ToBitmap()) g.DrawImage(big, 0, 0, 20, 20); }
                catch { g.FillEllipse(Brushes.Gold, 1, 1, 18, 18); }
                if (konf) { g.FillEllipse(Brushes.White, 8, 8, 12, 12); g.DrawImage(Ikonki.Risunok("shesterenka", 40), 9, 9, 11, 11); }
            }
            Ikonki.Na(b, bmp);
        }

        void Reload()
        {
            string keep = Sel() != null ? Sel().Name : null;
            stamp = Core.ListStamp();
            bases = Core.ReadBases();
            list.Items.Clear();
            foreach (var b in bases) list.Items.Add(new ListViewItem(new[] { b.Name, "" }));
            int idx = Math.Max(0, bases.FindIndex(b => b.Name == keep));
            if (list.Items.Count > 0) list.Items[idx].Selected = true;
            RefreshState(); ShowSel();
        }

        void RefreshState()
        {
            for (int i = 0; i < bases.Count && i < list.Items.Count; i++)
            {
                string s = !bases[i].CanServe ? "кластер 1С" : (Core.IsRunning(bases[i]) ? "● работает" : (bases[i].IsSql ? "SQL" : ""));
                if (list.Items[i].SubItems[1].Text != s) list.Items[i].SubItems[1].Text = s;
            }
        }

        Baza Sel() { return list.SelectedIndices.Count > 0 && list.SelectedIndices[0] < bases.Count ? bases[list.SelectedIndices[0]] : null; }
        // Запуск инструмента обслуживания базы. Инструмент лежит в программе zip-ресурсом,
        // при первом запуске распаковывается в %LOCALAPPDATA%\DevZapusk1C\instrumenty\ и работает отдельным процессом
        // (GPL-утилита смены пароля не линкуется в ядро программы, а запускается как самостоятельный exe).
        void Instrument(string resZip, string mainExe)
        {
            try
            {
                string exe = Core.Instrument(resZip, mainExe);
                if (exe == null) { MessageBox.Show(this, "Инструмент не встроен в эту сборку.", "Нет инструмента", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
        void ShowSel() { var b = Sel(); conn.Text = b == null ? "" : b.Connect; }
        readonly ComboBox cbRel = new ComboBox();
        bool zapoln;
        // Список релизов: сначала те, где есть ibsrv. Остальные видны с подписью «нет ibsrv», выбрать их нельзя: окно скажет, что сделать.
        List<string> bezIbsrv = new List<string>();
        void Relizy()
        {
            zapoln = true;
            cbRel.Items.Clear(); cbRel.Items.Add("Релиз: как у базы");
            foreach (var n in platforms.Select(p => Path.GetFileName(p)).Distinct()) cbRel.Items.Add(n);
            bezIbsrv = Opcii.BezIbsrv ? new List<string>() : Core.Platforms(false).Where(p => !platforms.Contains(p)).ToList();
            foreach (var p in bezIbsrv) cbRel.Items.Add(Path.GetFileName(p) + (Core.Is32(p) ? " x86" : "") + " - нет ibsrv");
            int i = Opcii.Platform == "" ? 0 : cbRel.Items.IndexOf(Opcii.Platform);
            if (i < 0) { i = 0; Opcii.Platform = ""; }
            cbRel.SelectedIndex = i; zapoln = false;
        }
        void Vybor()
        {
            try { Opcii.Save(); } catch (Exception ex) { Err(ex); }
            var b = Sel(); if (b == null) { Status(""); return; }
            var p = Core.PickPlatform(b, Opcii.Platform);
            Status(p == null ? "Для этой базы такой платформы нет." : "База откроется в 1С " + Core.Title(p));
        }
        // Сервер базы уже работает на другом релизе, а выбран новый: перезапустить? false - ничего не открывать.
        bool Smena(Baza b)
        {
            string run = Core.RunningPlatform(b), want = Core.PickPlatform(b, Opcii.Platform);
            if (run == null || want == null || Core.Cmp(Core.Ver(run), Core.Ver(want)) == 0 || (Opcii.Platform == "" && b.Version == "")) return true;
            var r = MessageBox.Show(this, "Сервер базы работает на 1С " + Path.GetFileName(run) + ", а выбрана " + Path.GetFileName(want) + ".\r\n\r\nПерезапустить сервер на выбранной? Открытые сеансы базы закроются.\r\nНет - открыть на " + Path.GetFileName(run) + ".", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) { UseWaitCursor = true; try { Core.StopServer(b); } finally { UseWaitCursor = false; } RefreshState(); }
            return true;
        }
        void Status(string s) { if (InvokeRequired) BeginInvoke(new Action(() => status.Text = s)); else status.Text = s; }
        void Lock(bool on) { busy = on; bEnt.Enabled = bDes.Enabled = bPub.Enabled = bStop.Enabled = !on; UseWaitCursor = on; }
        // Все ошибки идут сюда: в журнал и, если человек согласен, разработчику.
        bool oknoOshibki; readonly HashSet<string> pokazano = new HashSet<string>();
        void Err(Exception ex, Baza b = null)
        {
            b = b ?? Sel();
            Core.Zhurnal("Ошибка" + (b != null ? ": " + b.Name : "") + ": " + ex.GetType().Name + ": " + ex.Message);
            if (Opcii.Otchety == "net") { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            string t = Otchet.Sobrat(ex, b);
            if (Opcii.Otchety == "da")
            {
                Otchet.Otpravit(t, (n, p) => Status(n != null ? "Журнал ошибки отправлен разработчику, номер " + n + "." : "Журнал ошибки не отправился: " + p));
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return;
            }
            using (var f = new OshibkaOkno(ex.Message, t)) f.ShowDialog(this);
        }
        // Ошибка, которую никто не поймал. Таймер мог бы показывать её каждые 4 секунды, поэтому одна и та же - один раз за запуск.
        public void Neozhidannaya(Exception ex)
        {
            if (oknoOshibki || !pokazano.Add(ex.GetType().Name + ex.StackTrace)) { Core.Zhurnal("Повтор ошибки: " + ex.Message); return; }
            oknoOshibki = true; try { Err(ex); } finally { oknoOshibki = false; }
        }
        string PlatformFor(Baza b)
        {
            string run = Core.RunningPlatform(b), want = Core.PickPlatform(b, Opcii.Platform);
            return run != null && (want == null || Core.Cmp(Core.Ver(run), Core.Ver(want)) != 0) ? run : want;
        }

        void Run(Baza b, Action<Porty, string> after)
        {
            if (b == null) return;
            if (Opcii.BezIbsrv) // публикация и ссылки: без сервера их некому отдавать
            {
                if (MessageBox.Show(this, "Веб-клиент, OData, ссылки и публикация работают только через ibsrv. Переключить режим?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Rezhim(false); if (Opcii.BezIbsrv) return;
            }
            if (!b.CanServe)
            {
                MessageBox.Show(this, "«" + b.Name + "» подключена к кластеру 1С (" + b.Connect + ").\r\nОткройте её обычной 1С. Чтобы открыть её через автономный сервер, добавьте её как SQL-базу (нужна лицензия разработчика).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string platform = PlatformFor(b);
            if (platform == null && (platforms = Core.Platforms()).Count > 0) { Relizy(); platform = PlatformFor(b); } // 1С поставили, пока окно открыто
            if (platform == null && platforms.Count == 0)
            {
                using (var f = new Podskazka()) f.ShowDialog(this);
                return;
            }
            if (platform == null) { Err(new Exception("Нет подходящей платформы 1С. Версия у базы: " + (b.Version == "" ? "любая" : b.Version) + ". Выберите другой релиз справа, в списке «Платформа 1С»."), b); return; }
            Lock(true);
            Func<string> ask = () => (string)Invoke(new Func<string>(() => Dlg.Password(this, "Пароль СУБД: " + b.DbServer + " / " + b.DbName)));
            new Thread(() =>
            {
                try
                {
                    var p = Core.StartServer(b, platform, Status, ask);
                    Status("Сервер «" + b.Name + "» работает: http://127.0.0.1:" + p.Http + "  (" + Core.Title(platform) + ")");
                    BeginInvoke(new Action(() => { try { after(p, platform); } catch (Exception ex) { Err(ex, b); } }));
                }
                catch (OperationCanceledException) { Status(""); }
                catch (Zanyato z) { Status(""); BeginInvoke(new Action(() => Zanyata(b, z, after))); }
                catch (Exception ex) { Status(""); BeginInvoke(new Action(() => Err(ex, b))); }
                finally { BeginInvoke(new Action(() => { Lock(false); RefreshState(); })); }
            }) { IsBackground = true }.Start();
        }

        // База открыта в другом месте. Чужой ibsrv окна не имеет, поэтому предлагаем остановить его отсюда.
        void Zanyata(Baza b, Zanyato z, Action<Porty, string> after)
        {
            if (z.Server == 0) { MessageBox.Show(this, z.Message + "\r\n\r\nЗакройте базу там и попробуйте снова.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (MessageBox.Show(this, z.Message + "\r\n\r\nЭто другой автономный сервер. Остановить его и открыть базу здесь? Открытые в нём сеансы закроются.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Lock(true); Status("Останавливаю другой сервер...");
            new Thread(() =>
            {
                bool ok = false; try { ok = Core.StopChuzhoj(z.Server); } catch (Exception ex) { Core.Zhurnal("Ошибка: " + ex.Message); }
                BeginInvoke(new Action(() => { Lock(false); Status(""); if (ok) Run(b, after); else MessageBox.Show(this, "Другой сервер не закрылся, PID " + z.Server + ". Закройте его в диспетчере задач.", Text); }));
            }) { IsBackground = true }.Start();
        }

        // ---------- режим: через ibsrv или обычной 1С ----------
        void NadpisiRezhima()
        {
            bRezh.Text = Opcii.BezIbsrv ? "Работать через ibsrv" : "Работать без ibsrv";
            warn.Text = Opcii.BezIbsrv ? "Режим без ibsrv: базы открывает обычная 1С, лицензия нужна ваша. Веб-клиента, OData и публикации в этом режиме нет."
                : "Только для разработки и тестов. Без лицензии - файловые базы, до 3 сеансов. Реальный учёт через ibsrv без лицензии запрещён 1С.";
        }
        void Rezhim(bool bez)
        {
            if (!bez && Core.Platforms(true).Count == 0) { using (var f = new Podskazka()) f.ShowDialog(this); return; }
            Opcii.BezIbsrv = bez; platforms = Core.Platforms(); Relizy(); NadpisiRezhima(); Vybor(); RefreshState();
            Status(bez ? "Базы открывает обычная 1С." : "Базы открывает автономный сервер ibsrv.");
        }
        void GoObychno(Baza b, bool designer)
        {
            try
            {
                if (b.IsSql) { MessageBox.Show(this, "SQL-базу из этого списка открывает только ibsrv. Обычной 1С нужна база в кластере.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                string pl = Core.PickPlatform(b, Opcii.Platform);
                if (pl == null && (platforms = Core.Platforms()).Count > 0) { Relizy(); pl = Core.PickPlatform(b, Opcii.Platform); }
                if (pl == null) { MessageBox.Show(this, platforms.Count == 0 ? "1С на этом компьютере не найдена." : "Нет подходящей платформы 1С. Выберите другой релиз справа.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                if (Core.IsRunning(b))
                {
                    if (MessageBox.Show(this, "Базу держит её сервер ibsrv. Остановить его и открыть обычной 1С? Открытые сеансы закроются.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    UseWaitCursor = true; try { Core.StopServer(b); } finally { UseWaitCursor = false; } RefreshState();
                }
                Core.RunObychno(b, pl, designer); Status("Открываю «" + b.Name + "» в 1С " + Core.Title(pl) + " без ibsrv.");
            }
            catch (Exception ex) { Err(ex, b); }
        }

        void Go(bool designer)
        {
            var b = Sel(); if (b == null) return;
            if (Opcii.BezIbsrv) { GoObychno(b, designer); return; }
            if (b.CanServe && !Smena(b)) return;
            string platform = PlatformFor(b);
            if (designer && platform != null && !Core.DesignerDirect(platform))
            {
                if (b.IsSql) { MessageBox.Show(this, "На платформе " + Path.GetFileName(platform) + " Конфигуратор не подключается к автономному серверу. Нужна 8.3.23 или новее.", Text); return; }
                if (MessageBox.Show(this, "На платформе " + Path.GetFileName(platform) + " Конфигуратор не подключается к автономному серверу (нужна 8.3.23+).\r\nОстановить сервер базы и открыть Конфигуратор прямо в файловую базу?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Core.StopServer(b); RefreshState(); Core.RunDesignerFile(b, platform); return;
            }
            Run(b, (p, pl) => Core.RunClient(b, pl, p, designer));
        }

        // Для чтения по COM годится любая найденная 1С, не только с ibsrv.
        string PlatformaIi(Baza b) { string p = Core.PickPlatform(b, Opcii.Platform); return p ?? Core.Platforms(false).FirstOrDefault(); }
        void Kopirovat()
        {
            var b = Sel(); if (b == null || busy) return;
            if (string.IsNullOrEmpty(b.FilePath)) { MessageBox.Show(this, "Копию в zip программа делает только для файловых баз. SQL-базу копируйте средствами SQL Server.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (Core.IsRunning(b))
            {
                if (MessageBox.Show(this, "Базу держит её сервер ibsrv. Остановить его и сделать копию? Открытые сеансы закроются, сначала сохраните работу.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                UseWaitCursor = true; try { Core.StopServer(b); } catch (Exception ex) { Err(ex, b); return; } finally { UseWaitCursor = false; }
            }
            using (var f = new FolderBrowserDialog { Description = "Куда положить копию «" + b.Name + "». Лучше на другой диск.", SelectedPath = Opcii.Kopii })
            {
                if (f.ShowDialog(this) != DialogResult.OK) return; Opcii.Kopii = f.SelectedPath; try { Opcii.Save(); } catch { }
            }
            string papka = Opcii.Kopii; Lock(true); Status("Копирую «" + b.Name + "»...");
            new Thread(() =>
            {
                try { string z = Kopiya.Sdelat(b, papka, p => Status("Копирую «" + b.Name + "»: " + p + " %")); Status("Копия готова и проверена: " + z); Core.Zhurnal("Копия: " + b.Name + " | " + new FileInfo(z).Length / 1048576 + " МБ"); }
                catch (Exception ex) { Status(""); BeginInvoke(new Action(() => Err(ex, b))); }
                finally { BeginInvoke(new Action(() => { Lock(false); RefreshState(); })); }
            }) { IsBackground = true }.Start();
        }
        void Pub() { Pub(Sel()); }
        void Pub(Baza b)
        {
            Run(b, (p, pl) =>
            {
                using (var f = new Publikaciya(b, p)) if (f.ShowDialog(this) != DialogResult.Retry) return;
                // Доступ по сети сменили: сервер слушает по-новому только после перезапуска.
                Lock(true); Status("Перезапускаю сервер «" + b.Name + "»...");
                new Thread(() =>
                {
                    bool ok = false;
                    try { Core.StopServer(b); ok = true; }
                    catch (Exception ex) { Status(""); BeginInvoke(new Action(() => Err(ex, b))); }
                    finally { BeginInvoke(new Action(() => { Lock(false); RefreshState(); if (ok) Pub(b); })); }
                }) { IsBackground = true }.Start();
            });
        }

        void StopSel()
        {
            var b = Sel(); if (b == null) return;
            if (!Core.IsRunning(b)) { Status("Сервер «" + b.Name + "» не запущен."); return; }
            if (MessageBox.Show(this, "Остановить сервер базы «" + b.Name + "»?\r\nОткрытые сеансы этой базы закроются - сначала сохраните работу.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Lock(true); Status("Останавливаю сервер «" + b.Name + "»...");
            new Thread(() =>
            {
                try
                {
                    bool soft = Core.StopServer(b);
                    Status("Сервер «" + b.Name + "» остановлен" + (soft ? "." : " принудительно."));
                }
                catch (Exception ex) { Status(""); BeginInvoke(new Action(() => Err(ex, b))); }
                finally { BeginInvoke(new Action(() => { Lock(false); RefreshState(); })); }
            }) { IsBackground = true }.Start();
        }

        void Add()
        {
            var b = Dlg.EditBase(this, null, platforms);
            if (b == null) return;
            if (bases.Any(x => string.Equals(x.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase))) { MessageBox.Show(this, "Эта база уже есть в списке.", Text); return; }
            try { Core.AddFileBase(b); } catch (Exception ex) { Err(ex); return; }
            Reload();
            int i = bases.FindIndex(x => string.Equals(x.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) { list.SelectedIndices.Clear(); list.Items[i].Selected = true; list.EnsureVisible(i); }
        }

        void AddSql()
        {
            var b = Dlg.SqlBase(this, platforms);
            if (b == null) return;
            Core.AddSqlBase(b);
            Reload();
        }

        void Edit()
        {
            var b = Sel(); if (b == null) return;
            if (Core.IsRunning(b)) { MessageBox.Show(this, "Сервер базы «" + b.Name + "» работает. Сначала остановите его, потом меняйте настройки базы.", Text); return; }
            var nw = Dlg.EditBase(this, b, platforms);
            if (nw == null) return;
            try { Core.SaveBase(b, nw); Status("Изменено: " + nw.Name + ". Копия прежнего списка сохранена рядом с ним."); } catch (Exception ex) { Err(ex); }
            Reload();
            int i = bases.FindIndex(x => x.Name == nw.Name); if (i >= 0) { list.SelectedIndices.Clear(); list.Items[i].Selected = true; }
        }

        void Del()
        {
            var b = Sel(); if (b == null) return;
            if (Core.IsRunning(b)) { MessageBox.Show(this, "Сервер базы «" + b.Name + "» работает. Сначала остановите его.", Text); return; }
            if (MessageBox.Show(this, "Удалить «" + b.Name + "» из списка?\r\n\r\nСама база и её файлы останутся на диске. Копия списка сохранится рядом с ним, вернуть можно из неё.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { Core.SaveBase(b, null); Status("«" + b.Name + "» убрана из списка. Файлы базы не тронуты."); } catch (Exception ex) { Err(ex); }
            Reload();
        }

        // Навигационная ссылка 1С: e1cib/... или e1c://filev/<папка>#e1cib/... (в 1С: «Получить ссылку», Shift+F11).
        void GoLink()
        {
            string s = Dlg.Ask(this, "Перейти по ссылке", "Навигационная ссылка 1С (в 1С: «Получить ссылку», Shift+F11). Откроется в веб-клиенте:");
            if (string.IsNullOrEmpty(s)) return;
            var b = Sel();
            var m = Regex.Match(s, @"^e1c://filev?/([^#]+)#", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                // 1С пишет путь как C/Базы/Demo (без двоеточия) и может добавить ?Z=...
                string path = Uri.UnescapeDataString(m.Groups[1].Value.Split('?')[0]).Replace('/', '\\').TrimEnd('\\');
                path = Regex.Replace(path, @"^([A-Za-z])\\", "$1:\\");
                int i = bases.FindIndex(x => x.FilePath != null && string.Equals(x.FilePath.TrimEnd('\\'), path, StringComparison.OrdinalIgnoreCase));
                if (i < 0) { MessageBox.Show(this, "Базы из ссылки нет в списке: " + path, Text); return; }
                b = bases[i]; list.SelectedIndices.Clear(); list.Items[i].Selected = true;
            }
            string nav = s.Contains("#") ? s.Substring(s.IndexOf('#') + 1) : s;
            if (!nav.StartsWith("e1cib/", StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, "Ссылка должна начинаться с e1cib/ или e1c://.", Text); return; }
            if (b == null) { MessageBox.Show(this, "Выберите базу в списке.", Text); return; }
            Run(b, (p, pl) => Core.RunClient(b, pl, p, false, nav));
        }

        void OnClosing(object s, FormClosingEventArgs e)
        {
            var run = bases.Where(Core.IsRunning).ToList();
            if (run.Count == 0 || Opcii.OnExit == "keep") return;
            if (Opcii.OnExit == "stop") { UseWaitCursor = true; foreach (var b in run) Core.StopServer(b); return; }
            var r = MessageBox.Show(this, "Работают серверы баз: " + string.Join(", ", run.Select(b => b.Name)) + ".\r\n\r\nОстановить их?\r\nДа - остановить (сеансы закроются), Нет - оставить работать.", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) { e.Cancel = true; return; }
            if (r == DialogResult.Yes) { UseWaitCursor = true; foreach (var b in run) Core.StopServer(b); }
        }
    }

    static class Program
    {
        // Команды для скриптов и ИИ-агентов (окна нет, итог - код выхода, журнал и файл otvet.txt):
        //   DevZapusk.exe --list                  список баз и состояние серверов
        //   DevZapusk.exe --start "<имя базы>"    поднять сервер файловой базы, адреса в otvet.txt
        //   DevZapusk.exe --stop  "<имя базы>"    штатно остановить сервер базы
        //   DevZapusk.exe --stop-all              остановить все серверы программы
        static int Cli(string[] args)
        {
            string otvet = Path.Combine(Core.Home, "otvet.txt"); Opcii.BezIbsrv = false; // команды управляют серверами ibsrv
            var sb = new StringBuilder();
            int code = 0;
            var all = Core.ReadBases();
            Func<string, Baza> find = n => all.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
            try
            {
                switch (args[0])
                {
                    case "--list":
                        foreach (var b in all)
                        {
                            var p = Core.GetPorts(b, false);
                            bool run = Core.IsRunning(b);
                            sb.AppendLine(b.Name + "\t" + (!b.CanServe ? "кластер" : run ? "работает" : "остановлен") + "\t" + (run && p != null ? "http://127.0.0.1:" + p.Http : "") + "\t" + b.Connect);
                        }
                        break;
                    case "--start":
                    {
                        var b = find(args.Length > 1 ? args[1] : "");
                        if (b == null) { sb.AppendLine("Нет базы: " + (args.Length > 1 ? args[1] : "")); code = 2; break; }
                        if (b.IsSql) { sb.AppendLine("SQL-базу из командной строки не запускаю: нужен пароль СУБД. Запустите из окна."); code = 3; break; }
                        string pl = Core.RunningPlatform(b) ?? Core.PickPlatform(b, Opcii.Platform);
                        var p = Core.StartServer(b, pl, s => { }, () => null);
                        sb.AppendLine("http://127.0.0.1:" + p.Http);
                        sb.AppendLine("odata=http://127.0.0.1:" + p.Http + "/odata/standard.odata/");
                        sb.AppendLine("Srvr=\"127.0.0.1:" + p.Reg + "\";Ref=\"" + Core.IbName(p) + "\";");
                        sb.AppendLine("platforma=" + pl);
                        break;
                    }
                    case "--stop":
                    {
                        var b = find(args.Length > 1 ? args[1] : "");
                        if (b == null) { sb.AppendLine("Нет базы: " + (args.Length > 1 ? args[1] : "")); code = 2; break; }
                        sb.AppendLine(Core.StopServer(b) ? "остановлен штатно" : "остановлен принудительно");
                        break;
                    }
                    case "--stop-all":
                        foreach (var b in all.Where(Core.IsRunning)) sb.AppendLine(b.Name + ": " + (Core.StopServer(b) ? "штатно" : "принудительно"));
                        break;
                    default: sb.AppendLine("Команды: --list, --start <имя>, --stop <имя>, --stop-all"); code = 2; break;
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("Ошибка: " + ex.Message); code = 1; Core.Zhurnal("Ошибка: " + ex.Message);
                if (Opcii.Otchety == "da") using (var zhdu = new ManualResetEvent(false)) { Otchet.Otpravit(Otchet.Sobrat(ex, find(args.Length > 1 ? args[1] : "")), (n, p) => zhdu.Set()); zhdu.WaitOne(20000); }
            }
            try { File.WriteAllText(otvet, sb.ToString(), new UTF8Encoding(true)); } catch { }
            Core.Zhurnal("Команда " + string.Join(" ", args) + " -> код " + code);
            return code;
        }

        [STAThread]
        static int Main(string[] args)
        {
            Directory.CreateDirectory(Core.Home);
            Opcii.Load();
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2: старый .NET сам его не включает
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { var ex = e.ExceptionObject as Exception; if (ex != null) Otchet.Upala(ex); };
            if (args.Length > 1 && args[0] == "--com") return Licenzii.ComDochernij(args[1]);
            if (args.Length > 1 && args[0] == "--com-sluga") { int k = 0; var pt = new Thread(() => k = ComSluga.Rabotat(args[1])); pt.SetApartmentState(ApartmentState.MTA); pt.Start(); pt.Join(); return k; }
            if (args.Length > 0 && args[0].StartsWith("--"))
            {
                if (!File.Exists(Soglasie.Flag)) { File.WriteAllText(Path.Combine(Core.Home, "otvet.txt"), "Сначала откройте программу и примите условия (только для разработки).", new UTF8Encoding(true)); return 4; }
                return Cli(args);
            }
            Glavnoe okno = null;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => { if (okno != null && !okno.IsDisposed) okno.Neozhidannaya(e.Exception); else { Otchet.Upala(e.Exception); Application.Exit(); } };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (!File.Exists(Soglasie.Flag))
            {
                using (var f = new Soglasie())
                    if (f.ShowDialog() != DialogResult.OK) return 0;
                File.WriteAllText(Soglasie.Flag, "Согласие принято " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + ", пользователь Windows " + Environment.UserName + "\r\n", Encoding.UTF8);
                Core.Zhurnal("Согласие «только для разработки» принято: " + Environment.UserName);
            }
            Otchet.PoslePadeniya();
            if (Podskazka.Nuzhna) using (var f = new Podskazka()) f.ShowDialog();
            Core.Zhurnal("Запуск: " + Versiya.Imya);
            okno = new Glavnoe();
            Application.Run(okno);
            return 0;
        }
    }
}
