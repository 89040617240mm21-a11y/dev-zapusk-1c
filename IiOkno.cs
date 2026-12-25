// Окно разговора с ИИ: чаты с историей, скриншоты, ответ по мере печати, модель, усилие, контекст, журнал.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace DevZapusk
{
    // ---------- чаты на диске: один файл на чат, картинки в папке рядом ----------
    public class Replika
    {
        public string Vremya = "", V = "", O = "", Rezhim = "", Plan = "", Model = "", Usilie = "", Zapros = "", Osh = "", Id = "", Pochemu = "", Router = "";
        public double Sek, Rub; public int Vhod, Vyhod, Zanyato, Kontekst, Ocenka; public bool Szhato;
        public List<string> Kart = new List<string>(), Fajly = new List<string>(), Kolonki = new List<string>(); public List<List<string>> Stroki = new List<List<string>>();
    }
    public class Chat
    {
        public string Id = "", Nazvanie = "Новый чат", Izmenen = ""; public List<Replika> R = new List<Replika>();
        static JavaScriptSerializer S() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        public static string Papka { get { return Path.Combine(Core.Home, "chaty"); } }
        public string PapkaKart { get { return Path.Combine(Papka, Id); } }
        public static Chat Novyj() { return new Chat { Id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"), Izmenen = DateTime.Now.ToString("s") }; }
        public void Sohranit()
        {
            Directory.CreateDirectory(Papka); Izmenen = DateTime.Now.ToString("s"); string f = Path.Combine(Papka, Id + ".json"), n = f + ".nov";
            File.WriteAllText(n, S().Serialize(this), new UTF8Encoding(false)); if (File.Exists(f)) File.Replace(n, f, null); else File.Move(n, f);
        }
        public static List<Chat> Vse()
        {
            var l = new List<Chat>(); if (!Directory.Exists(Papka)) return l;
            foreach (var f in Directory.GetFiles(Papka, "*.json")) try { var c = S().Deserialize<Chat>(File.ReadAllText(f, Encoding.UTF8)); if (c != null && c.R != null && c.Id == Path.GetFileNameWithoutExtension(f)) l.Add(c); } catch (Exception ex) { Core.Zhurnal("Чат " + Path.GetFileName(f) + " не прочитан: " + ex.Message); }
            return l.OrderByDescending(c => c.Izmenen).ToList();
        }
        // Удалённый чат переносим в папку udalennye: ошибся - верни файл назад.
        public void Udalit()
        {
            string d = Path.Combine(Papka, "udalennye"); Directory.CreateDirectory(d); string f = Path.Combine(Papka, Id + ".json"), k = Path.Combine(d, Id + ".json");
            if (File.Exists(f)) { if (File.Exists(k)) File.Delete(k); File.Move(f, k); } if (Directory.Exists(PapkaKart) && !Directory.Exists(Path.Combine(d, Id))) Directory.Move(PapkaKart, Path.Combine(d, Id));
        }
        // Что помнит ИИ: всё после последнего пересказа.
        public List<object> Istoriya(bool kartinki)
        {
            int s = Math.Max(0, R.FindLastIndex(x => x.Szhato)); var l = new List<object>();
            foreach (var x in R.Skip(s).Where(x => x.O != ""))
            {
                var d = new Dictionary<string, object> { { "v", x.Szhato ? "Пересказ начала разговора:" : x.V }, { "o", x.O + (x.Zapros == "" ? "" : "\nЗапрос: " + x.Zapros) } };
                if (kartinki && x.Kart.Count > 0) d["kart"] = x.Kart.Select(k => Kartinka.Dannye(Path.Combine(PapkaKart, k))).Where(k => k != null).ToList();
                l.Add(d);
            }
            return l;
        }
        public string Tekst()
        {
            var sb = new StringBuilder(Nazvanie + "\r\n\r\n");
            foreach (var x in R) sb.Append((x.Szhato ? "ПЕРЕСКАЗ НАЧАЛА" : "ВЫ, " + x.Vremya) + "\r\n" + x.V + (x.Kart.Count > 0 ? " [картинок: " + x.Kart.Count + "]" : "") + "\r\n\r\nИИ, " + x.Model + "\r\n" + (x.O == "" ? x.Osh : x.O).Replace("\r", "").Replace("\n", "\r\n") + (x.Zapros == "" ? "" : "\r\n\r\nЗапрос:\r\n" + x.Zapros) + "\r\n\r\n");
            return sb.ToString();
        }
    }

    static class Kartinka
    {
        public static readonly string[] Vidy = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };
        // Большую картинку уменьшаем до 1600 точек: текст читается, а отправка быстрее.
        public static string Sohranit(Image im, string papka)
        {
            Directory.CreateDirectory(papka); double k = Math.Min(1, 1600.0 / Math.Max(im.Width, im.Height)); int w = Math.Max(1, (int)(im.Width * k)), h = Math.Max(1, (int)(im.Height * k));
            using (var b = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(im, 0, 0, w, h); }
                using (var m = new MemoryStream())
                {
                    b.Save(m, ImageFormat.Png); string r = ".png";
                    if (m.Length > 600 * 1024) { m.SetLength(0); var p = new EncoderParameters(1); p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L); b.Save(m, ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg"), p); r = ".jpg"; }
                    string f = Path.Combine(papka, Guid.NewGuid().ToString("N").Substring(0, 12) + r); File.WriteAllBytes(f, m.ToArray()); return f;
                }
            }
        }
        public static string Dannye(string f) { try { return "data:image/" + (f.EndsWith(".jpg") ? "jpeg" : "png") + ";base64," + Convert.ToBase64String(File.ReadAllBytes(f)); } catch (IOException) { return null; } }
        public static Bitmap Zagruzit(string f) { using (var m = new MemoryStream(File.ReadAllBytes(f))) using (var i = Image.FromStream(m)) return new Bitmap(i); }
    }

    // Поле ввода: Ctrl+V принимает и картинку, и файлы из Проводника.
    class PoleVvoda : TextBox
    {
        public Func<bool> Vstavka;
        protected override void WndProc(ref Message m) { if (m.Msg == 0x302 && Vstavka != null && Vstavka()) return; base.WndProc(ref m); }
        protected override bool ProcessCmdKey(ref Message m, Keys k) { if (k == (Keys.Control | Keys.A)) { SelectAll(); return true; } return base.ProcessCmdKey(ref m, k); }
    }
    // Современное поле разговора Windows: старое не показывает картинки PNG.
    class PoleChata : RichTextBox
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string f);
        [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        protected override CreateParams CreateParams { get { var p = base.CreateParams; if (LoadLibrary("msftedit.dll") != IntPtr.Zero) p.ClassName = "RICHEDIT50W"; return p; } }
        public void Vniz() { SendMessage(Handle, 0x115, (IntPtr)7, IntPtr.Zero); }
        public void Zamri(bool d) { SendMessage(Handle, 0xB, (IntPtr)(d ? 0 : 1), IntPtr.Zero); if (!d) Invalidate(); }
        public void Risunok(string f, int maks)
        {
            using (var b = Kartinka.Zagruzit(f))
            {
                double k = Math.Min(1, (double)maks / Math.Max(b.Width, b.Height)); int w = Math.Max(1, (int)(b.Width * k)), h = Math.Max(1, (int)(b.Height * k));
                using (var n = new Bitmap(w, h)) using (var m = new MemoryStream())
                {
                    using (var g = Graphics.FromImage(n)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(b, 0, 0, w, h); g.DrawRectangle(Pens.LightGray, 0, 0, w - 1, h - 1); }
                    n.Save(m, ImageFormat.Png); SelectionStart = TextLength;
                    bool ro = ReadOnly; ReadOnly = false; /* в поле «только чтение» картинка не вставляется */ SelectedRtf = @"{\rtf1{\pict\pngblip\picw" + w + @"\pich" + h + @"\picwgoal" + w * 15 + @"\pichgoal" + h * 15 + " " + BitConverter.ToString(m.ToArray()).Replace("-", "") + @"} }"; ReadOnly = ro;
                }
            }
        }
    }

    // Вопрос или весь чат в Режиме ИИ Google. Программа только открывает браузер человека: ответ он читает там, сама она Google не читает.
    static class IiGoogle
    {
        public const string Pusto = "https://www.google.com/ai";
        // Проверено 24.12.2026: ссылку в 34 тыс. знаков Google принял целиком, 76 тыс. - ошибка 413. Поле вопроса вмещает 30 тыс. букв, файл .txt на 60 тыс. прочитан до конца.
        const int Windows = 2000, Ssylka30 = 30000, Pole = 29000;
        static string Flag { get { return Path.Combine(Core.Home, "ii-google-chat.txt"); } }
        public static string Tekst(string v)
        {
            v = Regex.Replace(v.Trim(), "\\b(пароль|password|pwd|логин|login)([ \\t]+)(?=[^\\s]*\\d)[^\\s]+", "$1 ***", RegexOptions.IgnoreCase); // «пароль Qwe123» без двоеточия
            v = Otchet.Skryt(Regex.Replace(v, "(?<!\\d)\\d{3}-\\d{3}-\\d{3}[ -]?\\d{2}(?!\\d)", "[СНИЛС]"));
            return v == "" || Regex.IsMatch(v, "1[СCсc]") ? v : "1С:Предприятие. " + v;
        }
        // Ответы по базе и файлам: там бывают фирмы, суммы и имена, поэтому про них спрашиваем отдельно.
        public static bool Lichnoe(Replika x) { return x.Rezhim == "база" || x.Rezhim.EndsWith("файлы") || x.Fajly.Count > 0 || x.Stroki.Count > 0; }
        public static List<Replika> Otvety(Chat c) { return c.R.Where(x => !x.Szhato && x.V != "" && x.O != "").ToList(); }
        // Задание стоит первым: Google читает его раньше чата, и файлу не нужен отдельный вопрос.
        public static string Chat(List<Replika> l, string vopros)
        {
            var sb = new StringBuilder(vopros == ""
                ? "Проверь этот чат про 1С:Предприятие. Отвечал другой ИИ, он мог ошибиться. Сверь ответы со свежими источниками: названия разделов и кнопок 1С, ставки, сроки, законы. Напиши по-русски и коротко: 1) что неверно и как правильно, со ссылкой; 2) что устарело; 3) чего не хватает. Верное перечисли одной строкой.\n"
                : "Ниже чат про 1С:Предприятие, в самом конце новый вопрос. Ответь по-русски на новый вопрос с учётом чата. Увидишь ошибку в прежних ответах - скажи о ней.\n");
            int n = 0; foreach (var x in l) { n++; sb.Append("\nВОПРОС " + n + ":\n" + x.V.Trim() + (x.Kart.Count > 0 ? "\n[к вопросу была картинка, здесь её нет]" : "") + "\n\nОТВЕТ " + n + ":\n" + x.O.Trim() + (x.Zapros == "" ? "" : "\nЗапрос: " + x.Zapros.Trim()) + "\n"); }
            if (vopros != "") sb.Append("\nНОВЫЙ ВОПРОС:\n" + vopros + "\n"); return Tekst(sb.ToString().Replace("\r", ""));
        }
        public static string Adres(string t) { return t.Length > Ssylka30 ? null : Uglom("https://www.google.com/search?udm=50&q=" + Uri.EscapeDataString(t)); }
        static string Uglom(string a) { return a.Length <= Ssylka30 ? a : null; }
        // Длинную ссылку Windows сама не передаёт, поэтому запускаем браузер человека напрямую. Программа и её параметры - из настроек Windows.
        public static ProcessStartInfo Brauzer(string url)
        {
            string id = Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\Shell\\Associations\\UrlAssociations\\https\\UserChoice", "ProgId", null) as string; if (string.IsNullOrEmpty(id) || id.StartsWith("IE.")) return null;
            var m = Regex.Match(Microsoft.Win32.Registry.GetValue("HKEY_CLASSES_ROOT\\" + id + "\\shell\\open\\command", "", null) as string ?? "", "^\\s*(?:\"([^\"]+\\.exe)\"|(\\S+\\.exe))\\s+(.*%1.*)$", RegexOptions.IgnoreCase); if (!m.Success) return null;
            string exe = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, a = m.Groups[3].Value.Replace("%1", url); return File.Exists(exe) && exe.Length + a.Length < 32000 ? new ProcessStartInfo(exe, a) { UseShellExecute = false } : null;
        }
        // Возвращает, что человеку делать дальше. Пусто - всё ушло само.
        public static string Otkryt(string t)
        {
            string a = Adres(t); if (a != null && a.Length <= Windows) { Ssylka.Otkryt(a); return ""; }
            if (a != null) try { var p = Brauzer(a); if (p != null) { using (Process.Start(p)) { } return ""; } } catch (Exception ex) { Core.Zhurnal("Google: браузер не принял длинную ссылку: " + ex.Message); }
            VBufer(t); Ssylka.Otkryt(Pusto); return "Чат длинный. В браузере нажмите Ctrl+V, потом Enter.";
        }
        // До 29 тыс. букв - текстом: его примет любой браузер без входа в Google. Больше - файлом, он вставляется теми же клавишами.
        static void VBufer(string t)
        {
            if (t.Length <= Pole) Clipboard.SetText(t.Replace("\n", "\r\n").Length <= Pole ? t.Replace("\n", "\r\n") : t);
            else { string d = Path.Combine(Core.Home, "google"), f = Path.Combine(d, "chat.txt"); Directory.CreateDirectory(d); File.WriteAllText(f, t.Replace("\n", "\r\n"), new UTF8Encoding(true)); Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { f }); }
        }
        public static bool Mozhno(Form w)
        {
            if (File.Exists(Flag)) return true;
            if (MessageBox.Show(w, "Google откроется в вашем браузере, в бесплатном Режиме ИИ. Ответ читайте там, в чат программы он не попадёт.\r\n\r\nGoogle получит текст этого чата: вопросы, ответы и новый вопрос. Телефоны, почту, пароли и длинные номера программа скроет. Имена людей и фирм она не узнаёт: уберите их сами.\r\n\r\nКартинки и файлы не отправляются. Про ответы по вашей базе программа спросит отдельно.\r\n\r\nОткрыть Google?", w.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            try { File.WriteAllText(Flag, "Согласие " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"), Encoding.UTF8); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return true;
        }
    }

    class IiOkno : Form
    {
        static readonly Color Fiol = Color.FromArgb(110, 60, 170), Svet = Color.FromArgb(247, 243, 253), Ser = Color.FromArgb(120, 120, 130);
        readonly Baza b; readonly string platform;
        readonly PoleChata chat = new PoleChata { ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, Dock = DockStyle.Fill, DetectUrls = true, HideSelection = false };
        readonly DataGridView tab = new DataGridView { Dock = DockStyle.Bottom, Height = 200, Visible = false, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells };
        readonly PoleVvoda vvod = new PoleVvoda { Multiline = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10.5f), AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
        readonly ComboBox gde = Spis(152), model = Spis(212), usilie = Spis(130), kak = Spis(124);
        readonly CheckBox vyvod = new CheckBox { Text = "Таблицу в ИИ", AutoSize = true, Visible = false, Margin = new Padding(6, 6, 0, 0) };
        readonly Button go = new Button { Text = "Отправить", Width = 112, Height = 32, Dock = DockStyle.Right }, plus = new Button { Text = "+", Width = 32, Height = 27, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Margin = new Padding(0, 0, 6, 0) };
        readonly FlowLayoutPanel vlozh = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 74, Visible = false, WrapContents = false, AutoScroll = true };
        readonly Label hod = new Label { Dock = DockStyle.Fill, ForeColor = Fiol, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, zag = new Label { Left = 14, Top = 13, AutoSize = false, Width = 400, Height = 22, AutoEllipsis = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold) };
        readonly Panel sost = new Panel { Dock = DockStyle.Bottom, Height = 24, BackColor = Color.White };
        readonly Label gruzNadpis = new Label { Dock = DockStyle.Top, Height = 48, Visible = false, ForeColor = Color.FromArgb(110, 60, 170), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 11f, FontStyle.Bold), BackColor = Color.FromArgb(247, 243, 253) };
        readonly ListBox spisok = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 44, IntegralHeight = false, BackColor = Svet };
        readonly TextBox poisk = new TextBox { Dock = DockStyle.Top, Font = new Font("Segoe UI", 9.5f) };
        readonly Button bDa = Mal("Хорошо"), bNet = Mal("Плохо"), bKop = Mal("Копировать"), bCsv = Mal("Таблица в Excel"), bGoo = Mal("Спросить в Google");
        readonly ToolTip pods = new ToolTip();
        IIstochnik ist; int istKod = -1; string papka; Tablica posl; volatile bool zanyat; Chat c = Chat.Novyj(); List<Chat> vse = new List<Chat>(); readonly List<string> vl = new List<string>(); Router.Upravlenie upr; bool gruzim;
        List<Dictionary<string, object>> modeli = new List<Dictionary<string, object>>(); readonly List<KeyValuePair<Podkl, ModelR>> svoi = new List<KeyValuePair<Podkl, ModelR>>(); int predMod; List<Podkl> gotovye = new List<Podkl>(); volatile bool otkryt; int kontekst = 64000;
        static ComboBox Spis(int w) { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = w, Margin = new Padding(0, 2, 6, 0) }; }
        static Button Mal(string t) { return new Button { Text = t, AutoSize = true, Height = 24, Dock = DockStyle.Right, FlatStyle = FlatStyle.Flat, Visible = false, ForeColor = Color.DimGray }; }

        public IiOkno(Baza b, string platform)
        {
            this.b = b; this.platform = platform;
            Text = Brend.Imya; Font = new Font("Segoe UI", 9f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(1080, 700); MinimumSize = new Size(1040, 560); StartPosition = FormStartPosition.CenterParent; AllowDrop = true; KeyPreview = true;
            var ekran = Screen.PrimaryScreen.WorkingArea; Size = new Size(Math.Min(Width, ekran.Width), Math.Min(Height, ekran.Height)); // на ноутбуке нижняя строка не должна уйти за экран
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            foreach (var x in new[] { bDa, bNet, bKop, bCsv }) x.FlatAppearance.BorderColor = Color.Gainsboro; plus.FlatAppearance.BorderColor = Color.Silver;
            // слева: чаты
            var lev = new Panel { Dock = DockStyle.Left, Width = 236, BackColor = Svet, Padding = new Padding(10, 8, 6, 8) }; var shapka = new Panel { Dock = DockStyle.Top, Height = 64 };
            try { shapka.Controls.Add(new PictureBox { Left = 0, Top = 0, Width = 54, Height = 54, SizeMode = PictureBoxSizeMode.Zoom, Image = Image.FromStream(typeof(IiOkno).Assembly.GetManifestResourceStream("maskot.png")) }); } catch { }
            shapka.Controls.Add(new Label { Left = 60, Top = 6, Width = 158, Height = 44, Text = Brend.Imya, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = Fiol, TextAlign = ContentAlignment.MiddleLeft });
            var bNov = new Button { Text = "Новый чат  (Ctrl+N)", Dock = DockStyle.Top, Height = 32 }; Ikonki.Na(bNov, "plus"); bNov.Click += (s, e) => Novyj();
            var niz1 = new Panel { Dock = DockStyle.Bottom, Height = 136 }; var bRo = new Button { Text = "Роутеры: кто есть кто", Dock = DockStyle.Top, Height = 30 }; var bNa = new Button { Text = "Навыки и исследования", Dock = DockStyle.Top, Height = 30 }; var bZh = new Button { Text = "Журнал вопросов и ответов", Dock = DockStyle.Top, Height = 30 }; var bKto = new Button { Text = "Кто внутри: модели и авторы", Dock = DockStyle.Top, Height = 30 }; bRo.Click += (s, e) => Routery(); bNa.Click += (s, e) => { using (var f = new NavykiOkno()) f.ShowDialog(this); };
            bZh.Click += (s, e) => { using (var f = new ZhurnalOkno()) { f.ShowDialog(this); if (f.Otkryt != null) { Spisok(); Otkryt(vse.FirstOrDefault(x => x.Id == f.Otkryt) ?? c); } } }; bKto.Click += (s, e) => { using (var f = new KtoVnutri(modeli)) f.ShowDialog(this); }; foreach (var x in new Control[] { bKto, Zaz(), bZh, Zaz(), bNa, Zaz(), bRo, Zaz() }) niz1.Controls.Add(x);
            var zazor = new Panel { Dock = DockStyle.Top, Height = 8 }; var zazor2 = new Panel { Dock = DockStyle.Top, Height = 6 };
            lev.Controls.Add(spisok); lev.Controls.Add(zazor2); lev.Controls.Add(poisk); lev.Controls.Add(zazor); lev.Controls.Add(bNov); lev.Controls.Add(shapka); lev.Controls.Add(niz1);
            SendMessage(poisk.Handle, 0x1501, (IntPtr)1, "Поиск по чатам"); poisk.TextChanged += (s, e) => Filtr();
            spisok.DrawItem += Risovat; spisok.SelectedIndexChanged += (s, e) => { var x = spisok.SelectedItem as Chat; if (!gruzim && x != null && x.Id != c.Id) Otkryt(x); };
            var mc = new ContextMenuStrip(); mc.Items.Add("Переименовать...", null, (s, e) => Pereimenovat()); mc.Items.Add("Сохранить в файл...", null, (s, e) => VFajl()); mc.Items.Add("Удалить", null, (s, e) => UdalitChat());
            spisok.MouseDown += (s, e) => { if (e.Button == MouseButtons.Right) { int i = spisok.IndexFromPoint(e.Location); if (i >= 0) { spisok.SelectedIndex = i; if (!zanyat) mc.Show(spisok, e.Location); } } };
            // сверху справа
            var verh = new Panel { Dock = DockStyle.Top, Height = 46, Width = 844 }; verh.Paint += (s, e) => e.Graphics.DrawLine(Pens.Gainsboro, 0, 45, verh.Width, 45);
            var bh = new Button { Text = "Агент для всего компьютера", Width = 214, Height = 30, Left = 844 - 226, Top = 8, Anchor = AnchorStyles.Top | AnchorStyles.Right }; Ikonki.Na(bh, "robot"); bh.Click += (s, e) => { using (var f = new HarnessOkno()) f.ShowDialog(this); }; verh.Controls.Add(bh); verh.Controls.Add(zag);
            // ввод
            var karta = new Panel { Dock = DockStyle.Bottom, Height = 142, Padding = new Padding(12, 2, 12, 6) }; var ram = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 8, 10, 6) };
            ram.Paint += (s, e) => { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; using (var p = new GraphicsPath()) using (var k = new Pen(vvod.Focused ? Fiol : Color.Silver, 1.4f)) { int w = ram.Width - 2, h = ram.Height - 2, r = 18; p.AddArc(1, 1, r, r, 180, 90); p.AddArc(w - r, 1, r, r, 270, 90); p.AddArc(w - r, h - r, r, r, 0, 90); p.AddArc(1, h - r, r, r, 90, 90); p.CloseFigure(); e.Graphics.DrawPath(k, p); } };
            ram.Resize += (s, e) => ram.Invalidate(); vvod.GotFocus += (s, e) => ram.Invalidate(); vvod.LostFocus += (s, e) => ram.Invalidate();
            var ryad = new Panel { Dock = DockStyle.Bottom, Height = 34 }; var fl = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 3, 0, 0) }; fl.Controls.AddRange(new Control[] { plus, gde, model, usilie, kak, vyvod }); ryad.Controls.Add(fl); ryad.Controls.Add(go);
            ram.Controls.Add(vvod); ram.Controls.Add(vlozh); ram.Controls.Add(ryad); karta.Controls.Add(ram);
            var str = new Panel { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(14, 2, 12, 2) }; str.Controls.Add(hod); str.Controls.Add(bCsv); str.Controls.Add(bKop); str.Controls.Add(bDa); str.Controls.Add(bNet); str.Controls.Add(bGoo); bGoo.Visible = true; bGoo.ForeColor = Fiol; bGoo.FlatAppearance.BorderColor = Fiol;
            var sred = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 8, 4, 4) }; sred.Controls.Add(chat); sred.Controls.Add(tab); sred.Controls.Add(gruzNadpis);
            Controls.Add(sred); Controls.Add(str); Controls.Add(karta); Controls.Add(sost); Controls.Add(verh); Controls.Add(lev);
            // списки
            gde.Items.Add("Общий вопрос по 1С"); gde.Items.Add(b == null ? "База: выберите её в списке" : "База «" + b.Name + "»"); gde.Items.Add("База в интернете: OData, 1С:Фреш..."); gde.Items.Add("Файлы из папки..."); gde.SelectedIndex = 0; gde.DropDownWidth = 300;
            Modeli(new List<Dictionary<string, object>> { new Dictionary<string, object> { { "imya", "" }, { "vid", "DeepSeek V4.1 Flash" }, { "kartinki", true } } }); usilie.Items.AddRange(new object[] { "Усилие: быстрое", "Усилие: низкое", "Усилие: высокое" }); usilie.SelectedIndex = 1; kak.Items.AddRange(new object[] { "Один ответ", "Мозговой штурм", "Оркестратор" }); kak.SelectedIndex = 1; kak.DropDownWidth = 150;
            Vybor(false); model.SelectedIndexChanged += (s, e) => { if (gruzim) return; if (model.SelectedIndex == model.Items.Count - 1) { gruzim = true; model.SelectedIndex = predMod; gruzim = false; BeginInvoke(new Action(Routery)); } else predMod = model.SelectedIndex; }; foreach (var x in new[] { model, usilie, kak }) x.SelectedIndexChanged += (s, e) => { if (!gruzim) Vybor(true); usilie.Enabled = Svoya() == null; sost.Invalidate(); };
            model.DropDown += (s, e) => { otkryt = true; hod.Text = Katalog.SilaKorotko; }; model.DropDownClosed += (s, e) => otkryt = false;
            gde.SelectedIndexChanged += (s, e) => Istochnik(); bGoo.Click += (s, e) => VGoogle(); vvod.TextChanged += (s, e) => KnGoogle(); pods.SetToolTip(bGoo, "Бесплатно, в вашем браузере, в Режиме ИИ Google.\r\nПоле пустое: Google проверит ответы этого чата и найдёт ошибки.\r\nНаписали вопрос: он уйдёт вместе со всем чатом."); pods.SetToolTip(model, Katalog.SilaChto + "\r\nОценка дана при самом высоком усилии: при низком модель слабее.\r\n«Около» - прошлая версия той же оценки, новую модель не проходила.");
            pods.SetToolTip(usilie, "Быстрое: без размышлений. Низкое: модель немного думает. Высокое: думает долго, отвечает точнее."); pods.SetToolTip(kak, "Один ответ: быстро. Мозговой штурм: три модели или роли отвечают, ещё один шаг сверяет.\r\nОркестратор: делит большую задачу на части, помощники делают их одновременно, потом проверка и сборка.\r\nПодключите свои роутеры, и в штурме будут спорить модели разных авторов."); pods.SetToolTip(vyvod, "Отправить строки найденной таблицы ИИ, чтобы он сделал выводы"); pods.SetToolTip(plus, "Картинка, скриншот или текстовый файл. Скриншот можно вставить и клавишами Ctrl+V"); pods.SetToolTip(sost, "Контекст - сколько разговора модель держит в памяти. Заполнится - программа сама сожмёт начало. Щёлкните, чтобы сжать сейчас.");
            // действия
            go.Font = new Font(Font, FontStyle.Bold); go.Click += (s, e) => { if (zanyat) Stop(); else Sprosit(); };
            vvod.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; if (!zanyat) Sprosit(); } }; vvod.Vstavka = Vstavit;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && zanyat) { Stop(); e.Handled = true; } if (e.Control && e.KeyCode == Keys.N) { Novyj(); e.SuppressKeyPress = true; } };
            chat.KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.V && Vstavit()) e.SuppressKeyPress = true; }; chat.LinkClicked += (s, e) => { if (Regex.IsMatch(e.LinkText, "^https?://", RegexOptions.IgnoreCase)) Ssylka.Otkryt(e.LinkText); };
            var mp = new ContextMenuStrip(); mp.Items.Add("Картинка или файл...", null, (s, e) => VybratFajly()); mp.Items.Add("Снять экран", null, (s, e) => Ekran()); mp.Items.Add("Вставить из буфера (Ctrl+V)", null, (s, e) => { if (!Vstavit()) hod.Text = "В буфере нет картинки. Снимите экран клавишами Win+Shift+S и вставьте сюда."; }); plus.Click += (s, e) => mp.Show(plus, new Point(0, -mp.Height));
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; }; DragDrop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) Prilozhit(f); };
            bKop.Click += (s, e) => { var r = c.R.LastOrDefault(); if (r != null && r.O != "") try { Clipboard.SetText(r.O); hod.Text = "Ответ скопирован."; } catch (ExternalException) { } }; bDa.Click += (s, e) => Ocenit(1); bNet.Click += (s, e) => Ocenit(-1); bCsv.Click += (s, e) => VExcel(posl, this, "Ответ ИИ");
            sost.Paint += Sostoyanie; sost.Resize += (s, e) => sost.Invalidate(); sost.Cursor = Cursors.Hand; sost.Click += (s, e) => { if (!zanyat && c.R.Count(x => x.O != "" && !x.Szhato) > 1) Szhat(null); };
            FormClosing += (s, e) => { if (upr != null) upr.Stop(); }; FormClosed += (s, e) => { if (ist != null) { var x = ist; ist = null; ThreadPool.QueueUserWorkItem(o => x.Dispose()); } };
            Spisok(); Otkryt(c); Shown += (s, e) => { vvod.Focus(); if (!IiSoglasie.Est(this)) { Close(); return; } new Thread(UznatModeli) { IsBackground = true }.Start(); };
        }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);

        // ---------- модели и выбор человека ----------
        void UznatModeli()
        {
            ThreadPool.QueueUserWorkItem(o => { var g = Katalog.Gotovye(); if (g.Count == 0) return; while (otkryt || zanyat) Thread.Sleep(200); Pokaz(() => { gotovye = g; Modeli(modeli); Vybor(false); sost.Invalidate(); }); });
            var z = Router.Zhiv(); if (z == null) return; object m, k;
            Pokaz(() => { if (z.TryGetValue("modeli", out m) && m is System.Collections.IEnumerable) { var l = ((System.Collections.IEnumerable)m).OfType<Dictionary<string, object>>().ToList(); if (l.Count > 0) Modeli(l); } if (z.TryGetValue("kontekst", out k)) kontekst = Math.Max(1000, Convert.ToInt32(k)); Vybor(false); sost.Invalidate(); });
        }
        static Panel Zaz() { return new Panel { Dock = DockStyle.Top, Height = 4 }; }
        // Сначала модели нашего роутера, потом роутеры человека, последней строкой - подключить ещё.
        void Modeli(List<Dictionary<string, object>> l)
        {
            string byl = BezSily(model.Text); gruzim = true; modeli = l; svoi.Clear(); var moi = Katalog.Moi(); foreach (var p in moi) foreach (var m in p.Modeli) svoi.Add(new KeyValuePair<Podkl, ModelR>(p, m)); svoi.AddRange(gotovye.Where(g => moi.All(q => q.Id != g.Id)).SelectMany(g => g.Modeli.Select(m => new KeyValuePair<Podkl, ModelR>(g, m))).OrderByDescending(x => Katalog.Sila(x.Value.Imya))); model.Items.Clear(); foreach (var x in l) model.Items.Add(Js.Str(x, "vid") + Katalog.SilaT(Js.Str(x, "vid"))); foreach (var x in svoi) model.Items.Add(x.Value.Imya + Katalog.SilaT(x.Value.Imya) + " · " + x.Key.Imya + (x.Key.Gotov ? OpenAi.Korotko(x.Key) ? ", без ключа, вопрос до 700 знаков" : ", без ключа" : "")); model.Items.Add("Ещё роутеры: подключить со своим ключом...");
            int i = Nomer(byl); model.SelectedIndex = predMod = i >= 0 && i < model.Items.Count - 1 ? i : 0; model.DropDownWidth = 500; model.MaxDropDownItems = 16; gruzim = false; usilie.Enabled = Svoya() == null;
        }
        // Выбор помним без силы: оценка в каталоге меняется, а выбранная модель должна остаться.
        static string BezSily(string t) { return Regex.Replace(t, " · сила (около )?\\d+", ""); }
        int Nomer(string t) { for (int i = 0; i < model.Items.Count; i++) if (BezSily(model.Items[i].ToString()) == BezSily(t)) return i; return -1; }
        KeyValuePair<Podkl, ModelR>? Svoya() { int i = model.SelectedIndex - modeli.Count; return i >= 0 && i < svoi.Count ? svoi[i] : (KeyValuePair<Podkl, ModelR>?)null; }
        void Routery() { using (var f = new RouteryOkno()) { f.ShowDialog(this); if (f.Izmeneno) { Modeli(modeli); Vybor(true); sost.Invalidate(); } } }
        // Кто отвечает: первой - выбранная модель, за ней по одной от каждого другого роутера, до трёх.
        List<Golos> Golosa(Dictionary<string, object> z, bool vse)
        {
            var sv = Svoya(); var l = new List<Golos>(); string nash = modeli.Count > 0 ? Js.Str(modeli[Math.Min(Math.Max(0, model.SelectedIndex), modeli.Count - 1)], "vid") : "DeepSeek"; if (sv != null) { nash = modeli.Count > 0 ? Js.Str(modeli[0], "vid") : nash; l.Add(Dirizher.Svoj(sv.Value.Key, sv.Value.Value, z)); } else l.Add(Dirizher.Nash(nash, z));
            if (!vse) return l; if (sv != null) l.Add(Dirizher.Nash(nash, z)); foreach (var g in svoi.Where(x => !x.Key.Gotov).GroupBy(x => x.Key.Id)) if (l.Count < 3 && (sv == null || g.Key != sv.Value.Key.Id)) l.Add(Dirizher.Svoj(g.First().Key, g.First().Value, z)); return l;
        }
        void Vybor(bool pisat)
        {
            string f = Path.Combine(Core.Home, "ii-vybor.txt"); try
            {
                if (pisat) { File.WriteAllLines(f, new[] { BezSily(model.Text), usilie.SelectedIndex.ToString(), kak.SelectedIndex.ToString() }, Encoding.UTF8); return; }
                if (!File.Exists(f)) return; var l = File.ReadAllLines(f, Encoding.UTF8); int u; gruzim = true; if (l.Length > 2) { int i = Nomer(l[0]); if (i >= 0 && i < model.Items.Count - 1) model.SelectedIndex = predMod = i; if (int.TryParse(l[1], out u) && u >= 0 && u < 3) usilie.SelectedIndex = u; if (int.TryParse(l[2], out u) && u >= 0 && u < 3) kak.SelectedIndex = u; }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } finally { gruzim = false; usilie.Enabled = Svoya() == null; }
        }
        void Sostoyanie(object s, PaintEventArgs e)
        {
            var r = c.R.LastOrDefault(x => x.Zanyato > 0); int zan = r == null ? 0 : r.Szhato ? r.Vyhod : r.Zanyato, iz = r != null && r.Kontekst > 0 ? r.Kontekst : kontekst; double d = Math.Min(1, (double)zan / iz); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            string mt = BezSily(model.Text), a = (mt.Length > 40 ? mt.Substring(0, 38) + "..." : mt) + (kak.Visible && kak.SelectedIndex > 0 ? " + " + kak.Text.ToLower() : "") + (usilie.Enabled ? "  ·  " + usilie.Text.ToLower() : "") + "  ·  контекст"; string t = Tys(zan) + " из " + Tys(iz) + " (" + Math.Round(d * 100) + " %)  ·  в чате " + Tys(c.R.Sum(x => x.Vhod + x.Vyhod)) + " токенов, " + c.R.Sum(x => x.Rub).ToString("0.00") + " ₽";
            int x0 = 14, w = TextRenderer.MeasureText(a, Font).Width; TextRenderer.DrawText(g, a, Font, new Point(x0, 4), Ser); int x1 = x0 + w + 4;
            using (var f = new SolidBrush(Color.FromArgb(230, 224, 240))) g.FillRectangle(f, x1, 9, 90, 7); using (var f = new SolidBrush(d > .8 ? Color.OrangeRed : Fiol)) g.FillRectangle(f, x1, 9, (float)Math.Max(zan > 0 ? 2 : 0, 90 * d), 7);
            TextRenderer.DrawText(g, t, Font, new Point(x1 + 96, 4), Ser);
        }
        public static string Tys(int n) { return n < 1000 ? n.ToString() : (n / 1000.0).ToString(n < 10000 ? "0.0" : "0") + " тыс."; }

        // ---------- Google ----------
        // Пустое поле и есть ответы - Google проверяет чат. Написан вопрос - уходит он вместе со всем чатом.
        void KnGoogle() { bGoo.Text = vvod.Text.Trim() == "" && IiGoogle.Otvety(c).Count > 0 ? "Проверить чат в Google" : "Спросить в Google"; }
        void VGoogle()
        {
            string v = vvod.Text.Trim(); var l = IiGoogle.Otvety(c);
            if (v != "" && gde.SelectedIndex != 0) { hod.Text = "Google не видит вашу базу и файлы. Выберите слева внизу «Общий вопрос по 1С»."; return; }
            if (v == "" && l.Count == 0) { hod.Text = "Сначала напишите вопрос."; vvod.Focus(); return; }
            if (!IiGoogle.Mozhno(this)) return;
            int n = l.Count(IiGoogle.Lichnoe); if (n > 0)
            {
                var o = MessageBox.Show(this, "Ответов по вашей базе или файлам в этом чате: " + n + ". В них могут быть фирмы, суммы и имена.\r\n\r\nДа - отправить в Google весь чат.\r\nНет - отправить без этих ответов.", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (o == DialogResult.Cancel) return; if (o == DialogResult.No) l = l.Where(x => !IiGoogle.Lichnoe(x)).ToList(); if (v == "" && l.Count == 0) { hod.Text = "Без ответов по базе проверять нечего. В Google ничего не ушло."; return; }
            }
            string h; try { h = IiGoogle.Otkryt(l.Count == 0 ? IiGoogle.Tekst(v) : IiGoogle.Chat(l, v)); } catch (ExternalException) { hod.Text = "Буфер обмена занят другой программой. Нажмите ещё раз."; return; } catch (Exception ex) { hod.Text = "Не вышло: " + ex.Message; return; }
            hod.Text = h != "" ? h : l.Count == 0 ? "Вопрос открыт в браузере. Google тоже ошибается: ставки и сроки сверяйте." : v == "" ? "Весь чат ушёл в Google на проверку, ответ в браузере." : "Вопрос ушёл в Google вместе с чатом, ответ в браузере.";
        }

        // ---------- список чатов ----------
        void Spisok() { vse = Chat.Vse(); Filtr(); }
        void Filtr()
        {
            string q = poisk.Text.Trim(); gruzim = true; spisok.BeginUpdate(); spisok.Items.Clear();
            foreach (var x in vse) if (q == "" || x.Nazvanie.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 || x.R.Any(r => (r.V + "\n" + r.O).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)) spisok.Items.Add(x);
            for (int i = 0; i < spisok.Items.Count; i++) if (((Chat)spisok.Items[i]).Id == c.Id) spisok.SelectedIndex = i; spisok.EndUpdate(); gruzim = false;
        }
        void Risovat(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0) return; var x = (Chat)spisok.Items[e.Index]; bool v = (e.State & DrawItemState.Selected) != 0; using (var f = new SolidBrush(v ? Color.FromArgb(226, 212, 246) : Svet)) e.Graphics.FillRectangle(f, e.Bounds);
            var fl = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine; DateTime d; string k = DateTime.TryParse(x.Izmenen, out d) ? (d.Date == DateTime.Today ? "сегодня " + d.ToString("HH:mm") : d.ToString("dd.MM.yyyy HH:mm")) : "";
            TextRenderer.DrawText(e.Graphics, x.Nazvanie, Font, new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 5, e.Bounds.Width - 12, 18), Color.Black, fl); TextRenderer.DrawText(e.Graphics, k + "  ·  вопросов " + x.R.Count(r => !r.Szhato), new Font("Segoe UI", 8f), new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 23, e.Bounds.Width - 12, 16), Ser, fl);
        }
        void Novyj() { if (zanyat) { hod.Text = "Дождитесь ответа или нажмите «Стоп»."; return; } Otkryt(Chat.Novyj()); vvod.Focus(); }
        void Otkryt(Chat x)
        {
            if (zanyat) { Filtr(); return; } c = x; Ubrat(); posl = null; tab.Visible = false; chat.Zamri(true); chat.Clear(); zag.Text = c.Nazvanie;
            if (c.R.Count == 0) Kusok("Спросите простыми словами", "Как исправить ошибку при закрытии месяца?\nЧто за ошибка? И вставьте скриншот клавишами Ctrl+V\nКто нам должен и сколько? Слева внизу выберите базу\nПочему не запускается сервер? Выберите файлы из папки с журналами", Color.DimGray);
            foreach (var r in c.R) { Vopros(r); Otvet(r); } chat.Zamri(false); chat.SelectionStart = chat.TextLength; chat.Vniz(); Knopki(); Filtr(); sost.Invalidate(); hod.Text = "Enter - отправить, Shift+Enter - новая строка, Ctrl+V - вставить скриншот.";
        }
        void Pereimenovat()
        {
            using (var f = new Form { Text = "Название чата", ClientSize = new Size(420, 84), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = Font, BackColor = Color.White })
            {
                var t = new TextBox { Left = 12, Top = 12, Width = 396, Text = c.Nazvanie }; var ok = new Button { Text = "Сохранить", Left = 308, Top = 46, Width = 100, Height = 28, DialogResult = DialogResult.OK }; f.Controls.Add(t); f.Controls.Add(ok); f.AcceptButton = ok;
                if (f.ShowDialog(this) == DialogResult.OK && t.Text.Trim() != "") { c.Nazvanie = zag.Text = t.Text.Trim(); if (c.R.Count > 0) c.Sohranit(); Spisok(); }
            }
        }
        void UdalitChat()
        {
            if (MessageBox.Show(this, "Убрать чат «" + c.Nazvanie + "»?\r\n\r\nОн переедет в папку " + Path.Combine(Chat.Papka, "udalennye"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { c.Udalit(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); return; } Spisok(); Otkryt(Chat.Novyj());
        }
        void VFajl() { using (var f = new SaveFileDialog { Filter = "Текст (*.txt)|*.txt", FileName = Regex.Replace(c.Nazvanie, "[\\\\/:*?\"<>|\r\n]", " ") + ".txt" }) if (f.ShowDialog(this) == DialogResult.OK) try { File.WriteAllText(f.FileName, c.Tekst(), new UTF8Encoding(true)); hod.Text = "Сохранено: " + f.FileName; } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); } }

        // ---------- вложения ----------
        bool Vstavit()
        {
            try
            {
                if (Clipboard.ContainsFileDropList()) { Prilozhit(Clipboard.GetFileDropList().Cast<string>().ToArray()); return true; }
                if (Clipboard.ContainsText() || !Clipboard.ContainsImage()) return false; // из Excel приходит и текст, и картинка: человек ждёт текст
                using (var i = Clipboard.GetImage()) { if (i == null) return false; Dobavit(i); } return true;
            }
            catch (ExternalException) { hod.Text = "Буфер обмена занят другой программой. Вставьте ещё раз."; return true; }
        }
        void Dobavit(Image i) { if (vl.Count(EtoKart) >= 4) { hod.Text = "В одном вопросе до 4 картинок."; return; } vl.Add(Kartinka.Sohranit(i, c.PapkaKart)); Vlozheniya(); hod.Text = "Картинка приложена. На ней не должно быть паролей: её увидит модель."; }
        static bool EtoKart(string f) { return Kartinka.Vidy.Contains(Path.GetExtension(f).ToLower()); }
        void VybratFajly() { using (var f = new OpenFileDialog { Multiselect = true, Title = "Картинки и текстовые файлы", Filter = "Картинки и текст|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.txt;*.log;*.csv;*.xml;*.json;*.bsl;*.os;*.md;*.ini;*.sql;*.html;*.cfg;*.yml|Все файлы|*.*" }) if (f.ShowDialog(this) == DialogResult.OK) Prilozhit(f.FileNames); }
        void Prilozhit(string[] fl)
        {
            foreach (var f in fl)
            {
                if (Directory.Exists(f)) { hod.Text = "Это папка. Для папки выберите «Файлы из папки» в списке слева внизу."; continue; }
                if (EtoKart(f)) { try { using (var i = Kartinka.Zagruzit(f)) Dobavit(i); } catch (Exception) { hod.Text = "Картинка не открылась: " + Path.GetFileName(f); } continue; }
                if (!Fajly.Mozhno(f)) { hod.Text = "Не приложил " + Path.GetFileName(f) + ": беру картинки и текст, а файлы с паролями и ключами не беру."; continue; }
                if (vl.Count(x => !EtoKart(x)) >= 5) { hod.Text = "В одном вопросе до 5 файлов."; continue; } if (!vl.Contains(f)) vl.Add(f);
            }
            Vlozheniya(); vvod.Focus();
        }
        void Ekran()
        {
            var o = Opacity; Opacity = 0; if (Owner != null) Owner.Opacity = 0; Application.DoEvents(); Thread.Sleep(350);
            try { var r = Screen.FromControl(this).Bounds; using (var i = new Bitmap(r.Width, r.Height)) { using (var g = Graphics.FromImage(i)) g.CopyFromScreen(r.Location, Point.Empty, r.Size); Dobavit(i); } } catch (Exception ex) { hod.Text = "Экран не снялся: " + ex.Message; } finally { Opacity = o; if (Owner != null) Owner.Opacity = 1; Activate(); }
        }
        void Vlozheniya()
        {
            foreach (Control x in vlozh.Controls.Cast<Control>().ToList()) { var p = x.Controls.OfType<PictureBox>().FirstOrDefault(); if (p != null && p.Image != null) p.Image.Dispose(); x.Dispose(); } vlozh.Controls.Clear();
            foreach (var f in vl.ToList())
            {
                string ff = f; bool k = EtoKart(f); var p = new Panel { Width = k ? 82 : 190, Height = 60, BackColor = Svet, Margin = new Padding(0, 2, 8, 2) };
                var x = new Label { Text = "×", Width = 18, Height = 18, Left = p.Width - 18, Top = 0, TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.White, ForeColor = Color.Firebrick, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Cursor = Cursors.Hand }; x.Click += (s, e) => { if (zanyat) return; vl.Remove(ff); Vlozheniya(); }; p.Controls.Add(x);
                if (k) try { p.Controls.Add(new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = Kartinka.Zagruzit(f) }); } catch (Exception) { }
                if (!k) p.Controls.Add(new Label { Left = 6, Top = 20, Width = 164, Height = 34, AutoEllipsis = true, Text = Path.GetFileName(f) }); vlozh.Controls.Add(p);
            }
            bool est = vl.Count > 0; if (vlozh.Visible != est) { vlozh.Visible = est; vlozh.Parent.Parent.Height += est ? 74 : -74; }
        }
        void Ubrat() { vl.Clear(); Vlozheniya(); }

        // ---------- откуда брать данные ----------
        void Istochnik()
        {
            int i = gde.SelectedIndex; vyvod.Visible = i == 1 || i == 2; kak.Visible = i == 0 || i == 3; sost.Invalidate();
            if (i == istKod && ist != null) return;
            if (i == 1 && b == null) { MessageBox.Show(this, "Закройте это окно, выберите базу в списке и откройте ИИ снова.", Text); gde.SelectedIndex = 0; return; }
            if (i == 1 && b.IsSql) { MessageBox.Show(this, "Эту SQL-базу держит только сервер ibsrv, по COM её не прочитать. Подключитесь к ней по OData: адрес есть в окне «Публикация».", Text); gde.SelectedIndex = 0; return; }
            if (i == 1 && platform == null) { MessageBox.Show(this, "На компьютере нет подходящей 1С.", Text); gde.SelectedIndex = 0; return; }
            if (i == 1 && Core.IsRunning(b))
            {
                if (MessageBox.Show(this, "Базу держит её сервер ibsrv, вместе с ним по COM не войти.\r\n\r\nОстановить сервер? Открытые сеансы закроются, сначала сохраните работу.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) { gde.SelectedIndex = 0; return; }
                UseWaitCursor = true; try { Core.StopServer(b); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); gde.SelectedIndex = 0; return; } finally { UseWaitCursor = false; }
            }
            if (i == 1) // база на этом компьютере по COM: сами пробуем войти без пароля и нашими служебными парами
            {
                if (ist != null) { ist.Dispose(); ist = null; } istKod = i;
                AvtoVhodCom(ProgCom(), b.Connect.TrimEnd(';') + ";");
                return;
            }
            if (i == 2)
            {
                using (var f = new VhodVBazu("", true))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) { gde.SelectedIndex = 0; return; }
                    string a = f.Adres, u = f.User, p = f.Parol; if (ist != null) { ist.Dispose(); ist = null; } istKod = i;
                    Rabota("Читаю описание OData, до 3 минут...", () =>
                    {
                        IIstochnik n = new IstochnikOData(a, u, p); int k = n.Imena().Count;
                        Pokaz(() => { ist = n; Kusok("База открыта", "таблиц: " + k + ". Спрашивайте.", Color.FromArgb(0, 128, 60)); });
                    }, osh => { Kusok("Не получилось", osh, Color.Firebrick); gde.SelectedIndex = 0; });
                }
            }
            if (i == 3) using (var f = new FolderBrowserDialog { Description = "ИИ увидит имена текстовых файлов этой папки. Какие из них читать, вы подтвердите сами.", ShowNewFolderButton = false })
                { if (f.ShowDialog(this) != DialogResult.OK) { gde.SelectedIndex = 0; return; } papka = f.SelectedPath; hod.Text = "Папка: " + papka; }
        }

        // Крупная надпись по центру окна: что программа делает сейчас. Пусто - скрыть.
        void Gruz(string t) { Pokaz(() => { gruzNadpis.Text = t; gruzNadpis.Visible = t != ""; }); }
        string ProgCom() { var v = Core.Ver(platform); string prog = (v.Length > 1 && v[1] >= 5 ? "V85" : "V83") + ".COMConnector"; if (Type.GetTypeFromProgID(prog) == null && Type.GetTypeFromProgID("V83.COMConnector") != null) prog = "V83.COMConnector"; return prog; }
        // Служебные пары логин\tпароль из внешнего файла (рядом с exe или в %LOCALAPPDATA%\DevZapusk1C).
        // В сам exe пары не вшиты: наш Администратор1 - с правами админа, в открытый доступ нельзя. Файл кладут только на наши и клиентские машины.
        static List<string[]> nashiPary;
        static List<string[]> NashiPary()
        {
            if (nashiPary != null) return nashiPary; var l = new List<string[]>();
            foreach (var f in new[] { Path.Combine(Path.GetDirectoryName(Application.ExecutablePath) ?? "", "ii-vhod-parol.txt"), Path.Combine(Core.Home, "ii-vhod-parol.txt") })
                try { if (File.Exists(f)) { foreach (var ln in File.ReadAllLines(f, Encoding.UTF8)) { if (ln.StartsWith("#") || ln.Trim() == "") continue; var t = ln.Split('\t'); if (t[0].Trim() != "" && l.All(x => !x[0].Equals(t[0].Trim(), StringComparison.OrdinalIgnoreCase))) l.Add(new[] { t[0].Trim(), t.Length > 1 ? t[1] : "" }); } } } catch { }
            return nashiPary = l;
        }
        // Сам вход в базу на этом ПК: читаем пользователей, пробуем без пароля и нашими парами, не вышло - спрашиваем со списком.
        void AvtoVhodCom(string prog, string baza)
        {
            var pol = new List<Polzovateli1C.U>(); IstochnikCom got = null; string err = null; int tablic = 0;
            Func<string, string, string> str = (u, p) => baza + (u == "" && p == "" ? "" : "Usr=\"" + u.Replace("\"", "\"\"") + "\";Pwd=\"" + p.Replace("\"", "\"\"") + "\";");
            Rabota("Подключаюсь к базе...", () =>
            {
                Gruz("Читаю список пользователей базы...");
                string oshP; pol = Polzovateli1C.Spisok(b.FilePath, out oshP);
                var proby = new List<string[]>(); // [0] строка подключения, [1] подпись для прогресса (пароль в тексте не пишем)
                if (pol.Count == 0) proby.Add(new[] { str("", ""), "без пароля" });
                foreach (var x in pol.Where(x => !x.EstParol)) proby.Add(new[] { str(x.Imya, ""), "пользователь «" + x.Imya + "» без пароля" });
                foreach (var pr in NashiPary())
                {
                    if (pol.Count > 0 && pol.All(x => !x.Imya.Equals(pr[0], StringComparison.OrdinalIgnoreCase))) continue; // такого логина в базе нет
                    if (pr[1] == "" && pol.Any(x => x.Imya.Equals(pr[0], StringComparison.OrdinalIgnoreCase) && !x.EstParol)) continue; // беспарольного уже добавили
                    proby.Add(new[] { str(pr[0], pr[1]), "пользователь «" + pr[0] + "»" + (pr[1] == "" ? " без пароля" : " с нашим паролем") });
                }
                if (proby.Count == 0) { err = null; return; } // спросим у человека
                string osh; bool stop;
                got = IstochnikCom.Vojti(prog, proby.Select(x => x[0]).ToList(), k => Gruz("Пробую войти (" + (k + 1) + " из " + proby.Count + "): " + proby[k][1] + "..."), out osh, out stop);
                if (got != null) { try { Gruz("База открыта, читаю состав..."); tablic = got.Imena().Count; } catch { } }
                else if (stop) err = osh;
            }, null, () =>
            {
                Gruz("");
                if (got != null) { ist = got; Kusok("База открыта", (got.Konfiguraciya == "" ? "" : got.Konfiguraciya + ", ") + "таблиц: " + tablic + ". Вошёл сам, пароль не понадобился. Спрашивайте.", Color.FromArgb(0, 128, 60)); return; }
                if (err != null) Kusok("Сам войти не смог", err, Color.Firebrick);
                PokazatFormuVhoda(pol, prog, baza);
            });
        }
        // Человек выбирает пользователя из списка и вводит пароль.
        void PokazatFormuVhoda(List<Polzovateli1C.U> pol, string prog, string baza)
        {
            using (var f = new VhodVBazu(b.Name, false, pol))
            {
                if (f.ShowDialog(this) != DialogResult.OK) { gde.SelectedIndex = 0; return; }
                string u = f.User, p = f.Parol;
                string str = baza + (u == "" && p == "" ? "" : "Usr=\"" + u.Replace("\"", "\"\"") + "\";Pwd=\"" + p.Replace("\"", "\"\"") + "\";");
                Rabota("Вхожу в базу. Большая база открывается несколько минут...", () =>
                {
                    string osh; bool stop; var n = IstochnikCom.Vojti(prog, new List<string> { str }, null, out osh, out stop);
                    if (n == null) throw new Exception(osh == "" ? "Войти не удалось." : osh);
                    int k = n.Imena().Count;
                    Pokaz(() => { ist = n; Kusok("База открыта", (n.Konfiguraciya == "" ? "" : n.Konfiguraciya + ", ") + "таблиц: " + k + ". Спрашивайте.", Color.FromArgb(0, 128, 60)); });
                }, osh => { Kusok("Не получилось", osh, Color.Firebrick); gde.SelectedIndex = 0; });
            }
        }

        // ---------- вопрос ----------
        static readonly HashSet<string> Razresheno = new HashSet<string>(); bool bezSzhatiya;
        void Sprosit()
        {
            string v = vvod.Text.Trim(); int i = gde.SelectedIndex; bool bz = i == 1 || i == 2; if (zanyat || v.Length < 2 && vl.Count == 0) return;
            if (bz && ist == null) { hod.Text = "База ещё не открыта."; return; }
            if (bz && vl.Count > 0) { hod.Text = "К вопросу по базе файлы не приложить. Выберите «Общий вопрос по 1С»."; return; }
            var sv = Svoya(); // выбран роутер человека: база и файлы уйдут ему, а не нам. Спрашиваем один раз.
            if (sv != null && sv.Value.Key.Gotov && !Katalog.Mozhno(this, sv.Value.Key)) return;
            if ((bz || i == 3) && sv != null && !Razresheno.Contains(sv.Value.Key.Id)) { if (MessageBox.Show(this, "Выбрана модель роутера «" + sv.Value.Key.Imya + "».\r\n\r\nЕму уйдут " + (bz ? "имена таблиц и строки ответа из вашей базы" : "имена и текст файлов из папки") + ". Отправить?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return; Razresheno.Add(sv.Value.Key.Id); }
            var kart = vl.Where(EtoKart).ToList(); var fajl = vl.Where(x => !EtoKart(x)).ToList(); if (v.Length < 2) v = kart.Count > 0 ? "Что на картинке? Если это ошибка, как её исправить?" : "Разберите приложенные файлы.";
            var x0 = c.R.LastOrDefault(x => x.Zanyato > 0); // контекст почти полон - сначала сжимаем начало разговора
            bool szhimat = !bezSzhatiya; bezSzhatiya = false; if (szhimat && x0 != null && !x0.Szhato && x0.Kontekst > 0 && x0.Zanyato > x0.Kontekst * .8 && c.R.Count(x => !x.Szhato && x.O != "") > 1) { Szhat(Sprosit); return; }
            var r = new Replika { Vremya = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"), V = v, Kart = kart.Select(Path.GetFileName).ToList(), Fajly = fajl.Select(Path.GetFileName).ToList(), Rezhim = bz ? "база" : new[] { "вопрос", "штурм", "оркестратор" }[kak.SelectedIndex] + (i == 3 ? ", файлы" : "") };
            if (c.R.Count == 0) { chat.Clear(); if (c.Nazvanie == "Новый чат") { string n = Regex.Replace(v, @"\s+", " "); c.Nazvanie = zag.Text = n.Length > 60 ? n.Substring(0, 60).TrimEnd() + "..." : n; } }
            vvod.Clear(); Ubrat(); Vopros(r); int rez = kak.SelectedIndex; bool sov = rez > 0, tb = vyvod.Checked; string konf = platform == null ? "" : "1С " + Core.Title(platform);
            var z = new Dictionary<string, object> { { "model", model.SelectedIndex >= 0 && model.SelectedIndex < modeli.Count ? Js.Str(modeli[model.SelectedIndex], "imya") : "" }, { "usilie", new[] { "net", "low", "high" }[usilie.SelectedIndex] }, { "istoriya", c.Istoriya(!bz) }, { "zhurnal", IiSoglasie.Zhurnal }, { "versiya", Versiya.Nomer }, { "kontekst", konf } };
            var u = upr = new Router.Upravlenie(); c.R.Add(r); var nach = DateTime.Now; bool nachat = false;
            Action<Dictionary<string, object>> sob = d =>
            {
                string k = Js.Str(d, "k"), h = Js.Str(d, "hod"), du = Js.Str(d, "dumaet"); if (h != "") Hod(h); if (du != "") Hod("Модель думает, написала себе " + Tys(int.Parse(du)) + " знаков...");
                if (k != "") Pokaz(() => { if (u.Ostanovlen) return; if (!nachat) { nachat = true; hod.Text = "Отвечает..."; Shapka("ИИ", Color.FromArgb(0, 128, 60)); } Dopisat(k); });
            };
            var gol = Golosa(z, sov); bool svoj = Svoya() != null; Rabota(bz ? "Думаю..." : rez == 1 ? "Мозговой штурм..." : rez == 2 ? "Оркестратор: составляю план..." : "Думаю...", () =>
            {
                try
                {
                    if (bz)
                    {
                        var ot = VoprosKBaze.Otvet(ist, v, Hod, z, u, sv == null ? (Func<Dictionary<string, object>, Dictionary<string, object>>)null : q0 => SvoiRezhimy.Sprosit(sv.Value, q0, null, u)); Uchest(r, ot.Vse); r.Zapros = ot.Zapros;
                        if (ot.T == null) { r.O = ot.Poyasnenie == "" ? "По этим данным ответить не получилось. Спросите точнее." : ot.Poyasnenie; r.Zapros = ""; return; }
                        r.Kolonki = ot.T.Kolonki; r.Stroki = ot.T.Stroki; r.O = ot.Poyasnenie + "\nСтрок: " + ot.T.Stroki.Count + (ot.T.Obrezana || ot.T.Stroki.Count >= IstochnikCom.Predel ? ". Это предел, в базе может быть больше" : "") + ". Таблица ниже." + (ot.T.Itogi == "" ? "" : "\nИтого: " + ot.T.Itogi);
                        if (tb && ot.T.Stroki.Count > 0) { Hod("ИИ делает выводы по таблице..."); var q = new Dictionary<string, object>(z); q.Remove("istoriya"); q["rezhim"] = "obyasnit"; q["vopros"] = v; q["zapros"] = ot.Zapros; q["tablica"] = (ot.T.Itogi == "" ? "" : "ИТОГО ПО ВСЕМ СТРОКАМ: " + ot.T.Itogi + "\n") + ot.T.Tekst(11000); var w = sv != null ? SvoiRezhimy.Sprosit(sv.Value, q, sob, u) : Router.Potok(q, sob, u); Uchest(r, new List<Dictionary<string, object>> { w }); r.O += "\n\nВыводы: " + Js.Str(w, "otvet"); }
                        return;
                    }
                    var fl = new List<object>(); foreach (var f in fajl) fl.Add(Fajl(Path.GetFileName(f), f, fajl.Count));
                    if (i == 3)
                    {
                        Hod("Смотрю список файлов..."); var im = Fajly.Spisok(papka); if (im.Count == 0) throw new Exception("В папке нет текстовых файлов, которые можно показать ИИ.");
                        Hod("ИИ выбирает файлы из " + im.Count + "..."); var vb = Js.Spisok(sv != null ? SvoiRezhimy.Sprosit(sv.Value, new Dictionary<string, object> { { "rezhim", "fajly" }, { "vopros", v }, { "imena", im } }, null, u) : Router.Sprosit("fajly", "vopros", v, "imena", im), "fajly"); bool da = false;
                        if (vb.Count > 0) Invoke(new Action(() => da = MessageBox.Show(this, "ИИ просит прочитать:\r\n\r\n" + string.Join("\r\n", vb) + "\r\n\r\nИз большого файла уйдут начало и конец. Отправить?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes));
                        if (vb.Count > 0 && !da) { r.O = "Файлы не отправлены."; return; }
                        foreach (var f in vb.Where(im.Contains)) { string imya = Regex.Replace(f, @" \(\d+ КБ\)$", ""); r.Fajly.Add(imya); fl.Add(Fajl(imya, Path.Combine(papka, imya), vb.Count)); }
                    }
                    if (fl.Count > 5) fl = fl.Take(5).ToList();
                    z["vopros"] = v; z["fajly"] = fl; z["kartinki"] = r.Kart.Select(k => Kartinka.Dannye(Path.Combine(c.PapkaKart, k))).Where(k => k != null).ToList();
                    if (rez == 1 && gol.Count == 1 || rez == 0 && !svoj) // всё на нашем роутере: он сам проводит штурм
                    {
                        z["rezhim"] = sov ? "sovet" : "bystro"; var o = Router.Potok(z, sob, u); r.O = Js.Str(o, "otvet"); Uchest(r, new List<Dictionary<string, object>> { o }); var ml = Js.Spisok(o, "modeli"); if (sov && ml.Count > 1) r.Model = string.Join(" + ", ml.Where(m => !m.StartsWith("итог")).GroupBy(m => m).Select(g => g.Key + (g.Count() > 1 ? " ×" + g.Count() : ""))) + ", " + ml.Last(); return;
                    }
                    z["zhurnal_v_konce"] = z["zhurnal"]; z["zhurnal"] = false; var pl = new List<string>(); var vs = rez == 0 ? new List<Dictionary<string, object>> { gol[0].Sprosit("", v, fl.Count > 0 ? fl : null, sob, u) } : rez == 1 ? Dirizher.Shturm(gol, v, z, sob, u) : Dirizher.Orkestr(gol, v, z, sob, u, pl); r.Plan = string.Join("\n", pl);
                    r.O = Js.Str(vs.Last(), "otvet"); Uchest(r, vs); if (vs.Count > 1) r.Model = string.Join(" + ", vs.Take(vs.Count - 1).Select(Kto).GroupBy(m => m).Select(g => g.Key + (g.Count() > 1 ? " ×" + g.Count() : ""))) + ", итог: " + Kto(vs.Last());
                }
                catch (Exception ex) { r.Osh = u.Ostanovlen ? "Остановлено." : ex.Message; if (u.Tekst.Length > 0) r.O = u.Tekst.ToString() + "\n\n[ответ не закончен]"; }
                finally { r.Sek = Math.Round((DateTime.Now - nach).TotalSeconds, 1); r.Router = u.Kto; }
            }, null, () => { upr = null; try { c.Sohranit(); } catch (Exception ex) { hod.Text = "Чат не сохранился: " + ex.Message; } if (nachat) Otkryt(c); else Otvet(r); vse = Chat.Vse(); Filtr(); Knopki(); sost.Invalidate(); hod.Text = r.Osh == "" ? "Готово за " + (int)r.Sek + " с. ИИ ошибается, проверяйте важное." : r.Osh == "Остановлено." ? r.Osh : "Не получилось."; });
        }
        static string Kto(Dictionary<string, object> o) { object s; return o.TryGetValue("stat", out s) && s is Dictionary<string, object> ? Js.Str((Dictionary<string, object>)s, "model") : ""; }
        static object Fajl(string imya, string put, int n) { return new Dictionary<string, object> { { "imya", imya }, { "tekst", Otchet.Skryt(Fajly.Prochitat(put, 56000 / Math.Max(1, n))) } }; }
        static void Uchest(Replika r, List<Dictionary<string, object>> l)
        {
            foreach (var o in l)
            {
                object s; if (Js.Str(o, "id") != "") r.Id = Js.Str(o, "id"); if (!o.TryGetValue("stat", out s) || !(s is Dictionary<string, object>)) { if (r.Model == "") r.Model = string.Join(", ", Js.Spisok(o, "modeli")); continue; }
                var d = (Dictionary<string, object>)s; Func<string, double> n = k => { object x; return d.TryGetValue(k, out x) && x != null ? Convert.ToDouble(x) : 0; };
                r.Model = Js.Str(d, "model"); r.Usilie = Js.Str(d, "usilie"); r.Vhod += (int)n("vhod"); r.Vyhod += (int)n("vyhod"); r.Rub += n("rub"); r.Zanyato = (int)n("zanyato"); r.Kontekst = (int)n("kontekst");
            }
        }
        void Stop() { if (upr != null) { upr.Stop(); hod.Text = "Останавливаю..."; } else hod.Text = "Это остановить нельзя, подождите."; }
        void Szhat(Action potom)
        {
            var r = new Replika { Szhato = true, Vremya = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"), V = "Начало разговора сжато", Rezhim = "сжатие" }; string osh = null; var i = c.Istoriya(false); var sv = Svoya();
            Rabota("Сжимаю начало разговора, чтобы освободить контекст...", () => { var o = sv != null ? SvoiRezhimy.Sprosit(sv.Value, new Dictionary<string, object> { { "rezhim", "szhat" }, { "istoriya", i } }, null, null) : Router.Sprosit("szhat", "istoriya", i); r.O = Js.Str(o, "otvet"); Uchest(r, new List<Dictionary<string, object>> { o }); }, e => osh = e, () =>
            {
                // Сжать не вышло, а человек ждёт ответа: спрашиваем без сжатия, лишнее начало разговора роутер отрежет сам.
                if (osh != null || r.O == "") { hod.Text = "Сжать не вышло: " + osh; if (potom != null) { bezSzhatiya = true; potom(); } return; } c.R.Add(r); try { c.Sohranit(); } catch (IOException) { } Vopros(r); Otvet(r); chat.Vniz(); sost.Invalidate(); hod.Text = "Начало разговора сжато, контекст освобождён."; if (potom != null) potom();
            });
        }
        void Rabota(string t, Action a, Action<string> neVyshlo, Action konec = null)
        {
            zanyat = true; go.Text = "Стоп"; gde.Enabled = spisok.Enabled = plus.Enabled = false; hod.Text = t;
            new Thread(() =>
            {
                string osh = null; try { a(); } catch (Exception ex) { osh = ex.Message; }
                Pokaz(() => { zanyat = false; go.Text = "Отправить"; gde.Enabled = spisok.Enabled = plus.Enabled = true; hod.Text = osh == null ? "Готово." : "Не получилось."; if (osh != null && neVyshlo != null) neVyshlo(osh); if (konec != null) konec(); vvod.Focus(); });
            }) { IsBackground = true }.Start();
        }
        void Hod(string t) { Pokaz(() => hod.Text = t); }
        void Pokaz(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

        // ---------- показ ----------
        void Shapka(string t, Color f) { chat.SelectionStart = chat.TextLength; chat.SelectionFont = new Font("Segoe UI", 9f, FontStyle.Bold); chat.SelectionColor = f; chat.SelectedText = t + "\n"; }
        void Dopisat(string t) { chat.SelectionStart = chat.TextLength; chat.SelectionFont = new Font("Segoe UI", 10.5f); chat.SelectionColor = Color.Black; chat.SelectedText = t.Replace("\r", ""); chat.Vniz(); }
        void Kusok(string kto, string t, Color f)
        {
            Shapka(kto, f); chat.SelectionStart = chat.TextLength; bool q = kto == "Запрос"; chat.SelectionFont = new Font(q ? "Consolas" : "Segoe UI", q ? 9f : 10.5f); chat.SelectionColor = f == Fiol || f == Color.FromArgb(0, 128, 60) ? Color.Black : f; chat.SelectedText = t.Trim().Replace("\r", "") + "\n\n"; chat.Vniz();
        }
        void Vopros(Replika r)
        {
            if (r.Szhato) return; Shapka("Вы  " + (r.Vremya.Length > 16 ? r.Vremya.Substring(0, 16) : ""), Fiol); foreach (var k in r.Kart) try { chat.Risunok(Path.Combine(c.PapkaKart, k), 260); } catch (Exception) { Dopisat("[картинка не найдена] "); } if (r.Kart.Count > 0) Dopisat("\n");
            if (r.Fajly.Count > 0) Dopisat("Файлы: " + string.Join(", ", r.Fajly) + "\n"); Dopisat(r.V.Trim() + "\n\n");
        }
        void Otvet(Replika r)
        {
            if (r.Szhato) { Kusok("Начало разговора сжато, ИИ помнит такой пересказ", r.O, Color.DimGray); return; }
            if (r.Plan != "") Kusok("План оркестратора", r.Plan, Color.DimGray); if (r.O != "") Kusok("ИИ", r.O, Color.FromArgb(0, 128, 60)); if (r.Zapros != "") Kusok("Запрос", r.Zapros, Color.DimGray); if (r.Osh != "" ) Kusok(r.Osh == "Остановлено." ? "Остановлено" : "Не получилось", r.Osh, Color.Firebrick);
            if (r.O != "") { chat.SelectionStart = Math.Max(0, chat.TextLength - 1); chat.SelectionFont = new Font("Segoe UI", 8.5f); chat.SelectionColor = Ser; chat.SelectedText = Podpis(r) + "\n"; }
            if (r.Kolonki.Count > 0) Tabl(new Tablica { Kolonki = r.Kolonki, Stroki = r.Stroki }); chat.Vniz();
        }
        public static string Podpis(Replika r) { return (r.Model == "" ? "" : r.Model + "  ·  ") + (r.Usilie == "" ? "" : "усилие: " + r.Usilie + "  ·  ") + r.Sek.ToString("0.#") + " с" + (r.Vhod + r.Vyhod > 0 ? "  ·  токенов " + Tys(r.Vhod + r.Vyhod) + "  ·  " + r.Rub.ToString("0.00") + " ₽" : "") + (r.Router == "" ? "" : "  ·  роутер " + r.Router) + (r.Ocenka == 0 ? "" : r.Ocenka > 0 ? "  ·  оценка: хорошо" : "  ·  оценка: плохо"); }
        void Knopki() { KnGoogle(); var r = c.R.LastOrDefault(); bool e = r != null && r.O != "" && !r.Szhato; bKop.Visible = e; bDa.Visible = bNet.Visible = e && r.Ocenka == 0; bCsv.Visible = posl != null && posl.Kolonki.Count > 0; }
        void Ocenit(int n)
        {
            var r = c.R.LastOrDefault(); if (r == null || zanyat) return; string p = "";
            if (n < 0) using (var f = new Form { Text = "Что не так?", ClientSize = new Size(420, 84), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = Font, BackColor = Color.White })
                { var t = new TextBox { Left = 12, Top = 12, Width = 396, MaxLength = 900 }; var ok = new Button { Text = "Сохранить", Left = 308, Top = 46, Width = 100, Height = 28, DialogResult = DialogResult.OK }; f.Controls.Add(t); f.Controls.Add(ok); f.AcceptButton = ok; if (f.ShowDialog(this) != DialogResult.OK) return; p = t.Text.Trim(); }
            r.Ocenka = n; r.Pochemu = p; try { c.Sohranit(); } catch (IOException) { } string id = r.Id; if (id != "") ThreadPool.QueueUserWorkItem(o => { try { Router.Sprosit("ocenka", "id", id, "ocenka", n, "pochemu", p); } catch (Exception) { } });
            Knopki(); hod.Text = "Оценка записана в журнал. Спасибо!";
        }
        void Tabl(Tablica t) { posl = t; tab.Rows.Clear(); tab.Columns.Clear(); foreach (var k in t.Kolonki) tab.Columns.Add(k, k); foreach (var s in t.Stroki) tab.Rows.Add(s.Cast<object>().ToArray()); tab.Visible = t.Kolonki.Count > 0; }
        public static void VExcel(Tablica t, Form w, string imya)
        {
            if (t == null) return; using (var f = new SaveFileDialog { Filter = "Таблица для Excel (*.csv)|*.csv", FileName = imya + " " + DateTime.Now.ToString("dd.MM.yyyy HH-mm") + ".csv" })
            {
                if (f.ShowDialog(w) != DialogResult.OK) return;
                // Ячейка, которая начинается с = + - @, в Excel стала бы формулой: число оставляем, текст прикрываем апострофом.
                Func<string, string> ya = x => { decimal n; if (x.Length > 0 && "=+-@".IndexOf(x[0]) >= 0 && !decimal.TryParse(x.Replace("\u00A0", "").Replace(" ", ""), out n)) x = "'" + x; return "\"" + x.Replace("\"", "\"\"") + "\""; };
                try { File.WriteAllLines(f.FileName, new[] { t.Kolonki }.Concat(t.Stroki).Select(s => string.Join(";", s.Select(ya))), new UTF8Encoding(true)); Process.Start(f.FileName); } catch (Exception ex) { MessageBox.Show(w, ex.Message, w.Text); }
            }
        }
    }

    // ---------- журнал качества: все вопросы и ответы этого компьютера ----------
    class ZhurnalOkno : Form
    {
        public string Otkryt; readonly List<KeyValuePair<Chat, Replika>> vse; List<KeyValuePair<Chat, Replika>> vid;
        readonly DataGridView t = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false };
        readonly TextBox p = new TextBox { Left = 12, Top = 9, Width = 260 }, det = new TextBox { Dock = DockStyle.Bottom, Height = 220, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, Font = new Font("Segoe UI", 10f) }; readonly ComboBox chto = new ComboBox { Left = 282, Top = 9, Width = 190, DropDownStyle = ComboBoxStyle.DropDownList }; readonly Label itog = new Label { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0), ForeColor = Color.FromArgb(110, 60, 170) };
        static readonly string[] Kol = { "Время", "Чат", "Вопрос", "Ответ", "Модель", "Усилие", "Режим", "Секунд", "Токенов", "₽", "Оценка", "Что не так" };
        public ZhurnalOkno()
        {
            Text = "Журнал вопросов и ответов"; Font = new Font("Segoe UI", 9f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(1080, 660); StartPosition = FormStartPosition.CenterParent; MinimizeBox = ShowInTaskbar = false;
            var v = new Panel { Dock = DockStyle.Top, Height = 40, Width = 1080 }; chto.Items.AddRange(new object[] { "Все ответы", "Плохие и с ошибкой", "Без оценки", "Дольше 30 секунд" }); chto.SelectedIndex = 0; var x = new Button { Text = "В Excel", Left = 484, Top = 6, Width = 80, Height = 28 }; var o = new Button { Text = "Открыть чат", Left = 572, Top = 6, Width = 100, Height = 28 };
            var g = new CheckBox { Text = "Отправлять вопросы и ответы на сервер для контроля качества", AutoSize = true, Left = 686, Top = 11, Checked = IiSoglasie.Zhurnal }; g.CheckedChanged += (s, e) => IiSoglasie.Zapisat(g.Checked); v.Controls.AddRange(new Control[] { p, chto, x, o, g });
            Controls.Add(t); Controls.Add(det); Controls.Add(itog); Controls.Add(v); int[] w = { 118, 150, 230, 250, 150, 90, 80, 60, 66, 46, 60, 120 }; for (int i = 0; i < Kol.Length; i++) { t.Columns.Add(Kol[i], Kol[i]); t.Columns[i].Width = w[i]; t.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable; }
            vse = Chat.Vse().SelectMany(c => c.R.Where(r => !r.Szhato).Select(r => new KeyValuePair<Chat, Replika>(c, r))).OrderByDescending(k => { DateTime d; return DateTime.TryParseExact(k.Value.Vremya, "dd.MM.yyyy HH:mm:ss", null, System.Globalization.DateTimeStyles.None, out d) ? d : DateTime.MinValue; }).ToList();
            p.TextChanged += (s, e) => Pokazat(); chto.SelectedIndexChanged += (s, e) => Pokazat(); t.SelectionChanged += (s, e) => Podrobno(); x.Click += (s, e) => IiOkno.VExcel(new Tablica { Kolonki = Kol.ToList(), Stroki = vid.Select(k => Stroka(k, false)).ToList() }, this, "Журнал ИИ");
            Action ot = () => { if (t.CurrentRow != null) { Otkryt = vid[t.CurrentRow.Index].Key.Id; Close(); } }; o.Click += (s, e) => ot(); t.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ot(); }; Pokazat();
        }
        static List<string> Stroka(KeyValuePair<Chat, Replika> k, bool kratko)
        {
            var r = k.Value; Func<string, string> q = s => kratko ? Regex.Replace(s.Length > 200 ? s.Substring(0, 200) : s, @"\s+", " ") : s; return new List<string> { r.Vremya, k.Key.Nazvanie, q(r.V + (r.Kart.Count > 0 ? " [картинок " + r.Kart.Count + "]" : "")), q(r.O == "" ? "ОШИБКА: " + r.Osh : r.O), r.Model, r.Usilie, r.Rezhim, r.Sek.ToString("0.#"), (r.Vhod + r.Vyhod).ToString(), r.Rub.ToString("0.00"), r.Ocenka > 0 ? "хорошо" : r.Ocenka < 0 ? "плохо" : "", r.Pochemu };
        }
        static bool Sboj(Replika r) { return r.Osh != "" && r.Osh != "Остановлено."; }
        void Pokazat()
        {
            string q = p.Text.Trim(); int i = chto.SelectedIndex; vid = vse.Where(k => (q == "" || (k.Value.V + "\n" + k.Value.O + "\n" + k.Key.Nazvanie).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0) && (i == 0 || i == 1 && (k.Value.Ocenka < 0 || Sboj(k.Value)) || i == 2 && k.Value.Ocenka == 0 || i == 3 && k.Value.Sek > 30)).ToList();
            t.Rows.Clear(); foreach (var k in vid) { int n = t.Rows.Add(Stroka(k, true).Cast<object>().ToArray()); if (k.Value.Ocenka < 0 || Sboj(k.Value)) t.Rows[n].DefaultCellStyle.BackColor = Color.MistyRose; else if (k.Value.Ocenka > 0) t.Rows[n].DefaultCellStyle.BackColor = Color.Honeydew; }
            int h = vid.Count(k => k.Value.Ocenka > 0), pl = vid.Count(k => k.Value.Ocenka < 0); itog.Text = "Вопросов: " + vid.Count + "  ·  хорошо " + h + ", плохо " + pl + ", с ошибкой " + vid.Count(k => Sboj(k.Value)) + (vid.Count > 0 ? "  ·  в среднем " + vid.Average(k => k.Value.Sek).ToString("0.#") + " с  ·  всего " + vid.Sum(k => k.Value.Rub).ToString("0.00") + " ₽" : ""); Podrobno();
        }
        void Podrobno() { if (t.CurrentRow == null || t.CurrentRow.Index >= vid.Count) { det.Text = ""; return; } var r = vid[t.CurrentRow.Index].Value; det.Text = ("ВОПРОС\n" + r.V + "\n\nОТВЕТ\n" + (r.O == "" ? r.Osh : r.O) + (r.Zapros == "" ? "" : "\n\nЗАПРОС\n" + r.Zapros) + "\n\n" + IiOkno.Podpis(r)).Replace("\r", "").Replace("\n", "\r\n"); }
    }

    // ---------- кто внутри: называем авторов ----------
    class KtoVnutri : Form
    {
        public KtoVnutri(List<Dictionary<string, object>> modeli)
        {
            Text = "Кто внутри"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(620, 470); Font = new Font("Segoe UI", 9.5f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None; int y = 14;
            Action<string, string, string> d = (z, t, u) => { Controls.Add(new Label { Left = 18, Top = y, Width = 584, Height = 20, Text = z, Font = new Font(Font, FontStyle.Bold) }); var l = new Label { Left = 18, Top = y + 20, Width = 584, AutoSize = true, MaximumSize = new Size(584, 0), Text = t }; Controls.Add(l); y += 22 + l.PreferredHeight; if (u != "") { var s = new LinkLabel { Left = 15, Top = y, AutoSize = true, Text = u }; s.LinkClicked += (a, b) => Ssylka.Otkryt(u); Controls.Add(s); y += 20; } y += 12; };
            d("Кто отвечает: " + string.Join(", ", modeli.Select(m => Js.Str(m, "vid"))), "Модели китайской компании DeepSeek. Мы обращаемся к ним по платному API, вы не платите.", "https://github.com/deepseek-ai");
            d("Сила моделей", Katalog.SilaChto + " У нас: " + string.Join(", ", modeli.Select(m => Js.Str(m, "vid")).Where(x => Katalog.Sila(x) > 0).Select(x => x + " - " + Katalog.Sila(x))) + ".", "https://artificialanalysis.ai/");
            d("Роутер: наш, открытый код", "Это не OpenRouter. Свой роутер на " + Brend.Routery.Count + " серверах: " + string.Join(", ", Brend.Routery.Select(x => new Uri(x).Host)) + ". Он прячет телефоны и пароли, считает лимит, проводит мозговой штурм. Не ответил первый сервер, программа идёт ко второму.", Brend.Git == "" ? "" : Brend.Git + "/tree/main/router");
            d("Агент для всего компьютера: DeepSeek Harness", "Программа компании DeepSeek, лицензия MIT. Мы её не переделываем: вы качаете её у автора, мы подключаем к ней роутер и навыки.", "https://github.com/deepseek-ai/deepseek-harness");
            d("Навыки по 1С: наши", "Рецепты из работы с базами 1С. Роутер добавляет подходящие к вопросу.", Brend.Git == "" ? "" : Brend.Git + "/tree/navyki");
            d("Запуск баз: ibsrv фирмы «1С»", "Автономный сервер входит в платформу 1С:Предприятие. Программа его не содержит и лицензию 1С не заменяет.", "");
            ClientSize = new Size(620, y + 46); var ok = new Button { Text = "Закрыть", Left = 502, Top = y + 4, Width = 100, Height = 30, DialogResult = DialogResult.Cancel }; Controls.Add(ok); CancelButton = ok;
        }
    }
}
