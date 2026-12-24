// Каталог роутеров ИИ: кто есть кто, свой ключ, проверка делом, выбор моделей (41026, Михаил, 23.12.2026).
// Подключённые роутеры видны и в нашем окне, и в DeepSeek Harness. Ключ лежит только на этом компьютере.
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
    class Rou
    {
        public string Id, Imya, Gruppa, Kto, Chto, Besplatno, Git, Sajt, Klyuch, Url, Rf, Api, BkModeli; public bool BezKlyucha, Lokalnyj; public List<ModelR> Gotovye = new List<ModelR>();
        public Rou(Dictionary<string, object> d)
        {
            Func<string, string> s = k => Js.Str(d, k); Id = s("id"); Imya = s("imya"); Gruppa = s("gruppa"); Kto = s("kto"); Chto = s("chto"); Besplatno = s("besplatno"); Git = s("git"); Sajt = s("sajt"); Klyuch = s("klyuch"); Url = s("url"); Rf = s("rf"); Api = s("api"); BkModeli = s("bezklyucha_modeli"); BezKlyucha = s("bezklyucha") == "True"; Lokalnyj = s("lokalnyj") == "True"; object g; int n;
            if (BezKlyucha && !Lokalnyj && d.TryGetValue("gotovye", out g) && g is IEnumerable) foreach (var x in ((IEnumerable)g).OfType<Dictionary<string, object>>()) if (Js.Str(x, "id") != "") Gotovye.Add(new ModelR { Id = Js.Str(x, "id"), Imya = Js.Str(x, "imya"), Okno = int.TryParse(Js.Str(x, "okno"), out n) ? n : 0, Kartinki = Js.Str(x, "kartinki") == "True" });
        }
    }
    public class ModelR { public string Id = "", Imya = ""; public int Okno; public bool Kartinki; }
    public class Podkl { public string Id = "", Imya = "", Url = "", Api = "", Zakryto = ""; [System.Web.Script.Serialization.ScriptIgnore] public bool Gotov; public List<ModelR> Modeli = new List<ModelR>(); }

    static class Katalog
    {
        static string Fajl { get { return Path.Combine(Core.Home, "routery-moi.json"); } }
        static string Kesh { get { return Path.Combine(Core.Home, "katalog-routerov.json"); } }
        public static string Obnovleno = "";
        // Сила модели: чужая независимая оценка, лежит в каталоге с датой и источником. Нет оценки - так и пишем, свою не придумываем.
        static Dictionary<string, object> sila;
        static Dictionary<string, object> SilaD() { if (sila == null) Vse(); return sila ?? new Dictionary<string, object>(); }
        public static int Sila(string imya) { object o; int n; var d = SilaD(); return d.TryGetValue("modeli", out o) && o is Dictionary<string, object> && int.TryParse(Js.Str((Dictionary<string, object>)o, imya), out n) ? n : 0; }
        static bool Okolo(string imya) { object o; return SilaD().TryGetValue("okolo", out o) && o is IEnumerable && ((IEnumerable)o).OfType<object>().Any(x => x.ToString() == imya); }
        public static string SilaT(string imya) { int n = Sila(imya); return n == 0 ? "" : " · сила " + (Okolo(imya) ? "около " : "") + n; }
        public static string SilaKorotko { get { var d = SilaD(); return "Сила: у лучшей модели мира " + Js.Str(d, "luchshaya") + ". Оценка " + Js.Str(d, "istochnik") + "."; } }
        public static string SilaChto { get { var d = SilaD(); return "Сила - независимая оценка " + Js.Str(d, "istochnik") + " на " + Js.Str(d, "data") + ". Сильнейшая модель мира, " + Js.Str(d, "luchshaya_imya") + ", набрала " + Js.Str(d, "luchshaya") + "."; } }
        static List<Rou> Razobrat(string t)
        {
            var d = Js.Iz(t.TrimStart('\uFEFF')); Obnovleno = Js.Str(d, "obnovleno"); object si; if (d.TryGetValue("sila", out si) && si is Dictionary<string, object>) sila = (Dictionary<string, object>)si;
            // Файл приходит из интернета, а в адрес уйдёт ключ человека: пускаем только https и свой компьютер.
            return ((IEnumerable)d["routery"]).OfType<Dictionary<string, object>>().Select(x => new Rou(x)).Where(x => Regex.IsMatch(x.Id, "^[a-z0-9-]{2,40}$") && (x.Lokalnyj ? OpenAi.Svoj(x.Url) : x.Url.StartsWith("https://"))).ToList();
        }
        public static List<Rou> Vse()
        {
            List<Rou> l; using (var s = typeof(Katalog).Assembly.GetManifestResourceStream("katalog.json")) using (var r = new StreamReader(s, Encoding.UTF8)) l = Razobrat(r.ReadToEnd()); string svoj = Obnovleno; var svojaSila = sila;
            // Скачанный список берём, только если он новее встроенного: после обновления программы старый файл не должен его перекрыть.
            try { if (File.Exists(Kesh)) { var k = Razobrat(File.ReadAllText(Kesh, Encoding.UTF8)); if (k.Count > 10 && Data(Obnovleno) > Data(svoj)) return k; } } catch (Exception) { }
            Obnovleno = svoj; sila = svojaSila; return l;
        }
        static DateTime Data(string s) { DateTime d; return DateTime.TryParseExact(s, "dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d : DateTime.MinValue;
        }
        // Новые роутеры приходят без новой версии программы.
        public static void Obnovit()
        {
            if (Brend.Git == "") return; using (var w = new WebClient { Encoding = Encoding.UTF8 })
            { string t = w.DownloadString(Brend.Git.Replace("https://github.com/", "https://raw.githubusercontent.com/").TrimEnd('/') + "/main/katalog/katalog.json"); if (Razobrat(t).Count > 10) File.WriteAllText(Kesh, t, new UTF8Encoding(false)); }
        }
        static readonly System.Web.Script.Serialization.JavaScriptSerializer S = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static List<Podkl> Moi() { try { return File.Exists(Fajl) ? S.Deserialize<List<Podkl>>(File.ReadAllText(Fajl, Encoding.UTF8)) ?? new List<Podkl>() : new List<Podkl>(); } catch (Exception) { return new List<Podkl>(); } }
        static void Pisat(List<Podkl> l) { string n = Fajl + ".nov"; File.WriteAllText(n, S.Serialize(l), new UTF8Encoding(false)); if (File.Exists(Fajl)) File.Replace(n, Fajl, null); else File.Move(n, Fajl); }
        public static void Sohranit(Podkl p) { var l = Moi(); l.RemoveAll(x => x.Id == p.Id); l.Add(p); Pisat(l); }
        public static void Ubrat(string id) { var l = Moi(); l.RemoveAll(x => x.Id == id); Pisat(l); }
        // Роутеры, которые отвечают без ключа: их модели видны сразу, подключать не надо. Берём только те, что сейчас есть в живом списке роутера. Вопрос человека при этом никуда не уходит.
        public static List<Podkl> Gotovye()
        {
            var moi = Moi(); var l = Vse().Where(r => r.Gotovye.Count > 0 && moi.All(p => p.Id != r.Id)).ToList(); var o = new Podkl[l.Count];
            var ts = l.Select((r, i) => new Thread(() => { try { var zh = OpenAi.Modeli(r.Url, "", 12000).Select(m => m.Id).ToList(); var m1 = r.Gotovye.Where(m => zh.Contains(m.Id)).ToList(); if (m1.Count > 0) o[i] = new Podkl { Id = r.Id, Imya = r.Imya, Url = r.Url, Api = r.Api, Gotov = true, Modeli = m1 }; } catch (Exception ex) { Core.Zhurnal("ИИ: без ключа недоступен " + r.Imya + ": " + ex.Message.Replace("\r\n", " ")); } }) { IsBackground = true }).ToList();
            ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join(15000)); return o.Where(p => p != null).ToList();
        }
        static string Flag { get { return Path.Combine(Core.Home, "ii-bez-klyucha.txt"); } }
        // Вопрос уходит чужому сервису - предупреждаем один раз про каждый.
        public static bool Mozhno(Form w, Podkl p)
        {
            try { if (File.Exists(Flag) && File.ReadAllLines(Flag, Encoding.UTF8).Contains(p.Id)) return true; } catch (IOException) { }
            var r = Vse().FirstOrDefault(x => x.Id == p.Id); if (MessageBox.Show(w, "Эта модель отвечает через «" + p.Imya + "», это не наш сервис.\r\n\r\n" + (r == null ? "" : r.Kto + " " + r.Besplatno + "\r\n\r\n") + "Вопрос, прошлые реплики чата и картинки уйдут туда напрямую. Телефоны, почту и пароли в тексте программа скроет, на картинках не может. Имена людей и фирм уберите сами.\r\n\r\nОтправить?", w.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            try { File.AppendAllText(Flag, p.Id + "\r\n", new UTF8Encoding(false)); } catch (IOException) { } catch (UnauthorizedAccessException) { } return true;
        }
        // Ключ шифрует Windows: прочитает только этот пользователь на этом компьютере.
        public static string Zakryt(string k) { return k == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(k), null, DataProtectionScope.CurrentUser)); }
        public static string Klyuch(Podkl p) { try { return p.Zakryto == "" ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(p.Zakryto), null, DataProtectionScope.CurrentUser)); } catch (CryptographicException) { return ""; } }
    }

    // Общий протокол почти всех роутеров: GET /models и POST /chat/completions.
    static class OpenAi
    {
        public static bool Svoj(string u) { Uri x; return Uri.TryCreate(u, UriKind.Absolute, out x) && (x.Scheme == "http" || x.Scheme == "https") && (x.IsLoopback || Regex.IsMatch(x.Host, @"^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)")); }
        static HttpWebRequest Zapros(string u, string klyuch, int ms)
        {
            var rq = (HttpWebRequest)WebRequest.Create(u); rq.Timeout = rq.ReadWriteTimeout = ms; rq.UserAgent = "ii-agent/" + Versiya.Nomer; rq.Accept = "application/json, text/event-stream"; rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; rq.AllowAutoRedirect = false; // ключ не должен уйти на чужой адрес
            if (klyuch != "") { rq.Headers["Authorization"] = "Bearer " + klyuch; if (u.Contains("anthropic.com")) { rq.Headers["x-api-key"] = klyuch; rq.Headers["anthropic-version"] = "2023-06-01"; } }
            return rq;
        }
        static Exception Oshibka(WebException ex, string klyuch)
        {
            var o = ex.Response as HttpWebResponse; if (o == null) return new Exception(ex.Status == WebExceptionStatus.Timeout ? "Роутер не ответил вовремя." : "Нет связи с роутером: " + ex.Message);
            string t = ""; try { using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8)) t = r.ReadToEnd(); } catch (Exception) { }
            string s = t; try { var d = Js.Iz(t); object e; if (d.TryGetValue("error", out e)) s = e is Dictionary<string, object> ? Js.Str((Dictionary<string, object>)e, "message") : Convert.ToString(e); } catch (Exception) { }
            if (klyuch != "") s = s.Replace(klyuch, "***"); if (s.TrimStart().StartsWith("<")) s = ""; int k = (int)o.StatusCode;
            string p = k == 401 ? "Ключ не подошёл." : k == 402 ? "На счету этого роутера нет денег." : k == 403 || k == 451 ? "Роутер отказал: ключ без прав, или он не работает в вашей стране." : k == 429 ? "Лимит этого роутера исчерпан. Подождите или выберите другую модель." : k == 404 ? "Такой модели или адреса нет." : "Роутер ответил ошибкой " + k + ".";
            return new Exception(p + (s.Trim() == "" ? "" : "\r\nОтвет роутера: " + (s.Length > 300 ? s.Substring(0, 300) : s).Trim()));
        }
        static int Chislo(Dictionary<string, object> d, params string[] k) { foreach (var x in k) { double n; if (double.TryParse(Js.Str(d, x), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.CurrentCulture, out n) && n >= 1000 && n < 1e8) return (int)n; } return 0; }
        public static List<ModelR> Modeli(string url, string klyuch, int ms = 40000)
        {
            string t; try { using (var rs = Zapros(url.TrimEnd('/') + "/models" + (url.Contains("anthropic.com") ? "?limit=100" : ""), klyuch, ms).GetResponse()) using (var r = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) t = r.ReadToEnd().Trim(); }
            catch (WebException ex) { throw Oshibka(ex, klyuch); }
            catch (IOException) { throw new Exception("Список моделей оборвался по дороге. Из России такое бывает с зарубежными роутерами."); }
            Dictionary<string, object> d; try { d = Js.Iz(t.StartsWith("[") ? "{\"data\":" + t + "}" : t); } catch (Exception) { throw new Exception("По этому адресу не роутер: вместо списка моделей пришла страница."); }
            object l; if (!d.TryGetValue("data", out l) || !(l is IEnumerable)) if (!d.TryGetValue("models", out l) || !(l is IEnumerable)) throw new Exception("Роутер не прислал список моделей."); var o = new List<ModelR>();
            foreach (var x in ((IEnumerable)l).OfType<Dictionary<string, object>>())
            {
                string id = Js.Str(x, "id"); if (id == "") id = Js.Str(x, "name"); if (id == "" || id.Length > 200 || o.Any(m => m.Id == id)) continue; object a; var ar = x.TryGetValue("architecture", out a) ? a as Dictionary<string, object> : null;
                string vid = ar == null ? "" : string.Join(",", Js.Spisok(ar, "input_modalities")), vyh = ar == null ? "" : string.Join(",", Js.Spisok(ar, "output_modalities")); vid += "," + string.Join(",", Js.Spisok(x, "input_modalities"));
                if (vyh != "" && !vyh.Contains("text")) continue; if (Regex.IsMatch(id, @"embed|\btts\b|-tts|whisper|guard|rerank|moderation|diffusion|flux|bge-|gte-|imagen|veo-|sora|dall-e|gpt-image|recraft|kling|seedance|transcribe|realtime|speech|voice|lyria", RegexOptions.IgnoreCase)) continue;
                string im = Js.Str(x, "display_name"); if (im == "") im = Js.Str(x, "name"); if (im == "" || im.StartsWith("models/")) im = id.StartsWith("models/") ? id.Substring(7) : id;
                o.Add(new ModelR { Id = id, Imya = Regex.Replace(im, @"\s+", " ").Trim(), Okno = Chislo(x, "context_length", "context_window", "max_context_length", "max_model_len", "max_input_tokens"), Kartinki = vid.Contains("image") });
            }
            if (o.Count == 0) throw new Exception("Роутер ответил, но моделей для разговора в списке нет."); return o;
        }
        // OVH без ключа принимает до 1000 знаков и отдаёт до 500 единиц вместе с размышлениями: выключаем их, просим короткий ответ, разговор не посылаем (24.12.2026).
        public const string Korotkij = "Без ключа этот роутер понимает только короткий вопрос, до 700 знаков, без файлов, картинок и базы. Сократите вопрос или выберите другую модель.";
        public static bool Korotko(Podkl p) { Uri x; return p.Zakryto == "" && Uri.TryCreate(p.Url, UriKind.Absolute, out x) && x.Host.EndsWith(".ovh.net"); }
        // Ответ по кускам. Мысли модели не показываем, только считаем.
        public static Dictionary<string, object> Chat(Podkl p, ModelR m, List<object> soobsh, int maks, Action<Dictionary<string, object>> sob, Router.Upravlenie u, bool bezMyslej = false)
        {
            string kl = Katalog.Klyuch(p); var z = new Dictionary<string, object> { { "model", m.Id }, { "messages", soobsh }, { "stream", true }, { "max_tokens", maks } }; if (Regex.IsMatch(p.Url, "api\\.openai\\.com")) { z.Remove("max_tokens"); z["max_completion_tokens"] = maks; } if (Korotko(p)) { z["max_tokens"] = 500; z["reasoning_effort"] = "none"; } else if (bezMyslej && p.Url.Contains("api.deepseek.com")) z["thinking"] = new Dictionary<string, object> { { "type", "disabled" } };
            var telo = Encoding.UTF8.GetBytes(Js.V(z)); var sb = new StringBuilder(); int mysli = 0, vh = 0, vy = 0; string konec = "";
            try
            {
                var rq = Zapros(p.Url.TrimEnd('/') + "/chat/completions", kl, 150000); if (u != null) { u.Rq = rq; u.Kto = new Uri(p.Url).Host; } rq.Method = "POST"; rq.ContentType = "application/json"; using (var s = rq.GetRequestStream()) s.Write(telo, 0, telo.Length);
                using (var rs = rq.GetResponse()) using (var r = new StreamReader(rs.GetResponseStream(), Encoding.UTF8))
                {
                    if ((rs.ContentType ?? "").Contains("json")) { var d = Js.Iz(r.ReadToEnd()); Schet(d, ref vh, ref vy); var c = Pervyj(d); if (c != null) { object ms; if (c.TryGetValue("message", out ms) && ms is Dictionary<string, object>) sb.Append(Js.Str((Dictionary<string, object>)ms, "content")); konec = Js.Str(c, "finish_reason"); } if (sob != null && sb.Length > 0) sob(new Dictionary<string, object> { { "k", sb.ToString() } }); }
                    else
                    {
                        string l; while ((l = r.ReadLine()) != null)
                        {
                            if (u != null && u.Ostanovlen) throw new Exception("Остановлено."); if (!l.StartsWith("data:")) continue; l = l.Substring(5).Trim(); if (l == "[DONE]") break; if (l == "") continue; Dictionary<string, object> d; try { d = Js.Iz(l); } catch (Exception) { continue; }
                            object er; if (d.TryGetValue("error", out er) && er != null) throw new Exception("Роутер прервал ответ: " + (er is Dictionary<string, object> ? Js.Str((Dictionary<string, object>)er, "message") : Convert.ToString(er)));
                            Schet(d, ref vh, ref vy); var c = Pervyj(d); object de; if (c == null) continue; if (Js.Str(c, "finish_reason") != "") konec = Js.Str(c, "finish_reason"); if (!c.TryGetValue("delta", out de) || !(de is Dictionary<string, object>)) continue; var dd = (Dictionary<string, object>)de;
                            string k = Js.Str(dd, "content"), my = Js.Str(dd, "reasoning_content") + Js.Str(dd, "reasoning"); if (my != "" && k == "") { int b = mysli; mysli += my.Length; if (sob != null && b / 400 != mysli / 400) sob(new Dictionary<string, object> { { "dumaet", mysli } }); }
                            if (k == "") continue; sb.Append(k); if (u != null && sob != null) u.Tekst.Append(k); if (sob != null) sob(new Dictionary<string, object> { { "k", k } });
                        }
                    }
                }
            }
            catch (WebException ex) { if (u != null && u.Ostanovlen) throw new Exception("Остановлено."); throw Oshibka(ex, kl); }
            catch (IOException ex) { if (u != null && u.Ostanovlen) throw new Exception("Остановлено."); throw new Exception("Связь с роутером оборвалась: " + ex.Message); }
            string t = Regex.Replace(sb.ToString(), @"(?s)^\s*<think>.*?</think>", "").Trim(); if (t == "" && konec == "length" && bezMyslej && maks < 20000) return Chat(p, m, soobsh, 20000, sob, u, true); if (t == "") throw new Exception(konec == "length" ? "Модель потратила весь ответ на размышления. Выберите другую модель." : "Модель прислала пустой ответ.");
            if (konec == "length") t += "\n\n[Ответ обрезан: " + (Korotko(p) ? "без ключа этот роутер отвечает коротко" : "модель дошла до предела длины") + "]";
            if (vh == 0) vh = telo.Length / 6; if (vy == 0) vy = (sb.Length + mysli) / 3;
            return new Dictionary<string, object> { { "otvet", t }, { "modeli", new List<object> { m.Imya } }, { "stat", new Dictionary<string, object> { { "model", m.Imya + " · " + p.Imya }, { "usilie", "" }, { "vhod", vh }, { "vyhod", vy }, { "rub", 0 }, { "zanyato", vh + vy }, { "kontekst", m.Okno > 0 ? m.Okno : 32000 } } } };
        }
        static Dictionary<string, object> Pervyj(Dictionary<string, object> d) { object c; return d.TryGetValue("choices", out c) && c is IEnumerable ? ((IEnumerable)c).OfType<Dictionary<string, object>>().FirstOrDefault() : null; }
        static void Schet(Dictionary<string, object> d, ref int vh, ref int vy) { object x; int n; if (d.TryGetValue("usage", out x) && x is Dictionary<string, object>) { var s = (Dictionary<string, object>)x; if (int.TryParse(Js.Str(s, "prompt_tokens"), out n)) vh = n; if (int.TryParse(Js.Str(s, "completion_tokens"), out n)) vy = n; } }
        public static Dictionary<string, object> Soob(string rol, string t, List<string> kart = null)
        {
            object c = t; if (kart != null && kart.Count > 0) { var l = new List<object> { new Dictionary<string, object> { { "type", "text" }, { "text", t } } }; foreach (var k in kart) l.Add(new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", k } } } }); c = l; }
            return new Dictionary<string, object> { { "role", rol }, { "content", c } };
        }
    }

    class RouteryOkno : Form
    {
        readonly ListView sp = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Left = 16, Top = 84, Width = 868, Height = 330, ShowGroups = true, BorderStyle = BorderStyle.FixedSingle };
        readonly Label kto = new Label { Left = 16, Top = 424, Width = 868, Height = 62 }, st = new Label { Left = 16, Top = 562, Width = 868, Height = 40, ForeColor = Color.FromArgb(110, 60, 170) };
        readonly LinkLabel ls = Ssy(16, "Сайт"), lg = Ssy(76, "Исходный код на GitHub"); readonly Button bk = Kn(16, 190, "Где взять ключ"), bp = Kn(216, 190, "Подключить..."), bo = Kn(416, 190, "Отключить"), bn = Kn(616, 160, "Обновить список"), bz = Kn(784, 100, "Закрыть"); readonly TextBox po = new TextBox { Left = 644, Top = 52, Width = 240 };
        readonly CheckBox tb = new CheckBox { Left = 480, Top = 54, Width = 158, Height = 22, Text = "Только бесплатные" }; List<Rou> vse; public bool Izmeneno;
        static LinkLabel Ssy(int x, string t) { return new LinkLabel { Left = x, Top = 490, AutoSize = true, Text = t }; }
        static Button Kn(int x, int w, string t) { return new Button { Left = x, Top = 520, Width = w, Height = 34, Text = t }; }
        [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
        public static void Podskazka(TextBox t, string s) { SendMessage(t.Handle, 0x1501, (IntPtr)1, s); }
        public RouteryOkno()
        {
            Text = "Роутеры ИИ: кто есть кто"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(900, 610); Font = new Font("Segoe UI", 9.5f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None;
            Controls.Add(new Label { Left = 16, Top = 10, Width = 868, Height = 38, Text = "Роутер - адрес, где по одному ключу отвечают модели ИИ. Зелёные работают сразу, их модели уже в списке окна ИИ. Остальным нужен ваш ключ: выберите строку, нажмите «Где взять ключ», потом «Подключить»." });
            Controls.Add(new Label { Left = 16, Top = 56, Width = 456, Height = 20, ForeColor = Color.DimGray, Text = "«Адрес из России» проверен из Москвы, у вас может быть иначе." });
            foreach (var x in new[] { new { t = "Роутер", w = 176 }, new { t = "Кто это", w = 250 }, new { t = "Бесплатно", w = 206 }, new { t = "Адрес из России", w = 112 }, new { t = "У вас", w = 100 } }) sp.Columns.Add(x.t, x.w);
            Controls.AddRange(new Control[] { sp, kto, ls, lg, bk, bp, bo, bn, bz, st, po, tb }); sp.ShowItemToolTips = true; tb.CheckedChanged += (s, e) => Pokazat(null); bz.DialogResult = DialogResult.Cancel; CancelButton = bz; SendMessage(po.Handle, 0x1501, (IntPtr)1, "Поиск"); po.TextChanged += (s, e) => Pokazat(null);
            sp.SelectedIndexChanged += (s, e) => Vybran(); sp.DoubleClick += (s, e) => { if (bp.Enabled) Podklyuchit(); };
            ls.LinkClicked += (s, e) => Ssylka.Otkryt(V().Sajt); lg.LinkClicked += (s, e) => Ssylka.Otkryt(V().Git); bk.Click += (s, e) => Ssylka.Otkryt(V().Klyuch != "" ? V().Klyuch : V().Sajt); bp.Click += (s, e) => Podklyuchit();
            bo.Click += (s, e) => { var r = V(); if (r == null) return; Katalog.Ubrat(r.Id); Izmeneno = true; Garness(); Pokazat(r.Id); st.Text = r.Imya + " отключён, ключ с этого компьютера удалён."; };
            bn.Click += (s, e) => { bn.Enabled = false; st.Text = "Скачиваю список..."; new Thread(() => { string o = null; try { Katalog.Obnovit(); } catch (Exception ex) { o = ex.Message; } Pok(() => { bn.Enabled = true; vse = Katalog.Vse(); Pokazat("ovh"); st.Text = o == null ? "Список обновлён: " + Katalog.Obnovleno + ", роутеров " + vse.Count + "." : "Не вышло: " + o; }); }) { IsBackground = true }.Start(); };
            vse = Katalog.Vse(); Pokazat("ovh"); st.Text = "Роутеров в списке: " + vse.Count + ". Проверено " + Katalog.Obnovleno + ".";
        }
        void Pok(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        Rou V() { return sp.SelectedItems.Count == 0 ? null : sp.SelectedItems[0].Tag as Rou; }
        // «Только бесплатные»: есть модели без денег. Для многих всё равно нужен свой ключ.
        static bool Besplatnyj(Rou r) { return Regex.IsMatch(r.Besplatno, "бесплатн|без ключа|без карты|пробный|\\bfree\\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(r.Besplatno, "только в самом|Программа бесплатна", RegexOptions.IgnoreCase); }
        void Pokazat(string id)
        {
            string q = po.Text.Trim(); var moi = Katalog.Moi(); sp.BeginUpdate(); sp.Items.Clear(); sp.Groups.Clear(); var gr = new Dictionary<string, ListViewGroup>();
            var nash = new ListViewGroup("Наш роутер, уже подключён"); sp.Groups.Add(nash); int n = 0; if (q == "") foreach (var a in Brend.Routery) { var i = new ListViewItem(new[] { Brend.Imya + " " + (++n), "Наш, открытый код. Модели DeepSeek", "Да, лимит на день общий", "открывается", "подключён" }, nash) { ToolTipText = new Uri(a).Host, ForeColor = Color.FromArgb(0, 128, 60) }; sp.Items.Add(i); }
            foreach (var r in vse)
            {
                if (tb.Checked && !Besplatnyj(r)) continue; if (q != "" && (r.Imya + " " + r.Kto + " " + r.Chto + " " + r.Besplatno).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0) continue; ListViewGroup g; if (!gr.TryGetValue(r.Gruppa, out g)) { g = gr[r.Gruppa] = new ListViewGroup(r.Gruppa); sp.Groups.Add(g); }
                var p = moi.FirstOrDefault(x => x.Id == r.Id); var i = new ListViewItem(new[] { r.Imya, r.Kto, r.Besplatno, r.Lokalnyj ? "не нужен" : r.Rf, p != null ? "моделей: " + p.Modeli.Count : r.Gotovye.Count > 0 ? "без ключа: " + r.Gotovye.Count : r.Lokalnyj ? "" : "нужен ключ" }, g) { Tag = r }; if (p != null || r.Gotovye.Count > 0) i.ForeColor = Color.FromArgb(0, 128, 60); i.ToolTipText = r.Kto + "\r\n" + r.Chto + "\r\n" + r.Besplatno; sp.Items.Add(i); if (r.Id == id) { i.Selected = true; i.EnsureVisible(); }
            }
            sp.EndUpdate(); Vybran();
        }
        void Vybran()
        {
            var r = V(); var p = r == null ? null : Katalog.Moi().FirstOrDefault(x => x.Id == r.Id); bk.Enabled = r != null && (r.Klyuch != "" || r.Sajt != ""); bk.Text = r != null && r.Lokalnyj ? "Скачать программу" : "Где взять ключ"; bp.Enabled = r != null; bp.Text = p == null ? "Подключить..." : "Изменить..."; bo.Enabled = p != null; ls.Visible = r != null && r.Sajt != ""; lg.Visible = r != null && r.Git != "";
            kto.Text = r == null ? "Выберите роутер в списке." : r.Imya + ". " + r.Kto + " " + r.Chto + "\r\n" + r.Besplatno + (r.Rf == "открывается" ? "" : " Адрес из России " + r.Rf + ".") + (p == null ? "" : "\r\nПодключены: " + string.Join(", ", p.Modeli.Select(m => m.Imya)));
        }
        void Podklyuchit() { var r = V(); if (r == null) return; using (var f = new PodklOkno(r)) if (f.ShowDialog(this) == DialogResult.OK) { Katalog.Sohranit(f.Itog); Izmeneno = true; string g = Garness(); Pokazat(r.Id); st.Text = r.Imya + " подключён, моделей " + f.Itog.Modeli.Count + ". Они есть в окне ИИ в списке моделей." + g; } }
        string Garness() { if (!Harness.Podklyuchen) return ""; try { Harness.Nastroit(t => { }, false); return " В Harness появятся после его перезапуска."; } catch (Exception ex) { return " В Harness записать не вышло: " + ex.Message; } }
    }

    // Ключ -> живой список моделей -> проба одной моделью. Не ответила - не сохраняем: мёртвых пунктов в списке не будет.
    class PodklOkno : Form
    {
        public Podkl Itog; readonly Rou r; readonly TextBox u = new TextBox { Left = 120, Top = 58, Width = 424 }, k = new TextBox { Left = 120, Top = 90, Width = 330, UseSystemPasswordChar = true }, q = new TextBox { Left = 16, Top = 134, Width = 528 };
        readonly CheckedListBox l = new CheckedListBox { Left = 16, Top = 164, Width = 528, Height = 196, CheckOnClick = true, IntegralHeight = false }; readonly Label st = new Label { Left = 16, Top = 368, Width = 528, Height = 58, ForeColor = Color.FromArgb(110, 60, 170) }; readonly Button b1 = new Button { Left = 458, Top = 88, Width = 86, Height = 28, Text = "Проверить" }, ok = new Button { Left = 312, Top = 432, Width = 136, Height = 32, Text = "Подключить", Enabled = false };
        List<ModelR> vse = new List<ModelR>(); readonly HashSet<string> vyb = new HashSet<string>(); bool risuem;
        public PodklOkno(Rou r)
        {
            this.r = r; Text = "Подключить: " + r.Imya; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(560, 474); Font = new Font("Segoe UI", 9.5f); BackColor = Color.White; AutoScaleMode = AutoScaleMode.None;
            Controls.Add(new Label { Left = 16, Top = 10, Width = 528, Height = 42, Text = r.Lokalnyj ? "Запустите " + r.Imya + " на этом компьютере и нажмите «Проверить». Ключ нужен, только если вы его задавали." : r.BezKlyucha ? "Можно без ключа: сразу нажмите «Проверить». Со своим ключом лимит больше." : "Ключ останется на этом компьютере, Windows его зашифрует. Для Harness он пишется ещё и в файл .dsh\\.env без шифра. Вопросы идут роутеру напрямую." });
            Controls.Add(new Label { Left = 16, Top = 61, Width = 100, Text = "Адрес" }); Controls.Add(new Label { Left = 16, Top = 93, Width = 100, Text = "Ключ" }); u.Text = r.Url; u.ReadOnly = !r.Lokalnyj; var no = new Button { Left = 458, Top = 432, Width = 86, Height = 32, Text = "Отмена", DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { u, k, b1, q, l, st, ok, no }); CancelButton = no; q.Enabled = l.Enabled = false; RouteryOkno.Podskazka(q, "Поиск модели по имени"); var st0 = Katalog.Moi().FirstOrDefault(x => x.Id == r.Id); if (st0 != null) { u.Text = st0.Url; k.Text = Katalog.Klyuch(st0); foreach (var m in st0.Modeli) vyb.Add(m.Id); }
            b1.Click += (s, e) => Spisok(); q.TextChanged += (s, e) => Risovat(); l.ItemCheck += (s, e) => { if (risuem) return; var m = (string)l.Items[e.Index]; var x = vse.First(y => Nadpis(y) == m); if (e.NewValue == CheckState.Checked) vyb.Add(x.Id); else vyb.Remove(x.Id); Skolko(); }; ok.Click += (s, e) => Proba();
            ActiveControl = k; st.Text = "Шаг 1: «Проверить». Шаг 2: отметьте модели. Шаг 3: «Подключить». В штурме и оркестраторе вопрос уйдёт и этому роутеру.";
        }
        void Pok(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
        static string Nadpis(ModelR m) { return m.Id + (m.Okno > 0 ? "   контекст " + IiOkno.Tys(m.Okno) : "") + (m.Kartinki ? "   видит картинки" : ""); }
        void Skolko() { ok.Enabled = vyb.Count > 0; st.Text = vyb.Count == 0 ? "Моделей в списке: " + vse.Count + ". Отметьте те, что нужны. Можно искать по имени." : "Отмечено моделей: " + vyb.Count + " из " + vse.Count + ". Первой отмеченной зададим пробный вопрос."; }
        void Risovat() { risuem = true; l.BeginUpdate(); l.Items.Clear(); foreach (var m in vse.Where(x => q.Text.Trim() == "" || x.Id.IndexOf(q.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).OrderByDescending(x => vyb.Contains(x.Id)).ThenByDescending(x => Regex.IsMatch(x.Id, "free", RegexOptions.IgnoreCase))) l.Items.Add(Nadpis(m), vyb.Contains(m.Id)); l.EndUpdate(); risuem = false; }
        void Spisok()
        {
            string a = u.Text.Trim(), kl = k.Text.Trim(); if (r.Lokalnyj && !OpenAi.Svoj(a) && !a.StartsWith("https://")) { st.Text = "Адрес не вашей сети должен начинаться с https://: иначе ключ и вопросы увидят по дороге."; return; } if (!r.BezKlyucha && kl == "") { st.Text = "Вставьте ключ. Его выдаёт сам сервис: кнопка «Где взять ключ»."; return; }
            b1.Enabled = ok.Enabled = false; st.Text = "Читаю список моделей..."; new Thread(() =>
            {
                List<ModelR> x = null; string o = null; try { x = OpenAi.Modeli(a, kl); if (kl == "" && r.BkModeli != "") x = x.Where(m => Regex.IsMatch(m.Id, r.BkModeli)).ToList(); if (x.Count == 0) throw new Exception("Без ключа сейчас нет доступных моделей."); } catch (Exception ex) { o = ex.Message; }
                Pok(() => { b1.Enabled = true; if (o != null) { st.Text = o; return; } vse = x; vyb.RemoveWhere(i => vse.All(m => m.Id != i)); if (vyb.Count == 0) foreach (var m in (vse.Count <= 5 ? vse : vse.Where(m => Regex.IsMatch(m.Id, "free", RegexOptions.IgnoreCase)).Take(5))) vyb.Add(m.Id); q.Enabled = l.Enabled = true; Risovat(); Skolko(); });
            }) { IsBackground = true }.Start();
        }
        void Proba()
        {
            var m = vse.Where(x => vyb.Contains(x.Id)).Take(60).ToList(); var p = new Podkl { Id = r.Id, Imya = r.Imya, Url = u.Text.Trim(), Api = r.Api, Zakryto = Katalog.Zakryt(k.Text.Trim()), Modeli = m }; ok.Enabled = b1.Enabled = false; st.Text = "Задаю пробный вопрос модели " + m[0].Id + "...";
            new Thread(() => { string o = null, ot = ""; try { ot = Js.Str(OpenAi.Chat(p, m[0], new List<object> { OpenAi.Soob("user", "Ответь одним словом: столица России?") }, 2000, null, null), "otvet"); } catch (Exception ex) { o = ex.Message; } Pok(() => { ok.Enabled = b1.Enabled = true; if (o != null) { st.Text = "Не подключено. " + o; return; } Itog = p; DialogResult = DialogResult.OK; }); }) { IsBackground = true }.Start();
        }
    }
}
