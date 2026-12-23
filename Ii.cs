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
        public class Upravlenie { public volatile bool Ostanovlen; public volatile HttpWebRequest Rq; public string Kto = ""; public readonly StringBuilder Tekst = new StringBuilder(); public void Stop() { Ostanovlen = true; var r = Rq; if (r != null) try { r.Abort(); } catch { } } }
        // Живой роутер рассказывает, какие модели за ним стоят.
        public static Dictionary<string, object> Zhiv()
        {
            foreach (var a in Brend.Routery.Where(x => x.EndsWith("/ii"))) try
                {
                    var rq = (HttpWebRequest)WebRequest.Create(a.Substring(0, a.Length - 2) + "zhiv"); rq.Timeout = rq.ReadWriteTimeout = 8000; using (var rs = rq.GetResponse()) using (var r = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) return Js.Iz(r.ReadToEnd());
                }
                catch (Exception) { }
            return null;
        }
        public static Dictionary<string, object> Sprosit(Dictionary<string, object> z) { return Potok(z, null, null); }
        // sob == null: обычный ответ целиком. Иначе ответ идёт строками: ход, куски текста, итог.
        public static Dictionary<string, object> Potok(Dictionary<string, object> z, Action<Dictionary<string, object>> sob, Upravlenie u)
        {
            u = u ?? new Upravlenie(); if (sob != null) z["potok"] = true; string osh = "Адрес роутера ИИ не задан."; var telo = Encoding.UTF8.GetBytes(Js.V(z));
            foreach (var a in Brend.Routery)
            {
                if (u.Ostanovlen) throw new Exception("Остановлено.");
                try
                {
                    var rq = (HttpWebRequest)WebRequest.Create(a); u.Rq = rq; rq.Method = "POST"; rq.ContentType = "application/json"; rq.Timeout = rq.ReadWriteTimeout = 150000; rq.UserAgent = "ii-agent/" + Versiya.Nomer;
                    using (var s = rq.GetRequestStream()) s.Write(telo, 0, telo.Length);
                    using (var rs = rq.GetResponse()) using (var r = new StreamReader(rs.GetResponseStream(), Encoding.UTF8))
                    {
                        u.Kto = new Uri(a).Host; if (sob == null) return Js.Iz(r.ReadToEnd()); string l;
                        while ((l = r.ReadLine()) != null)
                        {
                            if (l.Trim() == "") continue; var d = Js.Iz(l); object it; if (d.TryGetValue("itog", out it) && it is Dictionary<string, object>) return (Dictionary<string, object>)it;
                            if (d.ContainsKey("otvet")) return d; if (d.ContainsKey("oshibka")) throw new Exception(Js.Str(d, "oshibka")); u.Tekst.Append(Js.Str(d, "k")); sob(d);
                        }
                        throw new IOException("ответ оборвался");
                    }
                }
                catch (WebException ex)
                {
                    if (u.Ostanovlen) throw new Exception("Остановлено."); var o = ex.Response as HttpWebResponse;
                    if (o == null) { osh = "Нет связи с ИИ: " + ex.Message; Core.Zhurnal("ИИ: " + new Uri(a).Host + " " + ex.Status); if (u.Tekst.Length > 0) break; continue; }
                    string t = ""; try { using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8)) t = Js.Str(Js.Iz(r.ReadToEnd()), "oshibka"); } catch { }
                    osh = t != "" ? t : "ИИ ответил ошибкой " + (int)o.StatusCode + "."; Core.Zhurnal("ИИ: " + new Uri(a).Host + " HTTP " + (int)o.StatusCode);
                    if ((int)o.StatusCode == 400) break;
                }
                catch (IOException ex) { if (u.Ostanovlen) throw new Exception("Остановлено."); osh = "Связь с ИИ оборвалась: " + ex.Message; Core.Zhurnal("ИИ: " + new Uri(a).Host + " обрыв"); if (u.Tekst.Length > 0) break; }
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
    class OtvetBazy { public Tablica T; public string Zapros = "", Poyasnenie = ""; public readonly List<Dictionary<string, object>> Vse = new List<Dictionary<string, object>>(); }
    static class VoprosKBaze
    {
        public static OtvetBazy Otvet(IIstochnik ist, string vopros, Action<string> hod, Dictionary<string, object> obshee, Router.Upravlenie u)
        {
            var ot = new OtvetBazy(); Func<string, object[], Dictionary<string, object>> spr = (rz, kv) =>
            {
                var z = new Dictionary<string, object>(obshee ?? new Dictionary<string, object>()); z["rezhim"] = rz; z["vopros"] = vopros; for (int i = 0; i < kv.Length; i += 2) z[(string)kv[i]] = kv[i + 1]; var o = Router.Potok(z, null, u); ot.Vse.Add(o); return o;
            };
            hod("Читаю список таблиц базы..."); var im = ist.Imena(); hod("ИИ выбирает нужные таблицы из " + im.Count + "..."); var ob = Js.Spisok(spr("obekty", new object[] { "imena", im }), "obekty"); string polya = ist.Polya(ob), byl = "", osh = "";
            for (int i = 0; ; i++)
            {
                hod(i == 0 ? "ИИ пишет запрос: " + string.Join(", ", ob) + "..." : "Запрос с ошибкой, ИИ исправляет, попытка " + (i + 1) + "...");
                var o = spr("zapros", new object[] { "polya", polya, "yazyk", ist.Yazyk, "byl", byl, "oshibka", osh }); ot.Zapros = Js.Str(o, "zapros"); ot.Poyasnenie = Js.Str(o, "poyasnenie"); if (ot.Zapros == "") return ot;
                if (u != null && u.Ostanovlen) throw new Exception("Остановлено."); hod("Выполняю запрос в базе...");
                try { ot.T = ist.Zapros(ot.Zapros); return ot; }
                catch (Exception ex) { if (i >= 2) throw new Exception("ИИ не смог составить верный запрос за 3 попытки. Спросите проще или точнее.\r\n\r\nПоследняя ошибка базы: " + ex.Message); byl = ot.Zapros; osh = ex.Message; }
            }
        }
    }

    // Файлы: только папка, которую выбрал человек, только чтение, только текст. Файлы с паролями и ключами не показываем вовсе.
    static class Fajly
    {
        static readonly string[] Tekst = { ".txt", ".log", ".csv", ".xml", ".json", ".bsl", ".os", ".md", ".ini", ".html", ".htm", ".sql", ".bat", ".cmd", ".ps1", ".yml", ".yaml", ".v8i", ".lst", ".cfg", ".conf" };
        static readonly Regex Nelzya = new Regex(@"парол|password|passw|secret|секрет|token|токен|credential|cookie|id_rsa|\.pem$|\.key$|\.pfx$|\.env$|wallet|кошел", RegexOptions.IgnoreCase);
        public static bool Mozhno(string f) { return Tekst.Contains(Path.GetExtension(f).ToLower()) && !Nelzya.IsMatch(Path.GetFileName(f)); }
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

    static class IiSoglasie
    {
        static string Flag { get { return Path.Combine(Core.Home, "ii-soglasie-2.txt"); } }
        public static bool Zhurnal { get { try { return File.ReadAllText(Flag, Encoding.UTF8).Contains("zhurnal=1"); } catch (IOException) { return false; } } }
        public static void Zapisat(bool zh) { try { File.WriteAllText(Flag, "Согласие на ИИ " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") + "\r\nzhurnal=" + (zh ? 1 : 0), Encoding.UTF8); } catch { } }
        public static bool Est(Form w)
        {
            if (File.Exists(Flag)) return true;
            using (var f = new Form { Text = Brend.Imya, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(560, 414), Font = new Font("Segoe UI", 9.5f), BackColor = Color.White, AutoScaleMode = AutoScaleMode.None })
            {
                f.Controls.Add(new Label { Left = 16, Top = 14, Width = 528, Height = 270, Text = "ИИ отвечает через интернет. Что уходит с компьютера:\r\n\r\n- вопрос, приложенные картинки и файлы, прошлые реплики этого чата;\r\n- при вопросе к базе: имена её таблиц и полей, без данных;\r\n- таблица с ответом: только если вы поставите галочку;\r\n- файлы из папки: только те, которые вы подтвердите.\r\n\r\n" +
                    "Всё это идёт на сервер программы (" + string.Join(", ", Brend.Routery.Select(x => new Uri(x).Host)) + "), а оттуда модели DeepSeek (Китай). Телефоны, почту, пароли и длинные номера в тексте сервер закрывает. На картинках он закрыть их не может: не присылайте снимки с паролями.\r\n\r\nЧаты хранятся на этом компьютере. ИИ ошибается: проверяйте ответ, перед изменением базы делайте копию." });
                var g = new CheckBox { Left = 16, Top = 290, Width = 528, Height = 58, Checked = true, CheckAlign = ContentAlignment.TopLeft, TextAlign = ContentAlignment.TopLeft, Text = "Разрешаю разработчику хранить мои вопросы и ответы 30 дней для проверки качества. Телефоны и пароли скрыты, картинки, файлы и таблицы не сохраняются. Снять можно здесь и потом в журнале." };
                var da = new Button { Text = "Согласен", Left = 328, Top = 364, Width = 104, Height = 32, DialogResult = DialogResult.OK }; var no = new Button { Text = "Нет", Left = 440, Top = 364, Width = 104, Height = 32, DialogResult = DialogResult.Cancel }; f.Controls.AddRange(new Control[] { g, da, no }); f.AcceptButton = da; f.CancelButton = no;
                if (f.ShowDialog(w) != DialogResult.OK) return false; Zapisat(g.Checked); return true;
            }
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
                sb.Append("    - id: llm-pi-ai-ii-agent" + (++n) + "\n      name: '@deepseek-ai/dsh-llm-pi-ai/provider'\n      config:\n        provider: ii-agent" + n + "\n        displayName: '" + Brend.Imya.Replace("'", "''") + ": роутер " + n + ", " + new Uri(r).Host + (n > 1 ? " (запасной)" : "") +
                    "'\n        apiKeyEnv: II_AGENT_KEY\n        api: openai-completions\n        baseURL: '" + r.Substring(0, r.Length - 3).Replace("'", "") + "/v1'\n        compat:\n          maxTokensField: max_tokens\n          thinkingFormat: deepseek\n        models:\n          - id: ii-agent\n            name: 'DeepSeek V4.1 Flash через наш роутер'\n            contextWindow: 128000\n            maxTokens: 8000\n            input: [text, image]\n            reasoningEfforts:\n              off:\n              low: low\n              high: high\n        reasoning: low\n");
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
                b2.Enabled = false; new Thread(() => { string o = null; try { Harness.Nastroit(t => Pok(() => st.Text = t)); } catch (Exception ex) { o = ex.Message; } Pok(() => { b2.Enabled = true; Sost(); st.Text = o == null ? "Готово. В Harness выберите «DeepSeek V4.1 Flash через наш роутер». Если он был открыт, перезапустите его." : "Не вышло: " + o; }); }) { IsBackground = true }.Start();
            };
            b3.Click += (s, e) => { string x = Harness.Exe(); if (x == null) st.Text = "Harness не найден. Скачайте и установите его."; else try { Process.Start(x); } catch (Exception ex) { st.Text = ex.Message; } };
            ot.LinkClicked += (s, e) => { try { Harness.Otklyuchit(); Sost(); st.Text = "Отключено. Навыки остались в папке " + Path.Combine(Harness.Dom, "skills"); } catch (Exception ex) { st.Text = ex.Message; } };
            Sost();
        }
        void Pok(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        void Sost() { bool u = Harness.Exe() != null, p = Harness.Podklyuchen; st.Text = (u ? "Harness установлен. " : "Harness не установлен. ") + (p ? "Наш ИИ подключён." : "Наш ИИ ещё не подключён."); }
    }
}
