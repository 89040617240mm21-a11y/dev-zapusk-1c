// Окно «ИИ-Агент»: вопросы по 1С, данные из базы, файлы из выбранной папки (40738-40768, Михаил, 23.12.2026).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace DevZapusk
{
    // Имя, контакты и адреса роутеров. Берём brend.txt рядом с программой, нет его - тот, что внутри exe.
    static class Brend
    {
        static readonly Dictionary<string, string> d = Chitat();
        static Dictionary<string, string> Chitat()
        {
            var r = new Dictionary<string, string>();
            try { using (var s = typeof(Brend).Assembly.GetManifestResourceStream("brend.txt")) if (s != null) using (var t = new StreamReader(s, Encoding.UTF8)) Razobrat(t.ReadToEnd(), r); } catch { }
            try { string f = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "brend.txt"); if (File.Exists(f)) Razobrat(File.ReadAllText(f, Encoding.UTF8), r); } catch { }
            return r;
        }
        static void Razobrat(string t, Dictionary<string, string> r)
        {
            foreach (var l in t.TrimStart('\uFEFF').Split('\n')) { int i = l.IndexOf('='); if (i > 0 && !l.TrimStart().StartsWith("#")) r[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
        }
        static string V(string k, string net) { string x; return d.TryGetValue(k, out x) ? x : net; }
        // Ссылки открывает Windows, поэтому из файла пускаем только адреса сайтов.
        static string S(string k) { string x = V(k, ""); return Regex.IsMatch(x, "^https?://", RegexOptions.IgnoreCase) ? x : ""; }
        public static string Imya { get { return V("imya", "ИИ-Агент для 1С"); } }
        public static string Tel { get { return V("telefon", ""); } }
        public static string WhatsApp { get { return S("whatsapp"); } }
        public static string Telegram { get { return S("telegram"); } }
        public static string Sajt { get { return S("sajt"); } }
        public static string Git { get { return S("github"); } }
        public static string Agent { get { return S("agent"); } }
        public static string Server { get { return S("server"); } }
        public static string Stranica { get { return S("stranica"); } }
        public static string Zhurnaly { get { return S("zhurnaly"); } }
        public static List<string> Routery
        {
            get
            {
                string svoi = ""; try { string f = Path.Combine(Core.Home, "routery.txt"); if (File.Exists(f)) svoi = File.ReadAllText(f, Encoding.UTF8); } catch { }
                return (svoi + "," + V("routery", "")).Split(',', '\n', '\r', ' ').Select(x => x.Trim('\uFEFF', ' ')).Where(x => Regex.IsMatch(x, "^https?://", RegexOptions.IgnoreCase)).Distinct().ToList();
            }
        }
    }

    // Роутер ИИ. Не ответил один - спрашиваем следующий. Отказ «на сегодня всё» у первого тоже ведёт ко второму.
    static class Router
    {
        public static Dictionary<string, object> Sprosit(Dictionary<string, object> z)
        {
            string osh = "Адрес роутера ИИ не задан."; var telo = Encoding.UTF8.GetBytes(Js.V(z));
            foreach (var a in Brend.Routery)
            {
                try
                {
                    var rq = (HttpWebRequest)WebRequest.Create(a); rq.Method = "POST"; rq.ContentType = "application/json"; rq.Timeout = rq.ReadWriteTimeout = 150000; rq.UserAgent = "ii-agent/" + Versiya.Nomer;
                    using (var s = rq.GetRequestStream()) s.Write(telo, 0, telo.Length);
                    using (var rs = rq.GetResponse()) using (var r = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) return Js.Iz(r.ReadToEnd());
                }
                catch (WebException ex)
                {
                    var o = ex.Response as HttpWebResponse;
                    if (o == null) { osh = "Нет связи с ИИ: " + ex.Message; Core.Zhurnal("ИИ: " + new Uri(a).Host + " " + ex.Status); continue; }
                    string t = ""; try { using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8)) t = Js.Str(Js.Iz(r.ReadToEnd()), "oshibka"); } catch { }
                    osh = t != "" ? t : "ИИ ответил ошибкой " + (int)o.StatusCode + "."; Core.Zhurnal("ИИ: " + new Uri(a).Host + " HTTP " + (int)o.StatusCode);
                    if ((int)o.StatusCode == 400) break;
                }
            }
            throw new Exception(osh);
        }
        public static Dictionary<string, object> Sprosit(string rezhim, params object[] kv)
        {
            var z = new Dictionary<string, object> { { "rezhim", rezhim } }; for (int i = 0; i < kv.Length; i += 2) z[(string)kv[i]] = kv[i + 1];
            return Sprosit(z);
        }
    }

    // Вопрос к базе: ИИ выбирает объекты, пишет запрос; ошибку базы отдаём ему обратно, не больше двух исправлений.
    static class VoprosKBaze
    {
        public static Tablica Otvet(IIstochnik ist, string vopros, Action<string> hod, out string zapros, out string poyasnenie)
        {
            hod("Читаю список таблиц базы..."); var im = ist.Imena();
            hod("ИИ выбирает нужные таблицы из " + im.Count + "...");
            var ob = Js.Spisok(Router.Sprosit("obekty", "vopros", vopros, "imena", im), "obekty");
            string polya = ist.Polya(ob), byl = "", osh = "";
            for (int i = 0; ; i++)
            {
                hod(i == 0 ? "ИИ пишет запрос: " + string.Join(", ", ob) + "..." : "Запрос с ошибкой, ИИ исправляет, попытка " + (i + 1) + "...");
                var o = Router.Sprosit("zapros", "vopros", vopros, "polya", polya, "yazyk", ist.Yazyk, "byl", byl, "oshibka", osh);
                zapros = Js.Str(o, "zapros"); poyasnenie = Js.Str(o, "poyasnenie");
                if (zapros == "") return null;
                hod("Выполняю запрос в базе...");
                try { return ist.Zapros(zapros); }
                catch (Exception ex) { if (i >= 2) throw new Exception("ИИ не смог составить верный запрос за 3 попытки. Спросите проще или точнее.\r\n\r\nПоследняя ошибка базы: " + ex.Message); byl = zapros; osh = ex.Message; }
            }
        }
    }

    // Файлы: только папка, которую выбрал человек, только чтение, только текст. Файлы с паролями и ключами не показываем вовсе.
    static class Fajly
    {
        static readonly string[] Tekst = { ".txt", ".log", ".csv", ".xml", ".json", ".bsl", ".os", ".md", ".ini", ".html", ".htm", ".sql", ".bat", ".cmd", ".ps1", ".yml", ".yaml", ".v8i", ".lst", ".cfg", ".conf" };
        static readonly Regex Nelzya = new Regex(@"парол|password|passw|secret|секрет|token|токен|credential|cookie|id_rsa|\.pem$|\.key$|\.pfx$|\.env$|wallet|кошел", RegexOptions.IgnoreCase);
        public static List<string> Spisok(string papka)
        {
            var l = new List<string>(); var ochered = new Queue<string>(); ochered.Enqueue(papka); int glub = 0;
            while (ochered.Count > 0 && l.Count < 1000 && glub++ < 400)
            {
                string d = ochered.Dequeue();
                try
                {
                    foreach (var f in new DirectoryInfo(d).GetFiles()) if (l.Count < 1000 && Tekst.Contains(f.Extension.ToLower()) && !Nelzya.IsMatch(f.FullName.Substring(papka.Length)) && f.Length < 200L << 20) l.Add(f.FullName.Substring(papka.Length).TrimStart('\\') + " (" + (f.Length + 1023) / 1024 + " КБ)");
                    foreach (var s in new DirectoryInfo(d).GetDirectories()) if ((s.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) == 0 && !Nelzya.IsMatch(s.Name)) ochered.Enqueue(s.FullName);
                }
                catch (UnauthorizedAccessException) { } catch (IOException) { }
            }
            return l;
        }
        // Из большого файла берём начало и конец: в журналах важен конец.
        public static string Prochitat(string f, int predel)
        {
            byte[] b; long n;
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                n = fs.Length;
                if (n <= predel) { b = new byte[n]; int k = 0, c; while (k < b.Length && (c = fs.Read(b, k, b.Length - k)) > 0) k += c; return Dekod(b); }
                b = new byte[predel / 4]; fs.Read(b, 0, b.Length); string nach = Dekod(b); b = new byte[predel * 3 / 4]; fs.Seek(-b.Length, SeekOrigin.End); fs.Read(b, 0, b.Length);
                return nach + "\n...середина пропущена, весь файл " + n / 1024 + " КБ...\n" + Dekod(b);
            }
        }
        static string Dekod(byte[] b)
        {
            if (b.Length > 1 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b);
            string t = Encoding.UTF8.GetString(b); return t.Count(c => c == '\uFFFD') > Math.Max(3, t.Length / 200) ? Encoding.GetEncoding(1251).GetString(b) : t.TrimStart('\uFEFF');
        }
    }

    class IiSoglasie
    {
        static string Flag { get { return Path.Combine(Core.Home, "ii-soglasie.txt"); } }
        public static bool Est(IWin32Window w)
        {
            if (File.Exists(Flag)) return true;
            if (MessageBox.Show(w, "ИИ отвечает через интернет. Что уходит с компьютера:\r\n\r\n- ваш вопрос;\r\n- при вопросе к базе: имена её таблиц и полей, без данных;\r\n- таблица с ответом: только если вы поставите галочку;\r\n- файлы: только те, которые вы подтвердите.\r\n\r\n" +
                "Всё это идёт на сервер программы (" + string.Join(", ", Brend.Routery.Select(x => new Uri(x).Host)) + "), а оттуда модели DeepSeek (Китай). Телефоны, почту, пароли и длинные номера сервер закрывает, но не пишите лишнего.\r\n\r\nИИ ошибается: проверяйте ответ, перед изменением базы делайте копию.\r\n\r\nСогласны?",
                Brend.Imya, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return false;
            try { File.WriteAllText(Flag, "Согласие на ИИ " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"), Encoding.UTF8); } catch { }
            return true;
        }
    }

    // Вход в базу: пароль живёт только в памяти окна.
    class VhodVBazu : Form
    {
        readonly TextBox a = new TextBox { Left = 130, Top = 48, Width = 330 }, u = new TextBox { Left = 130, Top = 78, Width = 330 }, p = new TextBox { Left = 130, Top = 108, Width = 330, UseSystemPasswordChar = true };
        public string Adres { get { return a.Text.Trim(); } }
        public string User { get { return u.Text.Trim(); } }
        public string Parol { get { return p.Text; } }
        public VhodVBazu(string imya, bool odata)
        {
            Text = odata ? "База по OData" : "Вход в базу"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(476, 184); Font = new Font("Segoe UI", 9f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None;
            Controls.Add(new Label { Left = 12, Top = 10, Width = 452, Height = 34, Text = odata ? "Адрес базы в браузере, например https://1cfresh.com/a/ea/123456. В базе должен быть включён OData. ИИ данные только читает." : imya + "\r\nПрограмма только читает базу. Пароль нигде не сохраняется." });
            Controls.AddRange(new Control[] { new Label { Left = 12, Top = 51, Width = 116, Text = "Адрес базы", Visible = odata }, a, new Label { Left = 12, Top = 81, Width = 116, Text = "Пользователь 1С" }, u, new Label { Left = 12, Top = 111, Width = 116, Text = "Пароль" }, p });
            a.Visible = odata;
            var ok = new Button { Text = "Подключиться", Left = 252, Top = 144, Width = 116, Height = 28, DialogResult = DialogResult.OK }; var no = new Button { Text = "Отмена", Left = 374, Top = 144, Width = 86, Height = 28, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { ok, no }); AcceptButton = ok; CancelButton = no; ActiveControl = odata ? a : u;
        }
    }

    class IiOkno : Form
    {
        readonly Baza b; readonly string platform;
        readonly RichTextBox chat = new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, Dock = DockStyle.Fill, DetectUrls = false };
        readonly DataGridView tab = new DataGridView { Dock = DockStyle.Bottom, Height = 210, Visible = false, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells };
        readonly TextBox vvod = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10.5f) };
        readonly ComboBox gde = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 96, Top = 8, Width = 330 };
        readonly CheckBox shturm = new CheckBox { Text = "Мозговой штурм", Left = 440, Top = 9, Width = 132, Checked = true }, vyvod = new CheckBox { Text = "Отправить таблицу ИИ для выводов", Left = 578, Top = 9, Width = 240, Visible = false };
        readonly Button go = new Button { Text = "Спросить", Width = 118, Height = 34 }, csv = new Button { Text = "Таблица в Excel", Width = 118, Height = 28, Enabled = false };
        readonly Label hod = new Label { Dock = DockStyle.Bottom, Height = 22, ForeColor = Color.FromArgb(110, 60, 170), Padding = new Padding(10, 2, 0, 0), AutoEllipsis = true };
        readonly List<object> istoriya = new List<object>(); IIstochnik ist; int istKod = -1; string papka; Tablica posl; bool zanyat;
        static readonly Color Fiol = Color.FromArgb(110, 60, 170);

        public IiOkno(Baza b, string platform)
        {
            this.b = b; this.platform = platform;
            Text = Brend.Imya; Font = new Font("Segoe UI", 9f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(840, 640); MinimumSize = new Size(760, 520); StartPosition = FormStartPosition.CenterParent;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var verh = new Panel { Width = 840, Dock = DockStyle.Top, Height = 84, BackColor = Color.FromArgb(240, 232, 252) };
            try { verh.Controls.Add(new PictureBox { Left = 10, Top = 6, Width = 72, Height = 72, SizeMode = PictureBoxSizeMode.Zoom, Image = Image.FromStream(typeof(IiOkno).Assembly.GetManifestResourceStream("maskot.png")) }); } catch { }
            verh.Controls.Add(new Label { Left = 92, Top = 10, AutoSize = true, Text = Brend.Imya, Font = new Font("Segoe UI", 15f, FontStyle.Bold), ForeColor = Fiol });
            verh.Controls.Add(new Label { Left = 94, Top = 44, Width = 470, Height = 34, Text = "Спросите про 1С простыми словами. Бесплатно, с дневным лимитом.\r\nМожно спросить саму базу или файлы из папки: ИИ их только читает." });
            var bh = new Button { Text = "Агент для всего компьютера", Width = 214, Height = 32, Left = 840 - 226, Top = 26, Anchor = AnchorStyles.Top | AnchorStyles.Right }; Ikonki.Na(bh, "robot"); bh.Click += (s, e) => { using (var f = new HarnessOkno()) f.ShowDialog(this); }; verh.Controls.Add(bh);
            var niz = new Panel { Dock = DockStyle.Bottom, Height = 128 };
            var nast = new Panel { Dock = DockStyle.Top, Height = 38 }; nast.Controls.AddRange(new Control[] { new Label { Left = 10, Top = 12, Width = 84, Text = "Где искать" }, gde, shturm, vyvod });
            var prav = new Panel { Dock = DockStyle.Right, Width = 134 }; go.Left = csv.Left = 8; go.Top = 0; csv.Top = 40; prav.Controls.AddRange(new Control[] { go, csv });
            var lev = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 0, 12) }; lev.Controls.Add(vvod);
            niz.Controls.Add(lev); niz.Controls.Add(prav); niz.Controls.Add(nast);
            var sred = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 6, 4) }; sred.Controls.Add(chat); sred.Controls.Add(tab);
            Controls.Add(sred); Controls.Add(hod); Controls.Add(niz); Controls.Add(verh);
            gde.Items.Add("Общий вопрос по 1С");
            gde.Items.Add(b == null ? "База: сначала выберите её в списке" : "База «" + b.Name + "»"); gde.Items.Add("База в интернете: OData, 1С:Фреш..."); gde.Items.Add("Файлы из папки..."); gde.SelectedIndex = 0;
            gde.SelectedIndexChanged += (s, e) => Istochnik();
            go.Font = new Font(Font, FontStyle.Bold); go.Click += (s, e) => Sprosit(); csv.Click += (s, e) => VExcel();
            vvod.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; Sprosit(); } };
            FormClosed += (s, e) => { if (ist != null) { var x = ist; ist = null; ThreadPool.QueueUserWorkItem(o => x.Dispose()); } };
            Pisat("Примеры", "Как исправить ошибку при закрытии месяца?\nКто нам должен и сколько? (выберите «База»)\nПочему не запускается сервер? (выберите «Файлы из папки» и папку с журналами)", Color.DimGray);
            hod.Text = "Enter - спросить, Shift+Enter - новая строка."; Shown += (s, e) => { vvod.Focus(); if (!IiSoglasie.Est(this)) Close(); };
        }
        void Istochnik()
        {
            int i = gde.SelectedIndex; vyvod.Visible = i == 1 || i == 2; shturm.Visible = i == 0 || i == 3;
            if (i == istKod && ist != null) return;
            if (i == 1 && b == null) { MessageBox.Show(this, "Закройте это окно, выберите базу в списке и откройте ИИ снова.", Text); gde.SelectedIndex = 0; return; }
            if (i == 1 && b.IsSql) { MessageBox.Show(this, "Эту SQL-базу держит только сервер ibsrv, по COM её не прочитать. Подключитесь к ней по OData: адрес есть в окне «Публикация».", Text); gde.SelectedIndex = 0; return; }
            if (i == 1 && platform == null) { MessageBox.Show(this, "На компьютере нет подходящей 1С.", Text); gde.SelectedIndex = 0; return; }
            if (i == 1 && Core.IsRunning(b))
            {
                if (MessageBox.Show(this, "Базу держит её сервер ibsrv, вместе с ним по COM не войти.\r\n\r\nОстановить сервер? Открытые сеансы закроются, сначала сохраните работу.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { gde.SelectedIndex = 0; return; }
                UseWaitCursor = true; try { Core.StopServer(b); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); gde.SelectedIndex = 0; return; } finally { UseWaitCursor = false; }
            }
            if (i == 1 || i == 2)
            {
                using (var f = new VhodVBazu(i == 1 ? b.Name : "", i == 2))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) { gde.SelectedIndex = 0; return; }
                    string a = f.Adres, u = f.User, p = f.Parol; if (ist != null) { ist.Dispose(); ist = null; } istKod = i;
                    string prog = null; if (i == 1) { var v = Core.Ver(platform); prog = (v.Length > 1 && v[1] >= 5 ? "V85" : "V83") + ".COMConnector"; if (Type.GetTypeFromProgID(prog) == null) prog = Type.GetTypeFromProgID("V83.COMConnector") != null ? "V83.COMConnector" : prog; }
                    string str = i == 1 ? b.Connect.TrimEnd(';') + ";" + (u == "" ? "" : "Usr=\"" + u.Replace("\"", "\"\"") + "\";Pwd=\"" + p.Replace("\"", "\"\"") + "\";") : null;
                    Rabota(i == 1 ? "Вхожу в базу. Большая база открывается несколько минут..." : "Читаю описание OData, до 3 минут...", () =>
                    {
                        IIstochnik n = i == 1 ? (IIstochnik)new IstochnikCom(str, prog) : new IstochnikOData(a, u, p); int k = n.Imena().Count;
                        Pokaz(() => { ist = n; Pisat("База открыта", (n is IstochnikCom ? ((IstochnikCom)n).Konfiguraciya + ", " : "") + "таблиц: " + k + ". Спрашивайте.", Color.FromArgb(0, 128, 60)); });
                    }, () => { gde.SelectedIndex = 0; });
                }
            }
            if (i == 3) using (var f = new FolderBrowserDialog { Description = "ИИ увидит имена текстовых файлов этой папки. Какие из них читать, вы подтвердите сами.", ShowNewFolderButton = false })
                { if (f.ShowDialog(this) != DialogResult.OK) { gde.SelectedIndex = 0; return; } papka = f.SelectedPath; hod.Text = "Папка: " + papka; }
        }
        void Sprosit()
        {
            string v = vvod.Text.Trim(); if (zanyat || v.Length < 3) return; int i = gde.SelectedIndex;
            if ((i == 1 || i == 2) && ist == null) { hod.Text = "База ещё не открыта."; return; }
            vvod.Clear(); Pisat("Вы", v, Fiol); bool sov = shturm.Checked, tb = vyvod.Checked; string konf = platform == null ? "" : "1С " + Core.Title(platform);
            Rabota(sov && (i == 0 || i == 3) ? "Три модели думают, четвёртая сводит ответ, до минуты..." : "Думаю...", () =>
            {
                if (i == 1 || i == 2)
                {
                    string q, p; var t = VoprosKBaze.Otvet(ist, v, Hod, out q, out p);
                    if (t == null) { Pokaz(() => Pisat("ИИ", p == "" ? "По этим данным ответить не получилось. Спросите точнее." : p, Color.Black)); return; }
                    Pokaz(() => { Tabl(t); Pisat("ИИ", p + "\nСтрок: " + t.Stroki.Count + (t.Obrezana || t.Stroki.Count >= IstochnikCom.Predel ? ". Это предел, в базе может быть больше" : "") + ". Таблица ниже.", Color.Black); Pisat("Запрос", q, Color.DimGray); });
                    if (tb && t.Stroki.Count > 0) { Hod("ИИ делает выводы по таблице..."); string o = Js.Str(Router.Sprosit("obyasnit", "vopros", v, "zapros", q, "tablica", t.Tekst(11000)), "otvet"); Pokaz(() => Pisat("Выводы", o, Color.Black)); }
                    return;
                }
                var fl = new List<object>();
                if (i == 3)
                {
                    Hod("Смотрю список файлов..."); var im = Fajly.Spisok(papka); if (im.Count == 0) throw new Exception("В папке нет текстовых файлов, которые можно показать ИИ.");
                    Hod("ИИ выбирает файлы из " + im.Count + "..."); var vb = Js.Spisok(Router.Sprosit("fajly", "vopros", v, "imena", im), "fajly");
                    bool da = false; if (vb.Count > 0) Invoke(new Action(() => da = MessageBox.Show(this, "ИИ просит прочитать:\r\n\r\n" + string.Join("\r\n", vb) + "\r\n\r\nИз большого файла уйдут начало и конец. Отправить?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes));
                    if (vb.Count > 0 && !da) { Pokaz(() => Pisat("ИИ", "Файлы не отправлены.", Color.DimGray)); return; }
                    foreach (var f in vb.Where(im.Contains)) { string imya = Regex.Replace(f, @" \(\d+ КБ\)$", ""); fl.Add(new Dictionary<string, object> { { "imya", imya }, { "tekst", Otchet.Skryt(Fajly.Prochitat(Path.Combine(papka, imya), 56000 / vb.Count)) } }); }
                    Hod("ИИ читает файлы...");
                }
                var r = Router.Sprosit(sov ? "sovet" : "bystro", "vopros", v, "istoriya", istoriya.Skip(Math.Max(0, istoriya.Count - 4)).ToList(), "kontekst", konf, "fajly", fl); string ot = Js.Str(r, "otvet");
                istoriya.Add(new Dictionary<string, object> { { "v", v }, { "o", ot } }); Pokaz(() => Pisat("ИИ", ot, Color.Black));
            }, null);
        }
        void Rabota(string t, Action a, Action neVyshlo)
        {
            zanyat = true; go.Enabled = gde.Enabled = false; hod.Text = t; var n = DateTime.Now;
            new Thread(() =>
            {
                string osh = null; try { a(); } catch (Exception ex) { osh = ex.Message; }
                Pokaz(() => { zanyat = false; go.Enabled = gde.Enabled = true; hod.Text = osh == null ? "Готово за " + (int)(DateTime.Now - n).TotalSeconds + " с. ИИ ошибается, проверяйте важное." : "Не получилось."; if (osh != null) { Pisat("Не получилось", osh, Color.Firebrick); if (neVyshlo != null) neVyshlo(); } vvod.Focus(); });
            }) { IsBackground = true }.Start();
        }
        void Hod(string t) { Pokaz(() => hod.Text = t); }
        void Pokaz(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        void Pisat(string kto, string t, Color c)
        {
            chat.SelectionStart = chat.TextLength; chat.SelectionFont = new Font("Segoe UI", 9f, FontStyle.Bold); chat.SelectionColor = c == Color.Black ? Color.FromArgb(0, 128, 60) : c; chat.AppendText(kto + "\n");
            chat.SelectionFont = new Font(kto == "Запрос" ? "Consolas" : "Segoe UI", kto == "Запрос" ? 9f : 10.5f); chat.SelectionColor = c == Fiol ? Color.Black : c; chat.SelectedText = t.Trim().Replace("\r", "") + "\n\n"; chat.SelectionStart = chat.TextLength; chat.ScrollToCaret();
        }
        void Tabl(Tablica t)
        {
            posl = t; tab.Rows.Clear(); tab.Columns.Clear(); foreach (var k in t.Kolonki) tab.Columns.Add(k, k);
            foreach (var s in t.Stroki) tab.Rows.Add(s.Cast<object>().ToArray()); tab.Visible = csv.Enabled = t.Kolonki.Count > 0;
        }
        void VExcel()
        {
            using (var f = new SaveFileDialog { Filter = "Таблица для Excel (*.csv)|*.csv", FileName = "Ответ ИИ " + DateTime.Now.ToString("dd.MM.yyyy HH-mm") + ".csv" })
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                // Ячейка, которая начинается с = + - @, в Excel стала бы формулой: число оставляем, текст прикрываем апострофом.
                Func<string, string> ya = x => { decimal n; if (x.Length > 0 && "=+-@".IndexOf(x[0]) >= 0 && !decimal.TryParse(x.Replace("\u00A0", "").Replace(" ", ""), out n)) x = "'" + x; return "\"" + x.Replace("\"", "\"\"") + "\""; };
                try { File.WriteAllLines(f.FileName, new[] { posl.Kolonki }.Concat(posl.Stroki).Select(s => string.Join(";", s.Select(ya))), new UTF8Encoding(true)); Process.Start(f.FileName); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
            }
        }
    }

    // ---------- DeepSeek Harness: готовая открытая среда агента (MIT), файлы и команды на компьютере ----------
    // Сам Harness не переделываем и не раздаём: человек ставит его с сайта DeepSeek. Мы кладём в его настройки наш роутер и навыки 1С.
    static class Harness
    {
        public const string Skachat = "https://download.deepseek.com/desktop/dsh-latest-windows-x64.exe", Sajt = "https://www.deepseek.com/en/harness/";
        public static string Dom = Environment.GetEnvironmentVariable("DSH_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
        const string Nach = "# >>> ii-agent", Kon = "# <<< ii-agent";
        public static string Exe()
        {
            string l = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? "";
            foreach (var d in new[] { Path.Combine(l, @"Programs\DeepSeek Harness"), Path.Combine(pf, "DeepSeek Harness") }) { string e = Path.Combine(d, "DeepSeek Harness.exe"); if (File.Exists(e)) return e; }
            return null;
        }
        public static string Patch(List<string> routery)
        {
            var sb = new StringBuilder(Nach + ": бесплатный ИИ, добавлено программой\n- insert:\n"); int n = 0;
            foreach (var r in routery.Where(x => x.EndsWith("/ii")))
                sb.Append("    - id: llm-pi-ai-ii-agent" + (++n) + "\n      name: '@deepseek-ai/dsh-llm-pi-ai/provider'\n      config:\n        provider: ii-agent" + n + "\n        displayName: '" + Brend.Imya.Replace("'", "''") + (n > 1 ? " запасной" : "") +
                    "'\n        apiKeyEnv: II_AGENT_KEY\n        api: openai-completions\n        baseURL: '" + r.Substring(0, r.Length - 3).Replace("'", "") + "/v1'\n        compat:\n          maxTokensField: max_tokens\n        models:\n          - id: ii-agent\n            name: ИИ-Агент\n");
            // Модель по умолчанию не трогаем: общий файл главнее выбора человека, и его модель сбрасывалась бы на нашу.
            return sb.Append(Kon + "\n").ToString();
        }
        static string Ubrat(string t) { return Regex.Replace(t, "(?ms)^" + Regex.Escape(Nach) + ".*?^" + Regex.Escape(Kon) + "[^\n]*\n?", ""); }
        static void Zapisat(string f, string t)
        {
            var u = new UTF8Encoding(false); if (File.Exists(f)) File.Copy(f, f + ".kopiya_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss"), true);
            File.WriteAllText(f + ".nov", t, u); if (File.Exists(f)) File.Delete(f); File.Move(f + ".nov", f);
        }
        // Чужие настройки в файле сохраняем: меняем только кусок между нашими метками.
        public static void Nastroit(Action<string> hod)
        {
            Directory.CreateDirectory(Dom); string f = Path.Combine(Dom, "cordis.patch.yml"), t = File.Exists(f) ? Ubrat(File.ReadAllText(f, Encoding.UTF8)) : "";
            if (t.Trim() == "[]") t = "";
            Zapisat(f, t + (t == "" || t.EndsWith("\n") ? "" : "\n") + Patch(Brend.Routery));
            string e = Path.Combine(Dom, ".env"), te = File.Exists(e) ? File.ReadAllText(e, Encoding.UTF8) : "";
            if (!Regex.IsMatch(te, "(?m)^II_AGENT_KEY=")) Zapisat(e, te + (te == "" || te.EndsWith("\n") ? "" : "\n") + "II_AGENT_KEY=besplatno\n"); // это не секрет: лимит считает сервер
            hod("Скачиваю навыки 1С из GitHub..."); Navyki(hod);
        }
        static void Navyki(Action<string> hod)
        {
            if (Brend.Git == "") return; string koren = Brend.Git.Replace("https://github.com/", "https://raw.githubusercontent.com/").TrimEnd('/') + "/navyki/";
            using (var w = new WebClient { Encoding = Encoding.UTF8 })
            {
                var sp = (System.Collections.IEnumerable)Js.Iz(w.DownloadString(koren + "skills.json"))["skills"]; int n = 0;
                foreach (var x in sp.OfType<Dictionary<string, object>>())
                {
                    string imya = Js.Str(x, "name"), put = Js.Str(x, "file"); if (!Regex.IsMatch(imya, "^[a-z0-9]+(-[a-z0-9]+)*$") || put.Contains("..")) continue;
                    string tx = w.DownloadString(koren + put), d = Path.Combine(Dom, "skills", imya); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "SKILL.md"), tx, new UTF8Encoding(false)); hod("Навыков 1С: " + (++n));
                }
            }
        }
        public static void Otklyuchit() { string f = Path.Combine(Dom, "cordis.patch.yml"); if (File.Exists(f)) { string t = Ubrat(File.ReadAllText(f, Encoding.UTF8)); Zapisat(f, t.Trim() == "" ? "[]\n" : t); } }
        public static bool Podklyuchen { get { try { return File.ReadAllText(Path.Combine(Dom, "cordis.patch.yml")).Contains(Nach); } catch { return false; } } }
    }

    class HarnessOkno : Form
    {
        readonly Label st = new Label { Left = 16, Top = 236, Width = 528, Height = 40, ForeColor = Color.FromArgb(110, 60, 170) }; readonly Button b1, b2, b3;
        public HarnessOkno()
        {
            Text = "Агент для всего компьютера"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(560, 326); Font = new Font("Segoe UI", 9.5f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None;
            Controls.Add(new Label { Left = 16, Top = 12, Width = 528, Height = 122, Text = "DeepSeek Harness - открытая бесплатная программа компании DeepSeek. Агент в ней сам читает и пишет файлы, запускает команды, разбирает таблицы и код.\r\n\r\nМы подключим к ней бесплатный ИИ и навыки по 1С. Свой ключ и регистрация не нужны. Лимит дневной: когда он кончится, введите в Harness свой ключ." });
            Controls.Add(new Label { Left = 16, Top = 136, Width = 528, Height = 40, ForeColor = Color.Firebrick, Text = "Агент может изменить и удалить файлы. Прочитанное им уходит на наш сервер и в DeepSeek. Сделайте копии, не давайте ему папки с паролями и базы без копии." });
            b1 = new Button { Text = "1. Скачать Harness", Left = 16, Top = 188, Width = 168, Height = 34 }; b2 = new Button { Text = "2. Подключить ИИ", Left = 196, Top = 188, Width = 168, Height = 34 }; b3 = new Button { Text = "3. Открыть", Left = 376, Top = 188, Width = 168, Height = 34 };
            var no = new Button { Text = "Закрыть", Left = 444, Top = 284, Width = 100, Height = 28, DialogResult = DialogResult.Cancel }; var ot = new LinkLabel { Text = "Отключить наш ИИ от Harness", Left = 14, Top = 290, AutoSize = true };
            Controls.AddRange(new Control[] { b1, b2, b3, st, no, ot }); CancelButton = no;
            b1.Click += (s, e) => { Ssylka.Otkryt(Harness.Skachat); st.Text = "Файл 298 МБ качает браузер с сайта DeepSeek. Установите его, потом нажмите «2. Подключить ИИ»."; };
            b2.Click += (s, e) =>
            {
                b2.Enabled = false; new Thread(() => { string o = null; try { Harness.Nastroit(t => Pok(() => st.Text = t)); } catch (Exception ex) { o = ex.Message; } Pok(() => { b2.Enabled = true; Sost(); st.Text = o == null ? "Готово. В Harness выберите модель «ИИ-Агент». Если он был открыт, перезапустите его." : "Не вышло: " + o; }); }) { IsBackground = true }.Start();
            };
            b3.Click += (s, e) => { string x = Harness.Exe(); if (x == null) st.Text = "Harness не найден. Скачайте и установите его."; else try { Process.Start(x); } catch (Exception ex) { st.Text = ex.Message; } };
            ot.LinkClicked += (s, e) => { try { Harness.Otklyuchit(); Sost(); st.Text = "Отключено. Навыки остались в папке " + Path.Combine(Harness.Dom, "skills"); } catch (Exception ex) { st.Text = ex.Message; } };
            Sost();
        }
        void Pok(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        void Sost() { bool u = Harness.Exe() != null, p = Harness.Podklyuchen; st.Text = (u ? "Harness установлен. " : "Harness не установлен. ") + (p ? "Наш ИИ подключён." : "Наш ИИ ещё не подключён."); }
    }
}
