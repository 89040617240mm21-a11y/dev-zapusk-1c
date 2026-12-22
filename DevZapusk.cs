// Запуск 1С разработчика (DevZapusk) - открывает базы из списка 1С через автономный сервер ibsrv.
// Только для разработки и тестов. Чат 8008, ответы 40359-40361, 22.12.2026.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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

[assembly: AssemblyTitle("Запуск 1С разработчика")]
[assembly: AssemblyProduct("Запуск 1С разработчика")]
[assembly: AssemblyDescription("Открывает базы 1С через автономный сервер ibsrv. Только для разработки и тестов.")]
[assembly: AssemblyCompany("Михаил Новиков")]
[assembly: AssemblyCopyright("Михаил Новиков, 2026")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace DevZapusk
{
    class Baza
    {
        public string Name = "", Connect = "", Id = "", Version = "", App = "", AddParams = "";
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

    static class Core
    {
        public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevZapusk1C");
        public static readonly string V8i = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"1C\1CEStart\ibases.v8i");
        public static readonly string SqlList = Path.Combine(Home, "sql-bazy.txt");
        public static readonly string Log = Path.Combine(Home, "zhurnal.txt");

        public static void Zhurnal(string s)
        {
            try { Directory.CreateDirectory(Home); File.AppendAllText(Log, DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + "  " + s + "\r\n", Encoding.UTF8); } catch { }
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
                        AddParams = p.Length > 6 ? p[6] : "", Connect = "SQL: " + p[1] + " " + p[2] + " / " + p[3] + " (пользователь СУБД " + p[4] + ")" });
                }
            return res;
        }

        public static void AddFileBase(string name, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(V8i));
            if (File.Exists(V8i)) File.Copy(V8i, V8i + ".bak_devzapusk_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            var rnd = new Random();
            var sb = new StringBuilder();
            sb.Append("[" + name + "]\r\nConnect=File=\"" + path + "\";\r\nID=" + Guid.NewGuid() + "\r\n");
            sb.Append("OrderInList=" + (40000 + rnd.Next(9999)) + "\r\nFolder=/\r\nOrderInTree=" + (40000 + rnd.Next(9999)) + "\r\nExternal=0\r\nClientConnectionSpeed=Normal\r\nApp=Auto\r\nWA=1\r\n");
            string old = File.Exists(V8i) ? File.ReadAllText(V8i, Encoding.UTF8) : "";
            if (old.Length > 0 && !old.EndsWith("\n")) old += "\r\n";
            File.WriteAllText(V8i, old + sb.ToString(), new UTF8Encoding(true));
            Zhurnal("Добавлена файловая база " + name + " = " + path);
        }

        public static void AddSqlBase(Baza b)
        {
            Directory.CreateDirectory(Home);
            File.AppendAllText(SqlList, string.Join("|", new[] { b.Name, b.Dbms, b.DbServer, b.DbName, b.DbUser, b.Version, b.AddParams }) + "\r\n", Encoding.UTF8);
            Zhurnal("Добавлена SQL-база " + b.Name + " = " + b.Dbms + " " + b.DbServer + "/" + b.DbName);
        }

        // ---------- платформы 1С (64 и 32 бита) ----------
        public static int[] ParseVer(string s)
        {
            return Regex.Matches(s, @"\d+").Cast<Match>().Select(m => int.Parse(m.Value)).ToArray();
        }
        public static int Cmp(int[] a, int[] b) { for (int i = 0; i < Math.Max(a.Length, b.Length); i++) { int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0; if (x != y) return x.CompareTo(y); } return 0; }

        public static List<string> Platforms()
        {
            var roots = new List<string>();
            foreach (var r in new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetEnvironmentVariable("ProgramW6432"),
                @"C:\Program Files", @"C:\Program Files (x86)" })
                if (!string.IsNullOrEmpty(r)) { var d = Path.Combine(r, "1cv8"); if (!roots.Contains(d, StringComparer.OrdinalIgnoreCase)) roots.Add(d); }
            var l = new List<string>();
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var d in Directory.GetDirectories(root))
                    if (File.Exists(Path.Combine(d, @"bin\ibsrv.exe")) && File.Exists(Path.Combine(d, @"bin\1cv8.exe"))
                        && !l.Contains(d, StringComparer.OrdinalIgnoreCase)) l.Add(d);
            }
            // сначала новее; при равной версии - 64 бита
            l.Sort((a, b) => { int c = -Cmp(ParseVer(Path.GetFileName(a)), ParseVer(Path.GetFileName(b))); return c != 0 ? c : Is32(a).CompareTo(Is32(b)); });
            return l;
        }
        public static bool Is32(string platform) { return platform.IndexOf("(x86)", StringComparison.OrdinalIgnoreCase) >= 0; }
        public static string Title(string platform) { return Path.GetFileName(platform) + (Is32(platform) ? " (32 бита)" : " (64 бита)"); }
        public static int[] Ver(string platform) { return ParseVer(Path.GetFileName(platform)); }

        public static string PickPlatform(Baza b, string forced)
        {
            var all = Platforms();
            if (!string.IsNullOrEmpty(forced) && all.Contains(forced)) return forced;
            if (all.Count == 0) return null;
            if (!string.IsNullOrEmpty(b.Version))
            {
                var want = ParseVer(b.Version);
                foreach (var p in all)
                {
                    var v = Ver(p); bool ok = true;
                    for (int i = 0; i < want.Length; i++) if (i >= v.Length || v[i] != want[i]) { ok = false; break; }
                    if (ok) return p;
                }
            }
            return all[0];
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

        static string Args(Baza b, Porty p, bool full)
        {
            var a = new StringBuilder();
            if (b.IsSql)
                a.Append("--dbms=" + b.Dbms + " --db-server=\"" + b.DbServer + "\" --db-name=\"" + b.DbName + "\" --db-user=\"" + b.DbUser + "\" --request-db-pwd");
            else
                a.Append("--db-path=\"" + b.FilePath + "\"");
            a.Append(" --data=\"" + DataDir(b) + "\" --name=" + IbName(p) + " --http-address=localhost --http-port=" + p.Http);
            a.Append(" --direct-regport=" + p.Reg + " --direct-range=" + p.RangeLo + ":" + p.RangeHi);
            // --schedule-jobs=deny НЕ ставим: типовые (БСП) при входе ждут фоновое задание и клиент висит на заставке (проверено 22.12.2026).
            // Защита копии - окно БСП «Это копия», оно само отключает обмены и почту.
            if (full) a.Append(" --disable-ssh-gate --debug=http --debug-port=" + p.Debug + " --monitor-port=" + p.Monitor);
            return a.ToString();
        }

        // Запуск ibsrv; возвращает порты, когда сервер отвечает по HTTP.
        public static Porty StartServer(Baza b, string platform, Action<string> status, Func<string> askPassword)
        {
            if (!b.CanServe) throw new Exception("Эта база подключена к кластеру 1С (" + b.Connect + "). Откройте её обычной 1С или добавьте как SQL-базу.");
            if (!b.IsSql && !Directory.Exists(b.FilePath)) throw new Exception("Нет папки базы: " + b.FilePath);
            if (Cmp(Ver(platform), new[] { 8, 3, 14 }) < 0) throw new Exception("Автономный сервер есть в 1С с версии 8.3.14. Выбрана " + Path.GetFileName(platform) + ".");
            var p = GetPorts(b, true);
            if (IsRunning(b))
            {
                if (Ready(p)) return p;
                status("Сервер базы уже запускается, жду...");
            }
            else
            {
                string pwd = null;
                if (b.IsSql) { pwd = askPassword(); if (pwd == null) throw new OperationCanceledException(); }
                bool started = false; string tail = "";
                foreach (bool full in new[] { true, false })
                {
                    string ibsrv = Path.Combine(platform, @"bin\ibsrv.exe");
                    Directory.CreateDirectory(DataDir(b));
                    string log = Path.Combine(BaseDir(b), "ibsrv.log");
                    string args = Args(b, p, full);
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
                    try { tail = string.Join("\r\n", File.ReadAllLines(log, Encoding.Default).Reverse().Take(8).Reverse()); } catch { }
                    Zhurnal("Сервер не поднялся (" + (full ? "полные" : "простые") + " параметры): " + tail.Replace("\r\n", " / "));
                }
                if (!started)
                    throw new Exception("Сервер базы не запустился." + (b.IsSql ? " Проверьте сервер СУБД, имя базы, пользователя и пароль, и лицензию разработчика." : " Возможно, база открыта в обычной 1С - закройте её.") + "\r\n\r\n" + tail);
            }
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 180)
            {
                if (Ready(p)) { Zhurnal("Сервер готов: " + b.Name + " порт " + p.Http); return p; }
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

        // Штатная остановка: Ctrl+C в консоль ibsrv (как просит сам сервер), через 20 с - принудительно.
        public static bool StopServer(Baza b)
        {
            int pid = ServerPid(b);
            if (pid == 0) return true;
            Process pr; try { pr = Process.GetProcessById(pid); } catch { return true; }
            bool soft = false;
            lock (ConsoleLock)
            {
                FreeConsole();
                if (AttachConsole((uint)pid))
                {
                    SetConsoleCtrlHandler(IntPtr.Zero, true);
                    soft = GenerateConsoleCtrlEvent(0, 0);
                    Thread.Sleep(500);
                    FreeConsole();
                }
            }
            bool ok = pr.WaitForExit(soft ? 20000 : 0);
            lock (ConsoleLock) SetConsoleCtrlHandler(IntPtr.Zero, false);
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

        public static void RunClient(Baza b, string platform, Porty p, bool designer)
        {
            string bin = Path.Combine(platform, "bin");
            string exe, args;
            if (designer)
            {
                exe = Path.Combine(bin, "1cv8.exe");
                args = "DESIGNER /S\"127.0.0.1:" + p.Reg + "\\" + IbName(p) + "\"";
            }
            else
            {
                bool thick = b.App.Equals("ThickClient", StringComparison.OrdinalIgnoreCase);
                exe = Path.Combine(bin, thick ? "1cv8.exe" : "1cv8c.exe");
                args = "ENTERPRISE /WS\"http://127.0.0.1:" + p.Http + "\"";
            }
            if (!string.IsNullOrEmpty(b.AddParams)) args += " " + b.AddParams;
            Zhurnal((designer ? "Конфигуратор: " : "Предприятие: ") + b.Name + " | " + exe + " " + args);
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }

        // Конфигуратор напрямую в файловую базу (старые платформы, где нет прямого подключения к ibsrv).
        public static void RunDesignerFile(Baza b, string platform)
        {
            string exe = Path.Combine(platform, @"bin\1cv8.exe");
            string args = "DESIGNER /F\"" + b.FilePath + "\"" + (string.IsNullOrEmpty(b.AddParams) ? "" : " " + b.AddParams);
            Zhurnal("Конфигуратор (файл): " + b.Name + " | " + exe + " " + args);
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
            StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(580, 380);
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
            Controls.AddRange(new Control[] { t, cb, ok, no });
            AcceptButton = ok; CancelButton = no;
        }
    }

    // ---------- окно публикации ----------
    class Publikaciya : Form
    {
        public Publikaciya(string name, Porty p)
        {
            Text = "Публикация: " + name;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(620, 300);
            Font = new Font("Segoe UI", 9.5f); BackColor = Color.White;
            string root = "http://127.0.0.1:" + p.Http;
            var rows = new[] {
                new[] { "Веб-клиент (браузер)", root + "/ru_RU/" },
                new[] { "Тонкий клиент «На веб-сервере»", root },
                new[] { "OData", root + "/odata/standard.odata/" },
                new[] { "HTTP-сервисы", root + "/hs/<имя сервиса>/" },
                new[] { "Веб-сервисы", root + "/ws/<имя сервиса>?wsdl" },
                new[] { "Конфигуратор, толстый клиент", "Srvr=\"127.0.0.1:" + p.Reg + "\";Ref=\"" + Core.IbName(p) + "\";" },
            };
            int y = 14;
            foreach (var r in rows)
            {
                Controls.Add(new Label { Left = 14, Top = y + 4, Width = 220, Text = r[0] });
                Controls.Add(new TextBox { Left = 236, Top = y, Width = 290, Text = r[1], ReadOnly = true, BackColor = Color.White });
                string val = r[1];
                var bc = new Button { Left = 532, Top = y - 1, Width = 74, Height = 26, Text = val.StartsWith("http") && !val.Contains("<") ? "Открыть" : "Копировать" };
                bc.Click += (s, e) => { if (bc.Text == "Открыть") Process.Start(val); else Clipboard.SetText(val); };
                Controls.Add(bc);
                y += 34;
            }
            Controls.Add(new Label { Left = 14, Top = y + 2, Width = 590, Height = 52, ForeColor = Color.DimGray,
                Text = "Публикует сам сервер базы: IIS и Apache не нужны. Адреса работают на этом компьютере, пока сервер запущен. OData отвечает, если в базе включён состав OData. Доступ снаружи по 443 - через обратный прокси (nginx, IIS ARR) на этот порт." });
            var close = new Button { Text = "Закрыть", Left = 506, Top = 262, Width = 100, Height = 28, DialogResult = DialogResult.OK };
            Controls.Add(close); AcceptButton = close;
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

        public static Baza SqlBase(IWin32Window owner)
        {
            using (var f = new Form { Text = "SQL-база (нужна лицензия разработчика)", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(440, 290), Font = new Font("Segoe UI", 9.5f) })
            {
                var dbms = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; dbms.Items.AddRange(new object[] { "MSSQLServer", "PostgreSQL" }); dbms.SelectedIndex = 0;
                var name = new TextBox(); var srv = new TextBox { Text = "localhost" }; var db = new TextBox(); var user = new TextBox { Text = "sa" }; var ver = new TextBox();
                var rows = new Control[][] { new Control[] { new Label { Text = "Название в списке" }, name }, new Control[] { new Label { Text = "СУБД" }, dbms },
                    new Control[] { new Label { Text = "Сервер СУБД" }, srv }, new Control[] { new Label { Text = "Имя базы в СУБД" }, db },
                    new Control[] { new Label { Text = "Пользователь СУБД" }, user }, new Control[] { new Label { Text = "Версия 1С (пусто - новейшая)" }, ver } };
                int y = 14;
                foreach (var r in rows) { r[0].Left = 14; r[0].Top = y + 3; r[0].Width = 190; r[1].Left = 210; r[1].Top = y; r[1].Width = 214; f.Controls.AddRange(r); y += 34; }
                var ok = new Button { Text = "Добавить", Left = 242, Top = 250, Width = 88, DialogResult = DialogResult.OK };
                var no = new Button { Text = "Отмена", Left = 336, Top = 250, Width = 88, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                if (f.ShowDialog(owner) != DialogResult.OK || db.Text.Trim() == "") return null;
                return new Baza { Name = name.Text.Trim() == "" ? db.Text.Trim() + " (SQL)" : name.Text.Trim(), Dbms = (string)dbms.SelectedItem,
                    DbServer = srv.Text.Trim(), DbName = db.Text.Trim(), DbUser = user.Text.Trim(), Version = ver.Text.Trim() };
            }
        }
    }

    // ---------- главное окно ----------
    class Glavnoe : Form
    {
        ListView list = new ListView();
        Label conn = new Label(), status = new Label(), warn = new Label();
        ComboBox plat = new ComboBox();
        List<Baza> bases = new List<Baza>();
        List<string> platforms = Core.Platforms();
        Button bEnt, bDes, bPub, bStop;
        bool busy;

        public Glavnoe()
        {
            Text = "Запуск 1С разработчика";
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(660, 520);
            MinimumSize = new Size(580, 470);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var cap = new Label { Text = "Информационные базы", Left = 16, Top = 12, Width = 300, ForeColor = Color.FromArgb(0, 128, 60) };
            list.Left = 16; list.Top = 32; list.Width = 420; list.Height = 380;
            list.View = View.Details; list.FullRowSelect = true; list.HideSelection = false; list.MultiSelect = false;
            list.HeaderStyle = ColumnHeaderStyle.None; list.Columns.Add("Имя", 300); list.Columns.Add("Сервер", 110);
            list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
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

            conn.Left = 16; conn.Top = 418; conn.Width = 620; conn.Height = 18; conn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            status.Left = 16; status.Top = 438; status.Width = 620; status.Height = 18; status.ForeColor = Color.FromArgb(110, 60, 170);
            status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            warn.Left = 16; warn.Top = 464; warn.Width = 430; warn.Height = 44; warn.ForeColor = Color.Firebrick;
            warn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            warn.Text = "Только для разработки и тестов. Без лицензии - файловые базы, до 3 сеансов. Реальный учёт через эту программу запрещён лицензией 1С.";

            int x = 450, w = 194;
            bEnt = Btn("1С:Предприятие", x, 32, w, (s, e) => Go(false)); bEnt.Font = new Font(Font, FontStyle.Bold);
            bDes = Btn("Конфигуратор", x, 66, w, (s, e) => Go(true));
            bPub = Btn("Публикация...", x, 114, w, (s, e) => Pub());
            bStop = Btn("Остановить сервер", x, 148, w, (s, e) => StopSel());
            Btn("Добавить файловую...", x, 196, w, (s, e) => Add());
            Btn("Добавить SQL-базу...", x, 230, w, (s, e) => AddSql());
            Btn("Обновить список", x, 264, w, (s, e) => Reload());
            var lp = new Label { Text = "Платформа 1С:", Left = x, Top = 308, Width = w, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            plat.Left = x; plat.Top = 328; plat.Width = w; plat.DropDownStyle = ComboBoxStyle.DropDownList; plat.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            plat.Items.Add("Авто (как в списке 1С)");
            foreach (var p in platforms) plat.Items.Add(Core.Title(p));
            plat.SelectedIndex = 0;
            Btn("Журнал", x, 366, w, (s, e) => { if (File.Exists(Core.Log)) Process.Start("notepad.exe", "\"" + Core.Log + "\""); });
            var bx = Btn("Выход", x, 476, w, (s, e) => Close()); bx.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;

            Controls.AddRange(new Control[] { cap, list, conn, status, warn, lp, plat });
            if (platforms.Count == 0) status.Text = "Не найдена платформа 1С с автономным сервером (ibsrv.exe, версия 8.3.14 и новее).";
            Reload();
            var t = new System.Windows.Forms.Timer { Interval = 4000 };
            t.Tick += (s, e) => { if (!busy) RefreshState(); };
            t.Start();
            FormClosing += OnClosing;
        }

        Button Btn(string text, int x, int y, int w, EventHandler h)
        {
            var b = new Button { Text = text, Left = x, Top = y, Width = w, Height = 28, Anchor = AnchorStyles.Top | AnchorStyles.Right, FlatStyle = FlatStyle.System };
            b.Click += h; Controls.Add(b); return b;
        }

        void Reload()
        {
            string keep = Sel() != null ? Sel().Name : null;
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
        void ShowSel() { var b = Sel(); conn.Text = b == null ? "" : b.Connect; }
        string Forced() { return plat.SelectedIndex <= 0 ? null : platforms[plat.SelectedIndex - 1]; }
        void Status(string s) { if (InvokeRequired) BeginInvoke(new Action(() => status.Text = s)); else status.Text = s; }
        void Lock(bool on) { busy = on; bEnt.Enabled = bDes.Enabled = bPub.Enabled = bStop.Enabled = !on; UseWaitCursor = on; }
        void Err(Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        string PlatformFor(Baza b) { return Core.RunningPlatform(b) ?? Core.PickPlatform(b, Forced()); }

        void Run(Baza b, Action<Porty, string> after)
        {
            if (b == null) return;
            if (!b.CanServe)
            {
                MessageBox.Show(this, "«" + b.Name + "» подключена к кластеру 1С (" + b.Connect + ").\r\nОткройте её обычной 1С. Чтобы открыть её через автономный сервер, добавьте её как SQL-базу (нужна лицензия разработчика).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string platform = PlatformFor(b);
            if (platform == null) { MessageBox.Show(this, "Не найдена платформа 1С с ibsrv.exe в Program Files\\1cv8 или Program Files (x86)\\1cv8.", Text); return; }
            Lock(true);
            Func<string> ask = () => (string)Invoke(new Func<string>(() => Dlg.Password(this, "Пароль СУБД: " + b.DbServer + " / " + b.DbName)));
            new Thread(() =>
            {
                try
                {
                    var p = Core.StartServer(b, platform, Status, ask);
                    Status("Сервер «" + b.Name + "» работает: http://127.0.0.1:" + p.Http + "  (" + Core.Title(platform) + ")");
                    BeginInvoke(new Action(() => { try { after(p, platform); } catch (Exception ex) { Err(ex); } }));
                }
                catch (OperationCanceledException) { Status(""); }
                catch (Exception ex) { Core.Zhurnal("Ошибка: " + b.Name + ": " + ex.Message); Status(""); BeginInvoke(new Action(() => Err(ex))); }
                finally { BeginInvoke(new Action(() => { Lock(false); RefreshState(); })); }
            }) { IsBackground = true }.Start();
        }

        void Go(bool designer)
        {
            var b = Sel(); if (b == null) return;
            string platform = PlatformFor(b);
            if (designer && platform != null && !Core.DesignerDirect(platform))
            {
                if (b.IsSql) { MessageBox.Show(this, "На платформе " + Path.GetFileName(platform) + " Конфигуратор не подключается к автономному серверу. Нужна 8.3.23 или новее.", Text); return; }
                if (MessageBox.Show(this, "На платформе " + Path.GetFileName(platform) + " Конфигуратор не подключается к автономному серверу (нужна 8.3.23+).\r\nОстановить сервер базы и открыть Конфигуратор прямо в файловую базу?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Core.StopServer(b); RefreshState(); Core.RunDesignerFile(b, platform); return;
            }
            Run(b, (p, pl) => Core.RunClient(b, pl, p, designer));
        }

        void Pub() { var b = Sel(); Run(b, (p, pl) => { using (var f = new Publikaciya(b.Name, p)) f.ShowDialog(this); }); }

        void StopSel()
        {
            var b = Sel(); if (b == null) return;
            if (!Core.IsRunning(b)) { Status("Сервер «" + b.Name + "» не запущен."); return; }
            if (MessageBox.Show(this, "Остановить сервер базы «" + b.Name + "»?\r\nОткрытые сеансы этой базы закроются - сначала сохраните работу.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Lock(true); Status("Останавливаю сервер «" + b.Name + "»...");
            new Thread(() =>
            {
                bool soft = Core.StopServer(b);
                Status("Сервер «" + b.Name + "» остановлен" + (soft ? "." : " принудительно."));
                BeginInvoke(new Action(() => { Lock(false); RefreshState(); }));
            }) { IsBackground = true }.Start();
        }

        void Add()
        {
            using (var fb = new FolderBrowserDialog { Description = "Папка файловой базы 1С (где лежит 1Cv8.1CD)" })
            {
                if (fb.ShowDialog(this) != DialogResult.OK) return;
                string path = fb.SelectedPath;
                if (!File.Exists(Path.Combine(path, "1Cv8.1CD"))) { MessageBox.Show(this, "В папке нет файла 1Cv8.1CD - это не файловая база 1С.", Text); return; }
                if (bases.Any(b => string.Equals(b.FilePath, path, StringComparison.OrdinalIgnoreCase))) { MessageBox.Show(this, "Эта база уже есть в списке.", Text); return; }
                Core.AddFileBase(path, path);
                Reload();
            }
        }

        void AddSql()
        {
            var b = Dlg.SqlBase(this);
            if (b == null) return;
            Core.AddSqlBase(b);
            Reload();
        }

        void OnClosing(object s, FormClosingEventArgs e)
        {
            var run = bases.Where(Core.IsRunning).ToList();
            if (run.Count == 0) return;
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
            string otvet = Path.Combine(Core.Home, "otvet.txt");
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
                        string pl = Core.RunningPlatform(b) ?? Core.PickPlatform(b, null);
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
            catch (Exception ex) { sb.AppendLine("Ошибка: " + ex.Message); code = 1; }
            try { File.WriteAllText(otvet, sb.ToString(), new UTF8Encoding(true)); } catch { }
            Core.Zhurnal("Команда " + string.Join(" ", args) + " -> код " + code);
            return code;
        }

        [STAThread]
        static int Main(string[] args)
        {
            Directory.CreateDirectory(Core.Home);
            if (args.Length > 0 && args[0].StartsWith("--"))
            {
                if (!File.Exists(Soglasie.Flag)) { File.WriteAllText(Path.Combine(Core.Home, "otvet.txt"), "Сначала откройте программу и примите условия (только для разработки).", new UTF8Encoding(true)); return 4; }
                return Cli(args);
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (!File.Exists(Soglasie.Flag))
            {
                using (var f = new Soglasie())
                    if (f.ShowDialog() != DialogResult.OK) return 0;
                File.WriteAllText(Soglasie.Flag, "Согласие принято " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + ", пользователь Windows " + Environment.UserName + "\r\n", Encoding.UTF8);
                Core.Zhurnal("Согласие «только для разработки» принято: " + Environment.UserName);
            }
            Application.Run(new Glavnoe());
            return 0;
        }
    }
}
