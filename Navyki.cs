// Навыки и исследования: взять наши и поделиться своими (41026, Михаил, 23.12.2026).
// Присланное людьми сразу никому не попадает: текст навыка чужой агент потом исполняет, поэтому его сначала читает человек.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace DevZapusk
{
    class Navyk { public string Imya = "", Nazvanie = "", Opisanie = "", Vid = "", Avtor = "", Fajl = ""; public List<string> Fajly = new List<string>(); }
    static class Navyki
    {
        static string Koren { get { return Brend.Git.Replace("https://github.com/", "https://raw.githubusercontent.com/").TrimEnd('/') + "/navyki/"; } }
        public static string Papka { get { return Path.Combine(Harness.Dom, "skills"); } }
        static bool Put(string p) { return p.Length < 200 && Regex.IsMatch(p, @"^skills/[A-Za-z0-9._/-]+$") && !p.Contains("..") && !p.Contains("//"); }
        public static List<Navyk> Spisok()
        {
            if (Brend.Git == "") return new List<Navyk>(); string t; using (var w = new WebClient { Encoding = Encoding.UTF8 }) t = w.DownloadString(Koren + "skills.json");
            return ((IEnumerable)Js.Iz(t)["skills"]).OfType<Dictionary<string, object>>().Select(x => new Navyk { Imya = Js.Str(x, "name"), Nazvanie = Js.Str(x, "title"), Opisanie = Js.Str(x, "description"), Vid = Js.Str(x, "vid"), Avtor = Js.Str(x, "avtor"), Fajl = Js.Str(x, "file"), Fajly = Js.Spisok(x, "files") })
                .Where(x => Regex.IsMatch(x.Imya, "^[a-z0-9]+(-[a-z0-9]+)*$") && Put(x.Fajl)).Select(x => { x.Fajly = x.Fajly.Where(f => Put(f) && f.StartsWith("skills/" + x.Imya + "/")).ToList(); if (x.Fajly.Count == 0) x.Fajly.Add(x.Fajl); if (x.Vid == "") x.Vid = "navyk"; return x; }).ToList();
        }
        public static string Tekst(Navyk n) { using (var w = new WebClient { Encoding = Encoding.UTF8 }) return w.DownloadString(Koren + n.Fajl); }
        static string Hesh(string t) { using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(Encoding.UTF8.GetBytes(t))).Replace("-", ""); }
        // Ставим навык со всеми его файлами. Человек поправил наш навык у себя - его правку откладываем рядом, а не затираем.
        public static int Postavit(List<Navyk> l, Action<string> hod)
        {
            string pam = Path.Combine(Papka, ".ii-agent.json"); var h = new Dictionary<string, object>(); try { if (File.Exists(pam)) h = Js.Iz(File.ReadAllText(pam, Encoding.UTF8)); } catch (Exception) { } int n = 0;
            // Качаем по восемь сразу, пишем по одному.
            var tx = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(); ServicePointManager.DefaultConnectionLimit = Math.Max(8, ServicePointManager.DefaultConnectionLimit); hod("Скачиваю файлов: " + l.Sum(x => x.Fajly.Count) + "...");
            try { System.Threading.Tasks.Parallel.ForEach(l.SelectMany(x => x.Fajly).Distinct(), new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 8 }, f => { using (var w = new WebClient { Encoding = Encoding.UTF8 }) tx[f] = w.DownloadString(Koren + f); }); } catch (AggregateException ex) { throw ex.InnerException; }
            foreach (var x in l)
                {
                    foreach (var f in x.Fajly)
                    {
                        string t = tx[f], rel = f.Substring(7), p = Path.Combine(Papka, rel.Replace('/', '\\')); Directory.CreateDirectory(Path.GetDirectoryName(p));
                        if (File.Exists(p)) { string st = File.ReadAllText(p, Encoding.UTF8); if (st == t) { h[rel] = Hesh(t); continue; } if (h.ContainsKey(rel) && Js.Str(h, rel) != Hesh(st)) File.Copy(p, p + ".moya-pravka_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss"), true); }
                        File.WriteAllText(p, t, new UTF8Encoding(false)); h[rel] = Hesh(t);
                    }
                    hod("Навыков и исследований: " + (++n) + " из " + l.Count);
                }
            Directory.CreateDirectory(Papka); File.WriteAllText(pam, Js.V(h), new UTF8Encoding(false)); return n;
        }
        public static bool Stoit(Navyk n) { return File.Exists(Path.Combine(Papka, n.Imya, "SKILL.md")); }
        // Свои навыки человека: всё, чего нет в нашем списке.
        public static List<string> Svoi(List<Navyk> nashi) { try { return Directory.GetFiles(Papka, "SKILL.md", SearchOption.AllDirectories).Concat(Directory.GetFiles(Papka, "*.md")).Where(f => !nashi.Any(n => f.StartsWith(Path.Combine(Papka, n.Imya) + "\\", StringComparison.OrdinalIgnoreCase))).ToList(); } catch (Exception) { return new List<string>(); } }
        public static string Otpravit(string vid, string imya, string avtor, string tekst)
        {
            var o = Router.Sprosit("podelitsya", "vid", vid, "imya", imya, "avtor", avtor, "tekst", tekst, "versiya", Versiya.Nomer); return Js.Str(o, "nomer");
        }
    }

    class NavykiOkno : Form
    {
        readonly ListView sp = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Left = 16, Top = 62, Width = 400, Height = 446, ShowGroups = true, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.None };
        readonly RichTextBox tx = new RichTextBox { Left = 428, Top = 62, Width = 456, Height = 446, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, DetectUrls = true, Font = new Font("Segoe UI", 9.5f) }; readonly Label st = new Label { Left = 16, Top = 516, Width = 868, Height = 22, ForeColor = Color.FromArgb(110, 60, 170) };
        List<Navyk> l = new List<Navyk>(); readonly Button bv, bs;
        public NavykiOkno()
        {
            Text = "Навыки и исследования"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(900, 590); Font = new Font("Segoe UI", 9.5f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None;
            Controls.Add(new Label { Left = 16, Top = 10, Width = 868, Height = 44, Text = "Рецепты из работы с базами 1С и наши проверки. Наш роутер сам берёт из них подходящее к вопросу, а агент DeepSeek Harness читает их с вашего компьютера. Есть свой рецепт - поделитесь: проверим и отдадим всем с вашим именем." });
            sp.Columns.Add("", 378); Func<int, int, string, Button> b = (x, w, t) => { var k = new Button { Left = x, Top = 546, Width = w, Height = 32, Text = t }; Controls.Add(k); return k; };
            bv = b(16, 250, "Поставить всё в Harness"); bs = b(276, 200, "Поделиться своим..."); var bg = b(486, 180, "Открыть на GitHub"); var bz = b(784, 100, "Закрыть"); bz.DialogResult = DialogResult.Cancel; CancelButton = bz; Controls.AddRange(new Control[] { sp, tx, st });
            bg.Click += (s, e) => Ssylka.Otkryt(Brend.Git + "/tree/navyki"); tx.LinkClicked += (s, e) => { if (Regex.IsMatch(e.LinkText, "^https?://", RegexOptions.IgnoreCase)) Ssylka.Otkryt(e.LinkText); };
            bs.Click += (s, e) => { using (var f = new PodelitsyaOkno(l)) if (f.ShowDialog(this) == DialogResult.OK) st.Text = "Отправлено, номер " + f.Nomer + ". Прочитаем и добавим, если рецепт полезен и безопасен. Спасибо!"; };
            bv.Click += (s, e) => Fon("Ставлю...", () => { int n = Navyki.Postavit(l, t => Pok(() => st.Text = t)); return "Поставлено: " + n + ". Папка " + Navyki.Papka; }, Pokazat);
            sp.SelectedIndexChanged += (s, e) => { var n = sp.SelectedItems.Count == 0 ? null : (Navyk)sp.SelectedItems[0].Tag; if (n == null) return; tx.Text = "Открываю..."; string t = null; Fon("", () => { t = Navyki.Tekst(n); return "Имя в Harness: /" + n.Imya + (n.Avtor == "" ? "" : ", автор: " + n.Avtor); }, () => { if (sp.SelectedItems.Count > 0 && sp.SelectedItems[0].Tag == n) tx.Text = Regex.Replace(t ?? "Не открылось.", @"(?s)^---.*?\n---\s*", "").Replace("\r", "").Replace("**", "").Replace("`", ""); }); };
            Shown += (s, e) => Fon("Читаю список с GitHub...", () => { l = Navyki.Spisok(); return "Навыков: " + l.Count(x => x.Vid == "navyk") + ", исследований: " + l.Count(x => x.Vid == "issledovanie") + ", команд для Harness: " + l.Count(x => x.Vid == "komanda") + ", от людей: " + l.Count(x => x.Vid == "ot-lyudej") + "."; }, Pokazat);
        }
        void Pok(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        void Fon(string t, Func<string> f, Action potom) { if (t != "") { st.Text = t; bv.Enabled = false; } new Thread(() => { string o; try { o = f(); } catch (Exception ex) { o = "Не вышло: " + ex.Message; } Pok(() => { st.Text = o; bv.Enabled = true; potom(); }); }) { IsBackground = true }.Start(); }
        void Pokazat()
        {
            var im = new Dictionary<string, string> { { "komanda", "Команды для Harness" }, { "issledovanie", "Исследования" }, { "ot-lyudej", "От людей" }, { "navyk", "Навыки 1С" } }; sp.BeginUpdate(); sp.Items.Clear(); sp.Groups.Clear();
            foreach (var g in im) { var gr = new ListViewGroup(g.Value); sp.Groups.Add(gr); foreach (var n in l.Where(x => x.Vid == g.Key)) sp.Items.Add(new ListViewItem((Navyki.Stoit(n) ? "✓ " : "") + (n.Vid == "komanda" ? "/" + n.Imya + " - " + n.Nazvanie.ToLower() : n.Nazvanie == "" ? n.Imya : n.Nazvanie), gr) { Tag = n, ToolTipText = n.Opisanie }); } sp.ShowItemToolTips = true; sp.EndUpdate();
            if (tx.Text == "" && sp.Items.Count > 0) tx.Text = "Выберите строку слева.\n\n✓ - уже стоит в Harness на этом компьютере.";
        }
    }

    class PodelitsyaOkno : Form
    {
        public string Nomer = ""; readonly ComboBox vid = new ComboBox { Left = 120, Top = 58, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList }; readonly TextBox im = new TextBox { Left = 120, Top = 90, Width = 484, MaxLength = 80 }, av = new TextBox { Left = 120, Top = 122, Width = 484, MaxLength = 60 };
        readonly TextBox t = new TextBox { Left = 16, Top = 186, Width = 588, Height = 250, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, MaxLength = 60000 }; readonly Label st = new Label { Left = 16, Top = 494, Width = 380, Height = 40, ForeColor = Color.FromArgb(110, 60, 170) };
        public PodelitsyaOkno(List<Navyk> nashi)
        {
            Text = "Поделиться навыком или исследованием"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(620, 542); Font = new Font("Segoe UI", 9.5f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None;
            Controls.Add(new Label { Left = 16, Top = 10, Width = 588, Height = 42, Text = "Опишите: какая была беда, что сделали по шагам, как проверили. Без фамилий, названий фирм, адресов и паролей: текст станет открытым для всех." });
            foreach (var x in new[] { new { y = 61, s = "Что это" }, new { y = 93, s = "Название" }, new { y = 125, s = "Автор" } }) Controls.Add(new Label { Left = 16, Top = x.y, Width = 100, Text = x.s }); vid.Items.AddRange(new object[] { "Навык (рецепт)", "Исследование" }); vid.SelectedIndex = 0; SendMessage(av.Handle, 0x1501, (IntPtr)1, "Имя или ник, можно пусто");
            var bf = new Button { Left = 16, Top = 152, Width = 160, Height = 28, Text = "Взять из файла..." }; var bm = new Button { Left = 184, Top = 152, Width = 200, Height = 28, Text = "Мои навыки из Harness" }; var g = new CheckBox { Left = 16, Top = 442, Width = 588, Height = 44, CheckAlign = ContentAlignment.TopLeft, TextAlign = ContentAlignment.TopLeft, Text = "Это моя работа. Согласен, чтобы её проверили и открыто выложили по лицензии MIT. Чужих данных в тексте нет." };
            var ok = new Button { Left = 404, Top = 500, Width = 104, Height = 32, Text = "Отправить", Enabled = false }; var no = new Button { Left = 516, Top = 500, Width = 88, Height = 32, Text = "Отмена", DialogResult = DialogResult.Cancel }; Controls.AddRange(new Control[] { vid, im, av, bf, bm, t, g, st, ok, no }); CancelButton = no;
            Action<string> iz = f => { try { if (!Fajly.Mozhno(f)) { st.Text = "Этот файл не беру: нужен текст, без паролей и ключей."; return; } string s = File.ReadAllText(f, Encoding.UTF8); t.Text = (s.Length > 60000 ? s.Substring(0, 60000) : s).Replace("\r", "").Replace("\n", "\r\n"); if (im.Text == "") im.Text = Path.GetFileName(f).ToUpper() == "SKILL.MD" ? Path.GetFileName(Path.GetDirectoryName(f)) : Path.GetFileNameWithoutExtension(f); } catch (Exception ex) { st.Text = ex.Message; } };
            bf.Click += (s, e) => { using (var f = new OpenFileDialog { Filter = "Текст|*.md;*.txt|Все файлы|*.*" }) if (f.ShowDialog(this) == DialogResult.OK) iz(f.FileName); };
            bm.Click += (s, e) => { var m = new ContextMenuStrip(); foreach (var f in Navyki.Svoi(nashi)) { string ff = f; m.Items.Add(f.Substring(Navyki.Papka.Length + 1), null, (a, b) => iz(ff)); } if (m.Items.Count == 0) m.Items.Add("Своих навыков в Harness пока нет").Enabled = false; m.Show(bm, new Point(0, bm.Height)); };
            g.CheckedChanged += (s, e) => ok.Enabled = g.Checked; ok.Click += (s, e) =>
            {
                string n = im.Text.Trim(), tt = t.Text.Trim(); if (n.Length < 4 || tt.Length < 80) { st.Text = "Нужны название и текст хотя бы на несколько строк."; return; } string z = Otchet.Skryt(tt); if (z != tt && MessageBox.Show(this, "Похоже, в тексте есть пароль, телефон или адрес. Мы заменили их звёздочками. Посмотрите текст ещё раз и нажмите «Отправить» снова.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning) == DialogResult.OK) { t.Text = z; return; }
                ok.Enabled = false; st.Text = "Отправляю..."; string v = vid.SelectedIndex == 0 ? "navyk" : "issledovanie", a = av.Text.Trim(); new Thread(() => { string o = null; try { Nomer = Navyki.Otpravit(v, n, a, tt); } catch (Exception ex) { o = ex.Message; } try { BeginInvoke(new Action(() => { ok.Enabled = true; if (o != null) st.Text = "Не отправилось: " + o; else DialogResult = DialogResult.OK; })); } catch (InvalidOperationException) { } }) { IsBackground = true }.Start();
            };
        }
        [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
    }
}
