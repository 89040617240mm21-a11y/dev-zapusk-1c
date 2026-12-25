// Чтение базы для ИИ (40748, Михаил, 23.12.2026). ИИ к базе не подключён: он пишет только текст запроса, читает эта программа.
// Два пути: COM (база на этом компьютере или в сети) и OData (в том числе 1С:Фреш). Записи в базу здесь нет: только Запрос и GET.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;

namespace DevZapusk
{
    static class Js
    {
        static JavaScriptSerializer S() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 50 }; }
        public static string V(object o) { return S().Serialize(o); }
        public static Dictionary<string, object> Iz(string t) { return S().Deserialize<Dictionary<string, object>>(t) ?? new Dictionary<string, object>(); }
        public static string Str(IDictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o != null ? Convert.ToString(o) : ""; }
        public static List<string> Spisok(IDictionary<string, object> d, string k)
        {
            object o; if (!d.TryGetValue(k, out o) || !(o is IEnumerable) || o is string) return new List<string>();
            return ((IEnumerable)o).Cast<object>().Select(Convert.ToString).ToList();
        }
    }

    class Tablica
    {
        public List<string> Kolonki = new List<string>();
        public List<List<string>> Stroki = new List<List<string>>();
        public bool Obrezana; public string Itogi = "";
        public string Tekst(int predel)
        {
            var sb = new StringBuilder(string.Join("\t", Kolonki)).Append('\n');
            foreach (var s in Stroki) { if (sb.Length > predel) { sb.Append("...строк показано не всё\n"); break; } sb.Append(string.Join("\t", s)).Append('\n'); }
            if (Obrezana) sb.Append("Показаны первые " + Stroki.Count + " строк, в базе их больше.\n");
            return sb.ToString();
        }
    }

    // Откуда читаем: имена объектов, описание полей, выполнение запроса.
    interface IIstochnik : IDisposable
    {
        string Yazyk { get; }
        List<string> Imena();
        string Polya(List<string> obekty);
        Tablica Zapros(string tekst);
    }

    // ---------- COM: отдельный процесс этой же программы ----------
    class IstochnikCom : IIstochnik
    {
        public const int Predel = 200;
        readonly Process p; readonly StreamWriter w; readonly StreamReader r; List<string> imena;
        public string Konfiguraciya = "";
        public string Yazyk { get { return "1c"; } }
        IstochnikCom(Process p, StreamWriter w, StreamReader r, string konf) { this.p = p; this.w = w; this.r = r; Konfiguraciya = konf; }

        // Пробует войти по очереди несколькими строками подключения в ОДНОМ дочернем процессе.
        // proba(i) зовётся перед каждой попыткой - для показа прогресса. При успехе возвращает источник.
        // Все пары неверны - null, osh = последняя ошибка. Ошибка не про пароль (лицензия, нет comcntr, база занята) - stop = true, перебор прекращён.
        public static IstochnikCom Vojti(string prog, IList<string> stroki, Action<int> proba, out string osh, out bool stop)
        {
            osh = ""; stop = false;
            var psi = new ProcessStartInfo(typeof(IstochnikCom).Assembly.Location, "--com-sluga " + prog) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
            var p = Process.Start(psi);
            var w = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true }; var r = new StreamReader(p.StandardOutput.BaseStream, Encoding.UTF8);
            try
            {
                for (int i = 0; i < stroki.Count; i++)
                {
                    if (proba != null) proba(i);
                    w.WriteLine(Js.V(new Dictionary<string, object> { { "d", "vhod" }, { "str", stroki[i] } }));
                    var t = r.ReadLineAsync();
                    if (!t.Wait(300 * 1000)) { osh = "База не открылась за 5 минут. Частая причина: на этом компьютере нет лицензии 1С, и 1С долго её ищет."; stop = true; break; }
                    string o = t.Result; if (o == null) { osh = "1С закрыла подключение по COM. Откройте окно ИИ заново."; stop = true; break; }
                    var x = Js.Iz(o); string e = Js.Str(x, "oshibka");
                    if (e == "") return new IstochnikCom(p, w, r, Js.Str(x, "konf"));
                    osh = e; if (!ParolNevern(e)) { stop = true; break; }
                }
            }
            catch (Exception ex) { osh = ex.Message; stop = true; }
            try { w.Close(); } catch { } try { if (!p.WaitForExit(3000)) p.Kill(); } catch { } p.Dispose();
            return null;
        }
        // true только когда ошибка явно про учётные данные - тогда пробуем следующую пару. Прочее (лицензия, comcntr, занятость) - стоп.
        static bool ParolNevern(string e)
        {
            string l = e.ToLower();
            if (l.Contains("лиценз") || l.Contains("ключ защиты") || l.Contains("comcntr") || l.Contains("не зарегистрирован") || l.Contains("закрыла подключение") || l.Contains("не открылась за")) return false;
            return l.Contains("парол") || l.Contains("имя или") || l.Contains("пользовател") || l.Contains("идентификац") || l.Contains("аутентиф") || l.Contains("не определ") || l.Contains("неверн");
        }
        Dictionary<string, object> Komanda(int sek, params object[] kv)
        {
            var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            string o = null;
            try { w.WriteLine(Js.V(d)); var t = r.ReadLineAsync(); if (!t.Wait(sek * 1000)) { Dispose(); throw new Exception(kv[1].Equals("vhod") ? "База не открылась за " + sek / 60 + " минут. Частая причина: на этом компьютере нет лицензии 1С, и 1С долго её ищет. Без лицензии спросите базу по OData через ibsrv или поставьте расширение." : "База не ответила за " + sek + " секунд. Спросите за меньший период."); } o = t.Result; }
            catch (IOException) { }
            if (o == null) throw new Exception("1С закрыла подключение по COM. Откройте окно ИИ заново.");
            var x = Js.Iz(o); string osh = Js.Str(x, "oshibka"); if (osh != "") throw new Exception(osh);
            return x;
        }
        public List<string> Imena() { return imena ?? (imena = Js.Spisok(Komanda(120, "d", "imena"), "imena")); }
        public string Polya(List<string> ob) { return Js.Str(Komanda(60, "d", "polya", "obekty", ob), "polya"); }
        public Tablica Zapros(string t)
        {
            var x = Komanda(180, "d", "zapros", "tekst", t);
            var tb = new Tablica { Kolonki = Js.Spisok(x, "kolonki"), Obrezana = Js.Str(x, "obrezana") == "True" };
            foreach (var s in (IEnumerable)x["stroki"]) tb.Stroki.Add(((IEnumerable)s).Cast<object>().Select(Convert.ToString).ToList());
            return tb;
        }
        public void Dispose() { try { w.Close(); } catch { } try { if (!p.WaitForExit(3000)) p.Kill(); } catch { } p.Dispose(); }
    }

    // Дочерний процесс: строка подключения с паролем приходит через stdin, в журнал и командную строку не попадает.
    static class ComSluga
    {
        static dynamic c, md; static readonly Dictionary<string, string> tipy = new Dictionary<string, string>();
        static readonly string[][] Vidy = { new[] { "Catalogs", "Справочник" }, new[] { "Documents", "Документ" }, new[] { "AccumulationRegisters", "РегистрНакопления" }, new[] { "AccountingRegisters", "РегистрБухгалтерии" },
            new[] { "InformationRegisters", "РегистрСведений" }, new[] { "ChartsOfAccounts", "ПланСчетов" }, new[] { "ChartsOfCharacteristicTypes", "ПланВидовХарактеристик" } };
        // Не через dynamic: он прячет текст ошибки 1С.
        static object Vyz(object o, string m, params object[] a) { return o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, o, a); }
        static object Svo(object o, string m) { return o.GetType().InvokeMember(m, System.Reflection.BindingFlags.GetProperty, null, o, null); }
        public static int Rabotat(string prog)
        {
            var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)); var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            string l;
            while ((l = r.ReadLine()) != null)
            {
                object o;
                try { o = Sdelat(Js.Iz(l), prog); }
                catch (Exception ex) { o = new Dictionary<string, object> { { "oshibka", Ponyatno(ex, prog) } }; }
                w.WriteLine(Js.V(o));
            }
            return 0;
        }
        static string Ponyatno(Exception ex, string prog)
        {
            while (ex is System.Reflection.TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            if (Marshal.GetHRForException(ex) == unchecked((int)0x8007007E) || ex.Message.IndexOf("8007007e", StringComparison.OrdinalIgnoreCase) >= 0)
                return prog + " зарегистрирован, но его файла comcntr.dll на месте нет. Администратору: regsvr32 comcntr.dll из папки bin нужной платформы.";
            string t = ex.Message.Trim();
            if (t.Contains("Ключ защиты") || t.IndexOf("лиценз", StringComparison.OrdinalIgnoreCase) >= 0) t += "\r\n\r\nДля COM нужна лицензия 1С на этом компьютере. Без неё спросите базу по OData через ibsrv или поставьте расширение.";
            return t;
        }
        static object Sdelat(Dictionary<string, object> z, string prog)
        {
            switch (Js.Str(z, "d"))
            {
                case "vhod":
                    var tip = Type.GetTypeFromProgID(prog);
                    if (tip == null) throw new Exception(prog + " не зарегистрирован на этом компьютере. Его регистрирует администратор: regsvr32 comcntr.dll из папки bin платформы.");
                    dynamic k = Activator.CreateInstance(tip); c = k.Connect(Js.Str(z, "str")); md = c.Metadata;
                    return new Dictionary<string, object> { { "konf", (string)md.Name + " " + (string)md.Version } };
                case "imena":
                    var im = new List<string>();
                    foreach (var v in Vidy) { dynamic kol = Vid(v[0]); int n = kol.Count(); for (int i = 0; i < n; i++) im.Add(v[1] + "." + (string)kol.Get(i).Name); }
                    return new Dictionary<string, object> { { "imena", im } };
                case "polya": return new Dictionary<string, object> { { "polya", string.Join("\n\n", Js.Spisok(z, "obekty").Take(8).Select(Opisat)) } };
                case "zapros": return Vypolnit(Js.Str(z, "tekst"));
            }
            throw new Exception("Неизвестная команда");
        }
        static dynamic Vid(string n)
        {
            switch (n) { case "Catalogs": return md.Catalogs; case "Documents": return md.Documents; case "AccumulationRegisters": return md.AccumulationRegisters; case "AccountingRegisters": return md.AccountingRegisters;
                case "InformationRegisters": return md.InformationRegisters; case "ChartsOfAccounts": return md.ChartsOfAccounts; default: return md.ChartsOfCharacteristicTypes; }
        }
        static string Tip(dynamic rekv)
        {
            dynamic t = rekv.Type; string kl = Convert.ToString(Vyz((object)c, "String", (object)t));
            string g; if (tipy.TryGetValue(kl, out g)) return g;
            var l = new List<string>(); dynamic ts = t.Types(); int n = ts.Count();
            for (int i = 0; i < Math.Min(n, 4); i++)
            {
                dynamic x = ts.Get(i), m = null; try { m = md.FindByType(x); } catch { }
                if (m == null || m is DBNull) { l.Add(Convert.ToString(Vyz((object)c, "String", (object)x))); continue; }
                string f = (string)m.FullName();
                if (f.StartsWith("Перечисление.")) { dynamic zn = m.EnumValues; int k = Math.Min(zn.Count(), 15); var zs = new List<string>(); for (int j = 0; j < k; j++) zs.Add((string)zn.Get(j).Name); f += "{" + string.Join("|", zs) + "}"; }
                l.Add(f);
            }
            return tipy[kl] = string.Join(", ", l) + (n > 4 ? " и др." : "");
        }
        static void Stroki(StringBuilder sb, string zag, dynamic kol, string otstup)
        {
            int n = kol.Count(); if (n == 0) return; sb.Append(otstup + zag + ": ");
            var l = new List<string>(); for (int i = 0; i < n; i++) { dynamic r = kol.Get(i); l.Add((string)r.Name + " (" + Tip(r) + ")"); }
            sb.AppendLine(string.Join("; ", l));
        }
        static string Opisat(string polnoe)
        {
            dynamic o = md.FindByFullName(polnoe); if (o == null || o is DBNull) return polnoe + ": нет в базе";
            string v = polnoe.Split('.')[0]; var sb = new StringBuilder("ТАБЛИЦА " + polnoe + " «" + Convert.ToString(Vyz((object)c, "String", (object)o.Presentation())) + "»\n");
            if (v == "Документ") sb.AppendLine("Стандартные: Ссылка, Номер, Дата, Проведен, ПометкаУдаления");
            else if (v == "Справочник" || v.StartsWith("План")) sb.AppendLine("Стандартные: Ссылка, Код, Наименование, ПометкаУдаления" + (v == "Справочник" ? ", Родитель, ЭтоГруппа (только у иерархических)" : ""));
            if (v.StartsWith("Регистр"))
            {
                if (v == "РегистрНакопления") { string vr = Convert.ToString(Vyz((object)c, "String", (object)o.RegisterType)); sb.AppendLine("Вид: " + vr + ". Виртуальные таблицы: " + (vr.StartsWith("Остат") || vr.StartsWith("Bal") ? "Остатки, Обороты, ОстаткиИОбороты" : "только Обороты") + ". Стандартные: Период, Регистратор, Активность" + (vr.StartsWith("Остат") ? ", ВидДвижения" : "")); }
                else if (v == "РегистрБухгалтерии") sb.AppendLine("Виртуальные таблицы: Остатки, Обороты, ОстаткиИОбороты, ДвиженияССубконто. План счетов: " + (string)o.ChartOfAccounts.FullName() + ". Стандартные: Период, Регистратор, СчетДт, СчетКт");
                else sb.AppendLine("Периодичность: " + Convert.ToString(Vyz((object)c, "String", (object)o.InformationRegisterPeriodicity)) + ((Convert.ToString(Vyz((object)c, "String", (object)o.InformationRegisterPeriodicity))).StartsWith("Непериод") ? "" : ". Стандартное: Период. Виртуальные таблицы: СрезПоследних, СрезПервых"));
                Stroki(sb, "Измерения", o.Dimensions, ""); Stroki(sb, "Ресурсы", o.Resources, "");
            }
            Stroki(sb, "Реквизиты", o.Attributes, "");
            if (v == "Документ" || v == "Справочник") { dynamic tc = o.TabularSections; int n = Math.Min(tc.Count(), 12); for (int i = 0; i < n; i++) { dynamic t = tc.Get(i); Stroki(sb, "Табличная часть " + polnoe + "." + (string)t.Name + " (есть Ссылка, НомерСтроки)", t.Attributes, "  "); } }
            return sb.Length > 9000 ? sb.ToString(0, 9000) + "..." : sb.ToString();
        }
        // Дату, число и да/нет переводим сами: 1С через COM на них отвечает ошибкой. Ссылку в текст переводит 1С.
        static string Tekst(object v)
        {
            if (v == null || v is DBNull) return "";
            if (v is string) return (string)v;
            if (v is DateTime) { var d = (DateTime)v; return d.Year < 1800 ? "" : d.ToString(d.TimeOfDay == TimeSpan.Zero ? "dd.MM.yyyy" : "dd.MM.yyyy HH:mm:ss"); }
            if (v is bool) return (bool)v ? "Да" : "Нет";
            if (v is IConvertible) return Convert.ToDecimal(v).ToString("0.##########", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
            return Convert.ToString(Vyz((object)c, "String", v));
        }
        static object Vypolnit(string t)
        {
            if (!Regex.IsMatch(t, @"^\s*(ВЫБРАТЬ|SELECT)\b", RegexOptions.IgnoreCase) || t.Contains(";")) throw new Exception("Разрешён только один запрос ВЫБРАТЬ.");
            // Выполняем через отражение: dynamic на ошибке запроса отдаёт пустое «Ссылка на объект» вместо текста 1С, и ИИ нечего исправлять.
            object q = Vyz((object)c, "NewObject", "Query", t); dynamic res = Vyz(q, "Execute");
            var kol = new List<string>(); int n = res.Columns.Count(); for (int i = 0; i < n; i++) kol.Add((string)Svo(Vyz(Svo((object)res, "Columns"), "Get", i), "Name"));
            var st = new List<List<string>>(); dynamic s = res.Select(); bool obr = false;
            while ((bool)s.Next())
            {
                if (st.Count >= IstochnikCom.Predel) { obr = true; break; }
                var l = new List<string>(); for (int i = 0; i < n; i++) { object v = Vyz(s, "Get", i); string x = Tekst(v); l.Add(x.Replace("\t", " ").Replace("\r", "").Replace("\n", " ")); }
                st.Add(l);
            }
            return new Dictionary<string, object> { { "kolonki", kol }, { "stroki", st }, { "obrezana", obr } };
        }
    }

    // ---------- Список пользователей файловой базы без входа в 1С ----------
    // Имена и у кого нет пароля читает отдельная GPL-утилита (parol.zip), запуском "list" - в ядро программы не линкуется.
    static class Polzovateli1C
    {
        public class U { public string Imya = ""; public bool EstParol; public bool Adm; }
        // papkaBazy - папка файловой базы (где лежит 1Cv8.1CD). При неудаче - пустой список и osh.
        public static List<U> Spisok(string papkaBazy, out string osh)
        {
            osh = ""; var l = new List<U>();
            try
            {
                if (string.IsNullOrEmpty(papkaBazy)) { osh = "это не файловая база"; return l; }
                string f = Path.Combine(papkaBazy, "1Cv8.1CD"); if (!File.Exists(f)) { osh = "нет файла 1Cv8.1CD"; return l; }
                string exe = Core.Instrument("parol.zip", "smena-parolya-1c.exe"); if (exe == null) { osh = "инструмент чтения не встроен"; return l; }
                var psi = new ProcessStartInfo(exe, "list \"" + f + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = Path.GetDirectoryName(exe) };
                using (var p = Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } osh = "чтение заняло слишком долго"; return l; }
                    foreach (var line in outp.Split('\n'))
                    {
                        string s = line.TrimEnd('\r');
                        if (s.StartsWith("ОШИБКА:")) { osh = s.Substring(7).Trim(); continue; }
                        var m = Regex.Match(s, "^\\d+\t(.*?)\tпароль:(есть|нет)\tадм:(да)?$");
                        if (m.Success) l.Add(new U { Imya = m.Groups[1].Value, EstParol = m.Groups[2].Value == "есть", Adm = m.Groups[3].Value == "да" });
                    }
                }
            }
            catch (Exception ex) { osh = ex.Message; }
            return l;
        }
    }

    // ---------- OData: только GET на адрес, который ввёл человек ----------
    class IstochnikOData : IIstochnik
    {
        static readonly string[][] Vidy = { new[] { "Catalog_", "Справочник." }, new[] { "Document_", "Документ." }, new[] { "AccumulationRegister_", "РегистрНакопления." }, new[] { "AccountingRegister_", "РегистрБухгалтерии." },
            new[] { "InformationRegister_", "РегистрСведений." }, new[] { "ChartOfAccounts_", "ПланСчетов." }, new[] { "ChartOfCharacteristicTypes_", "ПланВидовХарактеристик." } };
        readonly string koren, vhod; readonly Dictionary<string, List<string>> tipy = new Dictionary<string, List<string>>(); readonly Dictionary<string, string> nabory = new Dictionary<string, string>(), svyaz = new Dictionary<string, string>(), konec = new Dictionary<string, string>(), imena = new Dictionary<string, string>();
        public string Yazyk { get { return "odata"; } }
        public void Dispose() { }
        public static string Koren(string a)
        {
            a = a.Trim(); if (!Regex.IsMatch(a, "^https?://", RegexOptions.IgnoreCase)) a = (Regex.IsMatch(a, @"^(localhost|127\.|10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|26\.)", RegexOptions.IgnoreCase) ? "http://" : "https://") + a;
            int i = a.IndexOf("/odata/", StringComparison.OrdinalIgnoreCase); if (i > 0) a = a.Substring(0, i);
            a = Regex.Replace(a, @"[?#].*$", "").TrimEnd('/'); a = Regex.Replace(a, "/(ru|ru_RU|en|en_US)$", "");
            return a + "/odata/standard.odata/";
        }
        public IstochnikOData(string adres, string user, string parol)
        {
            koren = Koren(adres); vhod = user == "" ? null : "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + parol));
            using (var rs = Vzyat("$metadata", "application/xml", 180)) using (var x = XmlReader.Create(rs.GetResponseStream(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            {
                List<string> t = null; string kto = "", assoc = "";
                while (x.Read())
                {
                    if (x.NodeType != XmlNodeType.Element) continue;
                    if (x.LocalName == "EntityType" || x.LocalName == "ComplexType") { kto = x.GetAttribute("Name"); tipy[kto] = t = new List<string>(); }
                    else if (x.LocalName == "Association") { t = null; assoc = x.GetAttribute("Name"); }
                    else if (x.LocalName == "End" && x.GetAttribute("Role") == "End" && x.GetAttribute("Type") != null) konec[assoc] = x.GetAttribute("Type").Replace("StandardODATA.", "");
                    else if (x.LocalName == "Property" && t != null) t.Add(x.GetAttribute("Name") + " (" + (x.GetAttribute("Type") ?? "").Replace("Edm.", "").Replace("StandardODATA.", "") + ")");
                    else if (x.LocalName == "NavigationProperty" && t != null) { svyaz[kto + "/" + x.GetAttribute("Name")] = (x.GetAttribute("Relationship") ?? "").Replace("StandardODATA.", ""); t.Add(x.GetAttribute("Name") + " (связь, для $expand)"); }
                    else if (x.LocalName == "EntitySet") { t = null; nabory[x.GetAttribute("Name")] = (x.GetAttribute("EntityType") ?? "").Replace("StandardODATA.", ""); }
                }
            }
            if (nabory.Count == 0) throw new Exception("OData отвечает, но в нём нет ни одного объекта. В 1С: Администрирование - Синхронизация данных - Настройка автоматического REST-сервиса, отметьте нужные справочники, документы и регистры.");
        }
        HttpWebResponse Vzyat(string put, string prinyat, int sek)
        {
            var rq = (HttpWebRequest)WebRequest.Create(koren + put); rq.Method = "GET"; rq.Timeout = rq.ReadWriteTimeout = sek * 1000; rq.Accept = prinyat; rq.AllowAutoRedirect = false;
            if (vhod != null) rq.Headers["Authorization"] = vhod;
            try { var o = (HttpWebResponse)rq.GetResponse(); if ((int)o.StatusCode >= 300) { o.Close(); throw new Exception("Адрес отвечает переадресацией. Введите адрес базы так, как он виден в браузере после входа."); } return o; }
            catch (WebException ex)
            {
                var o = ex.Response as HttpWebResponse; if (o == null) throw new Exception("Нет связи с базой: " + ex.Message);
                string t; using (var r = new StreamReader(o.GetResponseStream(), Encoding.UTF8)) t = r.ReadToEnd(); int kod = (int)o.StatusCode;
                if (kod == 401) throw new Exception("База не приняла пользователя или пароль.");
                if (kod == 404 && put == "$metadata") throw new Exception("По этому адресу OData не отвечает: он не опубликован или адрес другой.");
                var m = Regex.Match(t, "\"value\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""); throw new Exception("OData " + kod + ": " + (m.Success ? Regex.Unescape(m.Groups[1].Value) : Regex.Replace(t, "<[^>]+>", " ").Trim()).PadRight(1).Substring(0, Math.Min(600, Math.Max(1, (m.Success ? m.Groups[1].Value : Regex.Replace(t, "<[^>]+>", " ").Trim()).Length))));
            }
        }
        static string Rus(string n) { foreach (var v in Vidy) if (n.StartsWith(v[0])) return v[1] + n.Substring(v[0].Length); return null; }
        static string Angl(string n) { foreach (var v in Vidy) if (n.StartsWith(v[1])) return v[0] + n.Substring(v[1].Length); return n; }
        public List<string> Imena() { return nabory.Keys.Select(Rus).Where(n => n != null && !n.EndsWith("_RecordType")).ToList(); }
        public string Polya(List<string> ob)
        {
            var sb = new StringBuilder();
            foreach (var o in ob.Take(8))
            {
                string a = Angl(o), t; if (!nabory.TryGetValue(a, out t)) continue;
                sb.Append("НАБОР " + a + ": "); List<string> p; if (tipy.TryGetValue(t, out p)) sb.AppendLine(string.Join("; ", p));
                foreach (var d in new[] { "_RowType", "_RecordType", "_Balance", "_Turnover", "_BalanceAndTurnover" }) if (tipy.TryGetValue(t + d, out p)) sb.AppendLine("  " + a + (d[1] == 'R' ? " строки" : "/" + (d == "_Balance" ? "Balance" : d == "_Turnover" ? "Turnovers" : "BalanceAndTurnovers")) + ": " + string.Join("; ", p));
                foreach (var tc in tipy.Keys.Where(k => k.StartsWith(t + "_") && k.EndsWith("_RowType")).Take(8)) sb.AppendLine("  табличная часть " + tc.Substring(t.Length + 1).Replace("_RowType", "") + ": " + string.Join("; ", tipy[tc]));
                if (a.StartsWith("AccountingRegister_")) sb.AppendLine(Scheta(a.Substring(19)));
            }
            return sb.Length > 20000 ? sb.ToString(0, 20000) : sb.ToString();
        }
        // Счёт в OData ищут только по внутреннему коду, поэтому даём ИИ соответствие «номер = код».
        string Scheta(string imya)
        {
            string n = "ChartOfAccounts_" + imya; if (!nabory.ContainsKey(n)) return "  Коды счетов неизвестны: план счетов не включён в состав OData."; var sb = new StringBuilder("  СЧЕТА (номер = Account_Key):");
            foreach (var x in Stroki(n + "?$select=Ref_Key,Code&$top=1000&$format=json;odata=nometadata")) { string k = Js.Str(x, "Code").Trim(), g = Js.Str(x, "Ref_Key"); imena[g] = "счёт " + k; if (Regex.IsMatch(k, @"^(41|43|44|50|51|52|55|57|58|60|62|66|67|68|69|70|71|73|75|76|90|91)(\.|$)")) sb.Append(" " + k + "=" + g); }
            return sb.ToString();
        }
        List<Dictionary<string, object>> Stroki(string put)
        {
            object v; Dictionary<string, object> d; using (var rs = Vzyat(Uri.EscapeUriString(put), "application/json", 180)) using (var r = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) d = Js.Iz(r.ReadToEnd());
            return d.TryGetValue("value", out v) && v is IEnumerable && !(v is string) ? ((IEnumerable)v).OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
        }
        const int Vsego = 5000; const string Pusto = "00000000-0000-0000-0000-000000000000";
        public Tablica Zapros(string q)
        {
            string imya = Regex.Match(q, @"^[\w]+").Value;
            if (!nabory.ContainsKey(imya) || q.Contains("://") || q.Contains("..") || q.Contains("#")) throw new Exception("Набор «" + imya + "» в OData не найден.");
            q = Regex.Replace(q, @"([?&])\$format=[^&]*(&|$)", m => m.Groups[2].Value == "" ? "" : m.Groups[1].Value);
            // OData не складывает: берём больше строк, чем показываем, и итог считаем сами
            q = Regex.Replace(q, @"([?&]\$top=)" + IstochnikCom.Predel + @"\b", "${1}" + Vsego); if (!q.Contains("$top=") && !Regex.IsMatch(q, @"^\w+\(guid")) q += (q.Contains("?") ? "&" : "?") + "$top=" + Vsego;
            var l = Stroki(q + (q.Contains("?") ? "&" : "?") + "$format=json;odata=nometadata"); var tb = new Tablica(); var sum = new Dictionary<string, decimal>(); var pl = new List<Dictionary<string, string>>(); string tip = nabory[imya];
            foreach (var x in l)
            {
                foreach (var k in x) if (k.Value is decimal || k.Value is double || k.Value is int || k.Value is long) { decimal s; sum.TryGetValue(k.Key, out s); try { sum[k.Key] = s + Convert.ToDecimal(k.Value); } catch (OverflowException) { } }
                foreach (var k in x.Keys.Where(k => k.EndsWith("_Type")).ToList()) { string g = Js.Str(x, k.Substring(0, k.Length - 5)), ti = Js.Str(x, k).Replace("StandardODATA.", ""); if (g.Length == 36) chej[g] = ti; }
                var p = new Dictionary<string, string>(); Plosko("", x, p); pl.Add(p);
            }
            string gl = sum.Keys.FirstOrDefault(k => k.Contains("Balance")) ?? sum.Keys.FirstOrDefault(k => k.Contains("Turnover")); if (gl != null && !q.Contains("$orderby")) pl = pl.OrderByDescending(p => { decimal d; return p.ContainsKey(gl) && decimal.TryParse(p[gl], out d) ? Math.Abs(d) : 0; }).ToList();
            if (l.Count > 1) tb.Itogi = string.Join("; ", sum.Where(k => !Regex.IsMatch(k.Key, "Period|Number|LineNumber|Код|Год")).Select(k => k.Key + " = " + k.Value.ToString("#,##0.00"))); if (l.Count >= Vsego) tb.Itogi += " (не все строки: взяты первые " + Vsego + ")"; else if (l.Count > IstochnikCom.Predel) tb.Itogi += " (по всем " + l.Count + " строкам, показаны первые " + IstochnikCom.Predel + ")";
            tb.Obrezana = pl.Count > IstochnikCom.Predel; pl = pl.Take(IstochnikCom.Predel).ToList(); foreach (var p in pl) foreach (var k in p.Keys) if (!tb.Kolonki.Contains(k)) tb.Kolonki.Add(k);
            try { Nazvat(tip, tb.Kolonki, pl); } catch (Exception ex) { Core.Zhurnal("OData, имена: " + ex.Message); }
            tb.Stroki = pl.Select(p => tb.Kolonki.Select(k => { string v = p.ContainsKey(k) ? p[k] : "", n; return v == Pusto ? "" : v.Length == 36 && imena.TryGetValue(v, out n) ? n : v; }).ToList()).ToList();
            if (tb.Kolonki.Count > 1) { int i = tb.Kolonki.IndexOf("Ref_Key"); if (i >= 0) { tb.Kolonki.RemoveAt(i); foreach (var s in tb.Stroki) s.RemoveAt(i); } } return tb;
        }
        // Внутренние коды меняем на имена: тип берём из описания связи, а у субконто - из поля _Type.
        readonly Dictionary<string, string> chej = new Dictionary<string, string>();
        void Nazvat(string tip, List<string> kol, List<Dictionary<string, string>> pl)
        {
            var nado = new Dictionary<string, HashSet<string>>(); var zapas = new[] { "Catalog_Контрагенты", "Catalog_БанковскиеСчета", "Catalog_ДоговорыКонтрагентов", "Catalog_Номенклатура", "Catalog_Организации" }.Where(nabory.ContainsKey).ToList(); var nety = new HashSet<string>();
            foreach (var k in kol) foreach (var p in pl)
                {
                    string g = p.ContainsKey(k) ? p[k] : "", s, na = null; Guid gg; if (g.Length != 36 || g == Pusto || k == "Ref_Key" || imena.ContainsKey(g) || !Guid.TryParse(g, out gg)) continue;
                    if (!chej.TryGetValue(g, out na)) { string pole = k.EndsWith("_Key") ? k.Substring(0, k.Length - 4) : k; foreach (var v in new[] { tip, tip + "_Balance", tip + "_Turnover", tip + "_BalanceAndTurnover", tip + "_RecordType" }) if (svyaz.TryGetValue(v + "/" + pole, out s) && konec.TryGetValue(s, out na)) break; if (na == null && nabory.ContainsKey("Catalog_" + pole)) na = "Catalog_" + pole; }
                    if (na == null || !nabory.ContainsKey(na)) { nety.Add(g); continue; } if (!nado.ContainsKey(na)) nado[na] = new HashSet<string>(); nado[na].Add(g);
                }
            foreach (var n in nado) Uznat(n.Key, n.Value.ToList()); foreach (var n in zapas) { var o = nety.Where(g => !imena.ContainsKey(g)).ToList(); if (o.Count > 0) Uznat(n, o); }
        }
        void Uznat(string nabor, List<string> g)
        {
            List<string> p; if (!tipy.TryGetValue(nabory[nabor], out p)) return; bool opis = p.Any(x => x.StartsWith("Description ")), nom = p.Any(x => x.StartsWith("Number ")); if (!opis && !nom) return;
            for (int i = 0; i < g.Count; i += 25) foreach (var x in Stroki(nabor + "?$select=Ref_Key," + (opis ? "Description" : "Number,Date") + "&$filter=" + string.Join(" or ", g.Skip(i).Take(25).Select(k => "Ref_Key eq guid'" + k + "'")) + "&$format=json;odata=nometadata"))
                imena[Js.Str(x, "Ref_Key")] = opis ? Js.Str(x, "Description") : Js.Str(x, "Number") + " от " + Js.Str(x, "Date").Split('T')[0];
        }
        static void Plosko(string pre, Dictionary<string, object> x, Dictionary<string, string> o)
        {
            foreach (var k in x)
            {
                if (k.Key.Contains("@") || k.Key.EndsWith("_Type") || k.Key == "DataVersion") continue;
                var v = k.Value as Dictionary<string, object>;
                if (v != null) { if (v.ContainsKey("Description")) o[pre + k.Key] = Convert.ToString(v["Description"]); else Plosko(pre + k.Key + ".", v, o); }
                else if (k.Value is IEnumerable && !(k.Value is string)) o[pre + k.Key] = "[" + ((IEnumerable)k.Value).Cast<object>().Count() + " строк]";
                else o[pre + k.Key] = Convert.ToString(k.Value);
            }
        }
    }
}
