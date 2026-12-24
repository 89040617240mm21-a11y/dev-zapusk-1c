using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OneCdConverter
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        static int Main(string[] args)
        {
            if (args != null && args.Length >= 2 && args[0].Equals("--selftest", StringComparison.OrdinalIgnoreCase))
            {
                try { AttachConsole(-1); } catch { }
                string logFile = args.Length >= 3 ? args[2] : null;
                return RunSelfTest(args[1], logFile);
            }
            if (args != null && args.Length >= 2 && args[0].Equals("--selftest-readonly", StringComparison.OrdinalIgnoreCase))
            {
                try { AttachConsole(-1); } catch { }
                string logFile = args.Length >= 3 ? args[2] : null;
                return RunSelfTestReadOnly(args[1], logFile);
            }

            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args != null && args.Length > 0 ? args[0] : null));
            return 0;
        }

        private static int RunSelfTest(string path1cd, string logFile)
        {
            var sb = new StringBuilder();
            Action<string> emit = msg =>
            {
                sb.AppendLine(msg);
                try { Console.WriteLine(msg); } catch { }
            };

            try
            {
                var platforms = PlatformFinder.FindAll();
                emit("PLATFORMS_COUNT=" + platforms.Count);
                if (platforms.Count == 0)
                {
                    emit("ERROR: No 1C platform with cnvdbfl.exe found");
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 2;
                }
                var best = platforms[0];
                emit("BEST_PLATFORM=" + best.VersionText + " | " + best.CnvdbflPath);

                // 1. Анализ исходного файла
                var res1 = OneCdAnalyzer.Analyze(path1cd);
                if (!res1.Header.Valid || res1.Tables.Count == 0)
                {
                    emit("ERROR: Initial analyze failed: " + res1.Error + " / tables=" + res1.Tables.Count);
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 3;
                }
                emit(string.Format("INITIAL: fmt={0}, page={1}K, tables={2}, sumMB={3:N2}",
                    res1.Header.FormatVersion, res1.Header.PageSizeKB, res1.Tables.Count, res1.TotalTablesMB));
                foreach (var t in res1.Tables.OrderByDescending(x => x.TotalBytes).Take(3))
                    emit(string.Format("  TOP: {0} ({1}) = {2:N2} MB", t.TableName, t.Description, t.TotalMB));

                string err;
                // 2. Конвертация в 8.3.8 / 32K
                int c32 = Runner.RunToolSync(best.CnvdbflPath, "--convert --format=8.3.8 --page=32K \"" + path1cd + "\"", out err);
                emit("CNV_32K_CODE=" + c32);
                if (c32 != 0)
                {
                    emit("CNV_32K_ERR=" + err);
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 4;
                }
                var res32 = OneCdAnalyzer.Analyze(path1cd);
                emit(string.Format("AFTER_32K: fmt={0}, page={1}K, tables={2}, sumMB={3:N2}",
                    res32.Header.FormatVersion, res32.Header.PageSizeKB, res32.Tables.Count, res32.TotalTablesMB));
                if (res32.Header.FormatVersion != "8.3.8" || res32.Header.PageSizeKB != 32 || res32.Tables.Count == 0)
                {
                    emit("ERROR: 8.3.8 / 32K check failed: " + res32.Error);
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 5;
                }

                // 3. Конвертация в 8.2.14 / 4K и проверка парсера 8.2.14
                int c82 = Runner.RunToolSync(best.CnvdbflPath, "--convert --format=8.2.14 \"" + path1cd + "\"", out err);
                emit("CNV_8214_CODE=" + c82);
                if (c82 != 0)
                {
                    emit("CNV_8214_ERR=" + err);
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 6;
                }
                var res82 = OneCdAnalyzer.Analyze(path1cd);
                emit(string.Format("AFTER_8214: fmt={0}, page={1}K, tables={2}, sumMB={3:N2}",
                    res82.Header.FormatVersion, res82.Header.PageSizeKB, res82.Tables.Count, res82.TotalTablesMB));
                if (res82.Header.FormatVersion != "8.2.14" || res82.Header.PageSizeKB != 4 || res82.Tables.Count == 0)
                {
                    emit("ERROR: 8.2.14 check failed: " + res82.Error);
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 7;
                }

                // 4. Обратно в 8.3.8 / 32K
                int cBack = Runner.RunToolSync(best.CnvdbflPath, "--convert --format=8.3.8 --page=32K \"" + path1cd + "\"", out err);
                emit("CNV_BACK_CODE=" + cBack);
                if (cBack != 0)
                {
                    emit("CNV_BACK_ERR=" + err);
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 8;
                }

                // 5. Проверка PostgreSQL (если найден psql.exe)
                var psqls = PsqlFinder.FindAll();
                emit("PSQL_COUNT=" + psqls.Count);
                if (psqls.Count > 0)
                {
                    string pgErr;
                    var dbs = PgHelper.GetDatabases(psqls[0].PsqlPath, "127.0.0.1", 5432, "postgres", "", out pgErr);
                    if (dbs != null && dbs.Count > 0)
                    {
                        var pgTables = PgHelper.AnalyzeDatabase(psqls[0].PsqlPath, "127.0.0.1", 5432, "postgres", "", dbs[0].Name, out pgErr);
                        emit(string.Format("PG_TEST_OK: dbs={0}, firstDb={1}, tables={2}", dbs.Count, dbs[0].Name, pgTables != null ? pgTables.Count : 0));
                    }
                    else
                    {
                        emit("PG_TEST_SKIP: " + pgErr);
                    }
                }

                emit("SELFTEST_OK");
                if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                emit("EXCEPTION: " + ex);
                if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                return 9;
            }
        }

        private static int RunSelfTestReadOnly(string path1cd, string logFile)
        {
            var sb = new StringBuilder();
            Action<string> emit = msg =>
            {
                sb.AppendLine(msg);
                try { Console.WriteLine(msg); } catch { }
            };

            try
            {
                var sw = Stopwatch.StartNew();
                var res = OneCdAnalyzer.Analyze(path1cd);
                sw.Stop();
                if (!res.Header.Valid || !string.IsNullOrEmpty(res.Error))
                {
                    emit("ERROR: " + res.Error);
                    if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                    return 2;
                }

                emit(string.Format("READONLY_OK: fmt={0}, page={1}K, tables={2}, resolved={3}, sumGB={4:N2}, time={5:N2}s",
                    res.Header.FormatVersion, res.Header.PageSizeKB, res.Tables.Count, res.ResolvedNamesCount, res.TotalTablesGB, sw.Elapsed.TotalSeconds));

                emit("TOP 10 TABLES:");
                foreach (var t in res.Tables.OrderByDescending(x => x.TotalBytes).Take(10))
                    emit(string.Format("  {0:N2} MB | {1} | {2} [{3}]", t.TotalMB, t.Category, t.FriendlyName, t.TableName));

                emit("TOP 5 CLEANUP CANDIDATES:");
                foreach (var t in res.Tables.Where(x => x.IsCleanupCandidate).OrderByDescending(x => x.TotalBytes).Take(5))
                    emit(string.Format("  {0:N2} MB | {1} | {2} [{3}]", t.TotalMB, t.Category, t.FriendlyName, t.TableName));

                if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                return 0;
            }
            catch (Exception ex)
            {
                emit("EXCEPTION: " + ex);
                if (!string.IsNullOrEmpty(logFile)) File.WriteAllText(logFile, sb.ToString(), Encoding.UTF8);
                return 9;
            }
        }
    }

    public class PlatformInfo
    {
        public string VersionText;
        public Version ParsedVersion;
        public string BinDir;
        public string CnvdbflPath;
        public string ChdbflPath;
        public string OneCv8Path;
        public string Arch;

        public override string ToString()
        {
            string extras = "";
            if (File.Exists(ChdbflPath)) extras += ", chdbfl";
            if (File.Exists(OneCv8Path)) extras += ", 1cv8";
            return string.Format("{0} ({1}{2}) — {3}", VersionText, Arch, extras, BinDir);
        }
    }

    public static class PlatformFinder
    {
        public static List<PlatformInfo> FindAll()
        {
            var found = new Dictionary<string, PlatformInfo>(StringComparer.OrdinalIgnoreCase);
            var candidateRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    string r = drive.RootDirectory.FullName;
                    candidateRoots.Add(Path.Combine(r, "Program Files", "1cv8"));
                    candidateRoots.Add(Path.Combine(r, "Program Files (x86)", "1cv8"));
                    candidateRoots.Add(Path.Combine(r, "Program Files", "1cv82"));
                    candidateRoots.Add(Path.Combine(r, "Program Files (x86)", "1cv82"));
                }
            }
            catch { }

            CollectFromRegistry(RegistryView.Registry64, candidateRoots, found);
            CollectFromRegistry(RegistryView.Registry32, candidateRoots, found);

            foreach (var root in candidateRoots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        TryAddBin(Path.Combine(dir, "bin"), Path.GetFileName(dir), found);
                    }
                    TryAddBin(Path.Combine(root, "bin"), null, found);
                }
                catch { }
            }

            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var p in envPath.Split(';'))
            {
                string trimmed = p.Trim().Trim('"');
                if (!string.IsNullOrEmpty(trimmed) && Directory.Exists(trimmed))
                    TryAddBin(trimmed, null, found);
            }

            return found.Values
                .OrderByDescending(x => x.ParsedVersion)
                .ThenByDescending(x => x.Arch == "x64")
                .ToList();
        }

        private static void CollectFromRegistry(RegistryView view, HashSet<string> roots, Dictionary<string, PlatformInfo> found)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var uninst = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (uninst == null) return;
                    foreach (var subName in uninst.GetSubKeyNames())
                    {
                        try
                        {
                            using (var sk = uninst.OpenSubKey(subName))
                            {
                                if (sk == null) continue;
                                string disp = sk.GetValue("DisplayName") as string ?? "";
                                if (disp.IndexOf("1C:Enterprise", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    disp.IndexOf("1С:Предприятие", StringComparison.OrdinalIgnoreCase) < 0)
                                    continue;
                                string loc = sk.GetValue("InstallLocation") as string ?? "";
                                if (!string.IsNullOrEmpty(loc))
                                {
                                    loc = loc.Trim().Trim('"');
                                    TryAddBin(Path.Combine(loc, "bin"), Path.GetFileName(loc.TrimEnd('\\')), found);
                                    string parent = Path.GetDirectoryName(loc.TrimEnd('\\'));
                                    if (!string.IsNullOrEmpty(parent)) roots.Add(parent);
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        public static void TryAddBin(string binDir, string folderHint, Dictionary<string, PlatformInfo> found)
        {
            if (string.IsNullOrEmpty(binDir)) return;
            string cnv = Path.Combine(binDir, "cnvdbfl.exe");
            if (!File.Exists(cnv)) return;
            string fullBin = Path.GetFullPath(binDir);
            if (found.ContainsKey(fullBin)) return;

            Version ver = null;
            string verText = null;

            if (!string.IsNullOrEmpty(folderHint))
            {
                ver = ParseVersion(folderHint);
                if (ver != null) verText = folderHint;
            }
            if (ver == null)
            {
                var parent = Directory.GetParent(fullBin);
                if (parent != null)
                {
                    ver = ParseVersion(parent.Name);
                    if (ver != null) verText = parent.Name;
                }
            }
            if (ver == null)
            {
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(cnv);
                    if (!string.IsNullOrEmpty(fvi.FileVersion))
                    {
                        ver = ParseVersion(fvi.FileVersion);
                        verText = fvi.FileVersion;
                    }
                }
                catch { }
            }
            if (ver == null)
            {
                ver = new Version(8, 3, 0, 0);
                verText = "8.x";
            }

            string arch = fullBin.IndexOf("Program Files (x86)", StringComparison.OrdinalIgnoreCase) >= 0 ? "x86" : "x64";

            found[fullBin] = new PlatformInfo
            {
                VersionText = verText,
                ParsedVersion = ver,
                BinDir = fullBin,
                CnvdbflPath = cnv,
                ChdbflPath = Path.Combine(fullBin, "chdbfl.exe"),
                OneCv8Path = Path.Combine(fullBin, "1cv8.exe"),
                Arch = arch
            };
        }

        private static Version ParseVersion(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var m = Regex.Match(raw, @"(\d+)\.(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return null;
            int a = int.Parse(m.Groups[1].Value);
            int b = int.Parse(m.Groups[2].Value);
            int c = int.Parse(m.Groups[3].Value);
            int d = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0;
            return new Version(a, b, c, d);
        }
    }

    public class IbListEntry
    {
        public string Name;
        public string FilePath1CD;

        public override string ToString()
        {
            return string.Format("{0}  [{1}]", Name, FilePath1CD);
        }
    }

    public class ServerBaseEntry
    {
        public string Name;
        public string Server;
        public string RefName;
        public string ConnectArg { get { return Server + "\\" + RefName; } }

        public override string ToString()
        {
            return string.Format("{0}  [{1}\\{2}]", Name, Server, RefName);
        }
    }

    public static class IbasesFinder
    {
        public static List<IbListEntry> FindFileBases()
        {
            var result = new List<IbListEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v8i in GetV8iFiles())
            {
                try
                {
                    string[] lines = File.ReadAllLines(v8i, Encoding.UTF8);
                    string curName = null;
                    foreach (var raw in lines)
                    {
                        string line = raw.Trim();
                        if (line.StartsWith("[") && line.EndsWith("]"))
                        {
                            curName = line.Substring(1, line.Length - 2).Trim();
                        }
                        else if (curName != null && line.StartsWith("Connect=", StringComparison.OrdinalIgnoreCase))
                        {
                            var m = Regex.Match(line, @"File\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase);
                            if (!m.Success)
                                m = Regex.Match(line, @"File\s*=\s*([^;]+)", RegexOptions.IgnoreCase);
                            if (m.Success)
                            {
                                string dir = m.Groups[1].Value.Trim();
                                string f1cd = Path.Combine(dir, "1Cv8.1CD");
                                if (File.Exists(f1cd) && seen.Add(f1cd))
                                    result.Add(new IbListEntry { Name = curName, FilePath1CD = f1cd });
                            }
                        }
                    }
                }
                catch { }
            }
            return result;
        }

        public static List<ServerBaseEntry> FindServerBases()
        {
            var result = new List<ServerBaseEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v8i in GetV8iFiles())
            {
                try
                {
                    string[] lines = File.ReadAllLines(v8i, Encoding.UTF8);
                    string curName = null;
                    foreach (var raw in lines)
                    {
                        string line = raw.Trim();
                        if (line.StartsWith("[") && line.EndsWith("]"))
                        {
                            curName = line.Substring(1, line.Length - 2).Trim();
                        }
                        else if (curName != null && line.StartsWith("Connect=", StringComparison.OrdinalIgnoreCase))
                        {
                            var ms = Regex.Match(line, @"Srvr\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase);
                            var mr = Regex.Match(line, @"Ref\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase);
                            if (ms.Success && mr.Success)
                            {
                                string key = ms.Groups[1].Value.Trim() + "\\" + mr.Groups[1].Value.Trim();
                                if (seen.Add(key))
                                    result.Add(new ServerBaseEntry { Name = curName, Server = ms.Groups[1].Value.Trim(), RefName = mr.Groups[1].Value.Trim() });
                            }
                        }
                    }
                }
                catch { }
            }
            return result;
        }

        private static IEnumerable<string> GetV8iFiles()
        {
            var files = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"1C\1CEStart\ibases.v8i"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"1C\1CEStart\ibases.v8i")
            };
            return files.Where(File.Exists);
        }
    }

    public class PsqlInfo
    {
        public string VersionText;
        public Version ParsedVersion;
        public string PsqlPath;

        public override string ToString()
        {
            return string.Format("{0} — {1}", VersionText, PsqlPath);
        }
    }

    public static class PsqlFinder
    {
        public static List<PsqlInfo> FindAll()
        {
            var found = new Dictionary<string, PsqlInfo>(StringComparer.OrdinalIgnoreCase);
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    string r = drive.RootDirectory.FullName;
                    roots.Add(Path.Combine(r, "Program Files", "PostgreSQL"));
                    roots.Add(Path.Combine(r, "Program Files (x86)", "PostgreSQL"));
                    roots.Add(Path.Combine(r, "Program Files", "PostgresPro"));
                    roots.Add(Path.Combine(r, "Program Files", "Tantor"));
                }
            }
            catch { }

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.GetDirectories(root))
                    {
                        TryAddPsql(Path.Combine(dir, "bin", "psql.exe"), Path.GetFileName(dir), found);
                    }
                    TryAddPsql(Path.Combine(root, "bin", "psql.exe"), null, found);
                }
                catch { }
            }

            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var p in envPath.Split(';'))
            {
                string trimmed = p.Trim().Trim('"');
                if (!string.IsNullOrEmpty(trimmed) && Directory.Exists(trimmed))
                    TryAddPsql(Path.Combine(trimmed, "psql.exe"), null, found);
            }

            return found.Values.OrderByDescending(x => x.ParsedVersion).ToList();
        }

        public static void TryAddPsql(string psqlPath, string folderHint, Dictionary<string, PsqlInfo> found)
        {
            if (string.IsNullOrEmpty(psqlPath) || !File.Exists(psqlPath)) return;
            string full = Path.GetFullPath(psqlPath);
            if (found.ContainsKey(full)) return;

            Version ver = null;
            string verText = folderHint;
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(full);
                if (!string.IsNullOrEmpty(fvi.FileVersion))
                {
                    var m = Regex.Match(fvi.FileVersion, @"(\d+)\.(\d+)(?:\.(\d+))?");
                    if (m.Success)
                    {
                        ver = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
                        if (string.IsNullOrEmpty(verText)) verText = fvi.FileVersion;
                    }
                }
            }
            catch { }

            if (ver == null && !string.IsNullOrEmpty(folderHint))
            {
                var m = Regex.Match(folderHint, @"(\d+)(?:\.(\d+))?");
                if (m.Success)
                    ver = new Version(int.Parse(m.Groups[1].Value), m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0);
            }
            if (ver == null) { ver = new Version(10, 0); verText = "PostgreSQL"; }

            found[full] = new PsqlInfo { VersionText = verText, ParsedVersion = ver, PsqlPath = full };
        }
    }

    public class ServerDbInfo
    {
        public string Name;
        public long DataBytes;
        public long LogBytes;
        public long TotalBytes;
        public string ExtraInfo;

        public double TotalGB { get { return TotalBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double TotalMB { get { return TotalBytes / (1024.0 * 1024.0); } }
        public double LogMB { get { return LogBytes / (1024.0 * 1024.0); } }

        public override string ToString()
        {
            string sz = TotalGB >= 1.0 ? string.Format("{0:N2} ГБ", TotalGB) : string.Format("{0:N1} МБ", TotalMB);
            if (!string.IsNullOrEmpty(ExtraInfo))
                return string.Format("{0}  [{1} | лог {2:N0} МБ | {3}]", Name, sz, LogMB, ExtraInfo);
            return string.Format("{0}  [{1}]", Name, sz);
        }
    }

    public class ServerTableInfo
    {
        public string TableName;
        public string FriendlyName;
        public string Category;
        public string Description;
        public long DataBytes;
        public long BlobBytes;
        public long IndexBytes;
        public long TotalBytes;
        public long Rows;
        public string BloatInfo;
        public bool IsHighBloat;
        public bool IsCleanupCandidate;

        public double DataMB { get { return DataBytes / (1024.0 * 1024.0); } }
        public double BlobMB { get { return BlobBytes / (1024.0 * 1024.0); } }
        public double IndexMB { get { return IndexBytes / (1024.0 * 1024.0); } }
        public double TotalMB { get { return TotalBytes / (1024.0 * 1024.0); } }
    }

    public class ResolvedMeta
    {
        public string Kind;
        public string RusPrefix;
        public string Name;
        public string Synonym;

        public string FullTitle
        {
            get
            {
                if (!string.IsNullOrEmpty(Synonym) && !Synonym.Equals(Name, StringComparison.OrdinalIgnoreCase))
                    return string.Format("{0}.{1} ({2})", RusPrefix, Name, Synonym);
                return string.Format("{0}.{1}", RusPrefix, Name);
            }
        }
    }

    public static class MetadataNameResolver
    {
        private static readonly HashSet<string> MainKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Reference", "Document", "InfoRg", "AccumRg", "AccRg", "CalcRg",
            "Node", "BPr", "Task", "Acc", "CK", "CJC", "Enum", "Const", "ChngR"
        };

        private static readonly Dictionary<string, string> KindPrefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Reference", "Справочник" },
            { "Document", "Документ" },
            { "InfoRg", "РегистрСведений" },
            { "AccumRg", "РегистрНакопления" },
            { "AccRg", "РегистрБухгалтерии" },
            { "CalcRg", "РегистрРасчета" },
            { "Node", "ПланОбмена" },
            { "BPr", "БизнесПроцесс" },
            { "Task", "Задача" },
            { "Acc", "ПланСчетов" },
            { "CK", "ПланВидовХарактеристик" },
            { "CJC", "ПланВидовРасчета" },
            { "Enum", "Перечисление" },
            { "Const", "Константа" },
            { "ChngR", "РегистрацияИзменений" }
        };

        private static readonly string[] TrashMarkers = new[]
        {
            "ЗАМЕРЫВРЕМЕНИ", "ВЕРСИИОБЪЕКТОВ", "ВЕРСИИФАЙЛОВ", "ПРОТОКОЛ",
            "ЖУРНАЛОБМЕН", "ЖУРНАЛОТПРАВК", "ИСТОРИЯОБМЕН", "ИСТОРИЯРАБОТЫ",
            "ХРАНИЛИЩЕСЛУЖЕБНЫХДАННЫХ", "ОТЛОЖЕННОЕОБНОВЛЕНИЕ", "ЗАДАНИЯКВЫПОЛНЕНИЮ",
            "ОЧЕРЕДЬЗАДАНИЙ", "ТРАНСПОРТНЫЕКОНТЕЙНЕРЫ", "АРХИВЭД", "ПАКЕТЫЭД",
            "ПАКЕТЫОБМЕН", "ВХОДЯЩИЕСООБЩЕНИЯ", "ИСХОДЯЩИЕСООБЩЕНИЯ",
            "СОСТОЯНИЕОБМЕН", "ОТПРАВЛЕННЫЕПИСЬМА", "РЕЗУЛЬТАТЫПРОВЕР",
            "СВЕДЕНИЯОПОЛЬЗОВАТЕЛЯХ", "УДАЛИТЬ", "УСТАРЕВШ", "ВРЕМЕНН",
            "КЭШ", "КЕШ", "БУФЕР", "ЛОГИ", "ПУШИ"
        };

        public static string DecompressToUtf8(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return "";
            byte[] data = raw;
            try
            {
                using (var msIn = new MemoryStream(raw))
                using (var ds = new DeflateStream(msIn, CompressionMode.Decompress))
                using (var msOut = new MemoryStream())
                {
                    ds.CopyTo(msOut);
                    data = msOut.ToArray();
                }
            }
            catch
            {
                data = raw;
            }
            string s = Encoding.UTF8.GetString(data);
            if (s.Length > 0 && s[0] == '\uFEFF') s = s.Substring(1);
            return s;
        }

        public static Dictionary<string, List<KeyValuePair<string, string>>> ParseDbNames(IEnumerable<byte[]> dbNamesChunks)
        {
            var guidMap = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);
            var rx = new Regex(@"\{([0-9a-fA-F-]{36})\s*,\s*""([^""]+)""\s*,\s*(\d+)\s*\}");

            foreach (var raw in dbNamesChunks)
            {
                string txt = DecompressToUtf8(raw);
                if (string.IsNullOrEmpty(txt)) continue;
                foreach (Match m in rx.Matches(txt))
                {
                    string guid = m.Groups[1].Value.ToLowerInvariant();
                    string kind = m.Groups[2].Value;
                    string num = m.Groups[3].Value;
                    if (!MainKinds.Contains(kind)) continue;
                    List<KeyValuePair<string, string>> lst;
                    if (!guidMap.TryGetValue(guid, out lst))
                    {
                        lst = new List<KeyValuePair<string, string>>();
                        guidMap[guid] = lst;
                    }
                    lst.Add(new KeyValuePair<string, string>(kind, num));
                }
            }
            return guidMap;
        }

        public static Dictionary<string, ResolvedMeta> BuildMetaMap(
            Dictionary<string, List<KeyValuePair<string, string>>> guidMap,
            Dictionary<string, byte[]> configRawByGuid)
        {
            var map = new Dictionary<string, ResolvedMeta>(StringComparer.OrdinalIgnoreCase);
            if (guidMap == null || configRawByGuid == null) return map;

            var rxSyn = new Regex(@"""ru""\s*,\s*""([^""]+)""");

            foreach (var kv in guidMap)
            {
                byte[] raw;
                if (!configRawByGuid.TryGetValue(kv.Key, out raw) || raw == null || raw.Length == 0)
                    continue;

                string txt = DecompressToUtf8(raw);
                if (string.IsNullOrEmpty(txt)) continue;

                var mName = Regex.Match(txt, @"\{\d+,\d+," + Regex.Escape(kv.Key) + @"\}\s*,\s*""([^""]+)""", RegexOptions.IgnoreCase);
                if (!mName.Success) continue;

                string objName = mName.Groups[1].Value.Trim();
                var mSyn = rxSyn.Match(txt);
                string objSyn = mSyn.Success ? mSyn.Groups[1].Value.Trim() : "";

                foreach (var pair in kv.Value)
                {
                    string kind = pair.Key;
                    string num = pair.Value;
                    string prefix;
                    if (!KindPrefixes.TryGetValue(kind, out prefix)) prefix = kind;

                    string mapKey = (kind + ":" + num).ToUpperInvariant();
                    if (!map.ContainsKey(mapKey))
                    {
                        map[mapKey] = new ResolvedMeta
                        {
                            Kind = kind,
                            RusPrefix = prefix,
                            Name = objName,
                            Synonym = objSyn
                        };
                    }
                }
            }
            return map;
        }

        public static void ResolveTableName(
            string sqlTableName,
            Dictionary<string, ResolvedMeta> map,
            out string friendlyName,
            out string metaNameOnly,
            out bool isChngR)
        {
            isChngR = false;
            metaNameOnly = "";
            string u = (sqlTableName ?? "").Trim().ToUpperInvariant();

            if (u == "CONFIG") { friendlyName = "Системная: Основная конфигурация (CONFIG)"; return; }
            if (u == "CONFIGSAVE") { friendlyName = "Системная: Конфигурация базы данных (CONFIGSAVE)"; return; }
            if (u == "CONFIGCAS" || u == "CONFIGCASSAVE") { friendlyName = "Системная: Хранилище конфигурации CAS"; return; }
            if (u == "DBSTORAGE") { friendlyName = "Хранилище: Общее хранилище двоичных данных (DBSTORAGE)"; return; }
            if (u == "FILES") { friendlyName = "Системная: Внутренние файлы конфигурации (FILES)"; return; }
            if (u == "PARAMS") { friendlyName = "Системная: Параметры и схема БД (PARAMS)"; return; }
            if (u == "V8USERS") { friendlyName = "Системная: Пользователи ИБ (V8USERS)"; return; }
            if (u == "IBVERSION") { friendlyName = "Системная: Версия информационной базы"; return; }
            if (u == "_YEAROFFSET") { friendlyName = "Системная: Смещение дат"; return; }
            if (u == "_USERSWORKHISTORY") { friendlyName = "История работы пользователей (_USERSWORKHISTORY)"; return; }
            if (u == "SCHEMASTORAGE") { friendlyName = "Системная: Хранилище схем таблиц"; return; }
            if (u.StartsWith("_FTS") || u.Contains("FULLTEXT")) { friendlyName = "Индекс полнотекстового поиска (" + sqlTableName + ")"; return; }

            if (map != null && map.Count > 0)
            {
                // 1. _ChngR<num> (может относиться к Node/Reference/Document/InfoRg/AccumRg...)
                var mCh = Regex.Match(sqlTableName, @"^_?ChngR(\d+)$", RegexOptions.IgnoreCase);
                if (mCh.Success)
                {
                    isChngR = true;
                    string num = mCh.Groups[1].Value;
                    string[] tryKinds = { "Node", "Document", "Reference", "InfoRg", "AccumRg", "AccRg", "BPr", "Task", "Const", "ChngR" };
                    foreach (var k in tryKinds)
                    {
                        ResolvedMeta rm;
                        if (map.TryGetValue((k + ":" + num).ToUpperInvariant(), out rm))
                        {
                            metaNameOnly = rm.Name;
                            friendlyName = rm.FullTitle + " [Очередь обмена]";
                            return;
                        }
                    }
                }

                // 2. Регистры сведений/накопления/бухгалтерии/расчета
                var mRg = Regex.Match(sqlTableName, @"^_?(InfoRg|AccumRg|AccRg|CalcRg)([A-Za-z0-9]*?)(\d+)$", RegexOptions.IgnoreCase);
                if (mRg.Success)
                {
                    string kind = mRg.Groups[1].Value;
                    string sub = mRg.Groups[2].Value;
                    string num = mRg.Groups[3].Value;
                    ResolvedMeta rm;
                    if (map.TryGetValue((kind + ":" + num).ToUpperInvariant(), out rm))
                    {
                        metaNameOnly = rm.Name;
                        string tag = "";
                        if (!string.IsNullOrEmpty(sub))
                        {
                            string su = sub.ToUpperInvariant();
                            if (su == "CHNGR") { tag = " [Очередь обмена]"; isChngR = true; }
                            else if (su == "T" || su == "TN") tag = " [Итоги]";
                            else if (su == "SF") tag = " [Срез]";
                            else if (su == "OPT") tag = " [Настройки]";
                            else if (su.StartsWith("AT") || su.StartsWith("CT") || su.StartsWith("ED")) tag = " [Обороты/Субконто " + sub + "]";
                            else tag = " [" + sub + "]";
                        }
                        friendlyName = rm.FullTitle + tag;
                        return;
                    }
                }

                // 3. Справочники, Документы, Планы обмена, БП, Задачи, Планы счетов, ПВХ, ПВР, Перечисления, Константы
                var mObj = Regex.Match(sqlTableName, @"^_?(Reference|Document|Node|BPr|Task|Acc|CK|CJC|Enum|Const)(ChngR)?(\d+)(?:_VT(\d+))?$", RegexOptions.IgnoreCase);
                if (mObj.Success)
                {
                    string kind = mObj.Groups[1].Value;
                    string ch = mObj.Groups[2].Value;
                    string num = mObj.Groups[3].Value;
                    string vt = mObj.Groups[4].Value;
                    ResolvedMeta rm;
                    if (map.TryGetValue((kind + ":" + num).ToUpperInvariant(), out rm))
                    {
                        metaNameOnly = rm.Name;
                        string tag = "";
                        if (!string.IsNullOrEmpty(ch)) { tag += " [Очередь обмена]"; isChngR = true; }
                        if (!string.IsNullOrEmpty(vt)) tag += " [Табл. часть]";
                        friendlyName = rm.FullTitle + tag;
                        return;
                    }
                }
            }

            if (u.StartsWith("_CHNGR")) isChngR = true;
            friendlyName = sqlTableName;
        }

        public static void ClassifyTable(
            string sqlTableName,
            string friendlyName,
            string metaNameOnly,
            bool isChngR,
            long blobSize,
            out string category,
            out string desc,
            out bool cleanup)
        {
            string u = (sqlTableName ?? "").ToUpperInvariant();
            string mUp = ((metaNameOnly ?? "") + " " + (friendlyName ?? "")).ToUpperInvariant();
            cleanup = false;

            if (u == "CONFIG" || u == "CONFIGSAVE" || u == "CONFIGCAS" || u == "CONFIGCASSAVE" ||
                u == "FILES" || u == "PARAMS" || u == "V8USERS" || u == "IBVERSION" ||
                u == "_YEAROFFSET" || u == "SCHEMASTORAGE")
            {
                category = "Системная";
                desc = friendlyName;
                return;
            }
            if (u == "DBSTORAGE")
            {
                category = "Хранилище";
                desc = "Общее хранилище двоичных данных ИБ";
                cleanup = true;
                return;
            }
            if (u.StartsWith("_FTS") || u.Contains("FULLTEXT"))
            {
                category = "ПОЛНОТЕКСТ. ПОИСК";
                desc = "Индекс полнотекстового поиска — можно очистить в 1 клик";
                cleanup = true;
                return;
            }
            if (isChngR || u.StartsWith("_CHNGR"))
            {
                category = "ОЧЕРЕДЬ ОБМЕНА";
                desc = "Регистрация изменений планов обмена — при забытом обмене очистить регистрацию в 1С";
                cleanup = true;
                return;
            }
            if (u == "_USERSWORKHISTORY")
            {
                category = "МУСОР (можно чистить)";
                desc = "История работы пользователей — можно очистить без ущерба";
                cleanup = true;
                return;
            }

            bool isAccountingTable = u.StartsWith("_ACCUMRG") || u.StartsWith("_ACCRG") || u.StartsWith("_DOCUMENT");

            if (!isAccountingTable)
            {
                foreach (var marker in TrashMarkers)
                {
                    if (mUp.Contains(marker))
                    {
                        category = "МУСОР (можно чистить)";
                        desc = "Служебный журнал/версии/кэш («" + marker + "») — в работе не нужен, чистится обработкой в 1С";
                        cleanup = true;
                        return;
                    }
                }
            }

            if (u.StartsWith("_REFERENCE") && (mUp.Contains("ПРИСОЕДИНЕННЫЕФАЙЛЫ") || mUp.Contains("ХРАНИЛИЩЕДОПОЛНИТЕЛЬНОЙИНФОРМАЦИИ") || mUp.Contains("ФАЙЛЫ") || blobSize > 50L * 1024 * 1024))
            {
                category = "ФАЙЛЫ (проверить)";
                desc = "Хранилище файлов/картинок — можно очистить сами файлы обработкой в 1С (ссылки останутся)";
                cleanup = true;
                return;
            }

            if (u.StartsWith("_INFORG"))
            {
                category = blobSize > 50L * 1024 * 1024 ? "ФАЙЛЫ (проверить)" : "Регистр сведений";
                desc = blobSize > 50L * 1024 * 1024
                    ? "Регистр сведений с крупными BLOB/файлами — проверьте в обработке 1С"
                    : "Регистр сведений";
                cleanup = blobSize > 50L * 1024 * 1024;
                return;
            }
            if (u.StartsWith("_ACCUMRG")) { category = "Регистр накопления"; desc = "Учётные движения (остатки/обороты)"; return; }
            if (u.StartsWith("_ACCRG")) { category = "Регистр бухгалтерии"; desc = "Проводки (учётные данные)"; return; }
            if (u.StartsWith("_DOCUMENT")) { category = "Документ"; desc = u.Contains("_VT") ? "Табличная часть документа" : "Документ"; return; }
            if (u.StartsWith("_REFERENCE")) { category = "Справочник"; desc = u.Contains("_VT") ? "Табличная часть справочника" : "Справочник"; return; }
            if (u.StartsWith("_NODE")) { category = "План обмена"; desc = "Узлы планов обмена"; return; }
            if (u.StartsWith("_BPR") || u.StartsWith("_TASK")) { category = "Бизнес-процесс/Задача"; desc = "Бизнес-процессы и задачи"; return; }
            if (u.StartsWith("_CONST")) { category = "Константы"; desc = "Значения констант"; return; }
            if (u.StartsWith("_ENUM")) { category = "Перечисление"; desc = "Перечисления"; return; }

            category = "Таблица БД";
            desc = "Внутренняя таблица БД";
        }
    }

    public static class PgHelper
    {
        private static int ExecPsql(string psqlPath, string host, int port, string user, string password, string db, string sql, out string stdout, out string stderr)
        {
            var sbOut = new StringBuilder();
            var sbErr = new StringBuilder();

            var psi = new ProcessStartInfo
            {
                FileName = psqlPath,
                Arguments = string.Format("-h \"{0}\" -p {1} -U \"{2}\" -d \"{3}\" -X -q -t -A -F \"|\" -c \"{4}\"",
                    host, port, user, db, sql.Replace("\"", "\\\"")),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            psi.EnvironmentVariables["PGCLIENTENCODING"] = "UTF8";
            psi.EnvironmentVariables["PGCONNECT_TIMEOUT"] = "7";
            if (!string.IsNullOrEmpty(password))
                psi.EnvironmentVariables["PGPASSWORD"] = password;

            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) sbOut.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) sbErr.AppendLine(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                stdout = sbOut.ToString();
                stderr = sbErr.ToString().Trim();
                return p.ExitCode;
            }
        }

        public static List<ServerDbInfo> GetDatabases(string psqlPath, string host, int port, string user, string password, out string error)
        {
            error = null;
            string sql = "SELECT datname, pg_database_size(datname) FROM pg_database WHERE datistemplate = false ORDER BY pg_database_size(datname) DESC;";
            string stdout, stderr;
            int code = ExecPsql(psqlPath, host, port, user, password, "postgres", sql, out stdout, out stderr);
            if (code != 0)
            {
                error = string.IsNullOrEmpty(stderr) ? ("Код возврата psql: " + code) : stderr;
                return null;
            }

            var list = new List<ServerDbInfo>();
            foreach (var raw in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = raw.Split('|');
                if (parts.Length < 2) continue;
                long sz = 0;
                long.TryParse(parts[1].Trim(), out sz);
                list.Add(new ServerDbInfo { Name = parts[0].Trim(), DataBytes = sz, TotalBytes = sz });
            }
            return list;
        }

        public static List<ServerTableInfo> AnalyzeDatabase(string psqlPath, string host, int port, string user, string password, string db, out string error)
        {
            error = null;
            string sql =
                "SELECT c.relname, " +
                "COALESCE(pg_relation_size(c.oid), 0), " +
                "COALESCE(CASE WHEN c.reltoastrelid <> 0 THEN pg_total_relation_size(c.reltoastrelid) ELSE 0 END, 0), " +
                "COALESCE(pg_indexes_size(c.oid), 0), " +
                "COALESCE(pg_total_relation_size(c.oid), 0), " +
                "COALESCE(s.n_live_tup, 0), " +
                "COALESCE(s.n_dead_tup, 0) " +
                "FROM pg_class c " +
                "JOIN pg_namespace n ON n.oid = c.relnamespace " +
                "LEFT JOIN pg_stat_user_tables s ON s.relid = c.oid " +
                "WHERE n.nspname = 'public' AND c.relkind = 'r' " +
                "ORDER BY pg_total_relation_size(c.oid) DESC;";

            string stdout, stderr;
            int code = ExecPsql(psqlPath, host, port, user, password, db, sql, out stdout, out stderr);
            if (code != 0)
            {
                error = string.IsNullOrEmpty(stderr) ? ("Код возврата psql: " + code) : stderr;
                return null;
            }

            var list = new List<ServerTableInfo>();
            foreach (var raw in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = raw.Split('|');
                if (p.Length < 7) continue;
                string name = p[0].Trim();
                long dataB = 0, toastB = 0, idxB = 0, totB = 0, liveR = 0, deadR = 0;
                long.TryParse(p[1], out dataB);
                long.TryParse(p[2], out toastB);
                long.TryParse(p[3], out idxB);
                long.TryParse(p[4], out totB);
                long.TryParse(p[5], out liveR);
                long.TryParse(p[6], out deadR);

                list.Add(new ServerTableInfo
                {
                    TableName = name,
                    DataBytes = dataB,
                    BlobBytes = toastB,
                    IndexBytes = idxB,
                    TotalBytes = totB,
                    Rows = liveR,
                    BloatInfo = deadR > 0 ? string.Format("{0:N0} мёртв.", deadR) : "0",
                    IsHighBloat = deadR > 100000
                });
            }

            var metaMap = TryLoadMetaMapPg(psqlPath, host, port, user, password, db);
            foreach (var t in list)
            {
                string friendly, metaName;
                bool isChngR;
                MetadataNameResolver.ResolveTableName(t.TableName, metaMap, out friendly, out metaName, out isChngR);
                string cat, desc;
                bool cln;
                MetadataNameResolver.ClassifyTable(t.TableName, friendly, metaName, isChngR, t.BlobBytes, out cat, out desc, out cln);
                t.FriendlyName = friendly;
                t.Category = cat;
                t.Description = desc;
                t.IsCleanupCandidate = cln;
            }
            return list;
        }

        private static Dictionary<string, ResolvedMeta> TryLoadMetaMapPg(string psqlPath, string host, int port, string user, string password, string db)
        {
            try
            {
                string sqlParams = "SELECT lower(filename), encode(binarydata, 'base64') FROM params WHERE lower(filename) = 'dbnames' OR lower(filename) LIKE 'dbnames-ext-%' ORDER BY filename, partno;";
                string stdout, stderr;
                if (ExecPsql(psqlPath, host, port, user, password, db, sqlParams, out stdout, out stderr) != 0 || string.IsNullOrWhiteSpace(stdout))
                    return null;

                var byFile = new Dictionary<string, MemoryStream>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = raw.Split('|');
                    if (p.Length < 2) continue;
                    string fn = p[0].Trim();
                    byte[] chunk = Convert.FromBase64String(p[1].Trim());
                    MemoryStream ms;
                    if (!byFile.TryGetValue(fn, out ms)) { ms = new MemoryStream(); byFile[fn] = ms; }
                    ms.Write(chunk, 0, chunk.Length);
                }

                var dbnChunks = byFile.Values.Select(m => m.ToArray()).ToList();
                var guidMap = MetadataNameResolver.ParseDbNames(dbnChunks);
                if (guidMap.Count == 0) return null;

                var cfgRaw = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                string tmpSql = Path.Combine(Path.GetTempPath(), "pg_cfg_" + Guid.NewGuid().ToString("N") + ".sql");
                try
                {
                    var sbSql = new StringBuilder();
                    var guids = guidMap.Keys.ToList();
                    for (int i = 0; i < guids.Count; i += 500)
                    {
                        var batch = guids.Skip(i).Take(500).Select(g => "'" + g.Replace("'", "") + "'");
                        sbSql.AppendFormat("SELECT lower(filename), encode(binarydata, 'base64') FROM config WHERE lower(filename) IN ({0}) ORDER BY filename, partno;\n",
                            string.Join(",", batch));
                    }
                    File.WriteAllText(tmpSql, sbSql.ToString(), new UTF8Encoding(false));

                    var psi = new ProcessStartInfo
                    {
                        FileName = psqlPath,
                        Arguments = string.Format("-h \"{0}\" -p {1} -U \"{2}\" -d \"{3}\" -X -q -t -A -F \"|\" -f \"{4}\"",
                            host, port, user, db, tmpSql),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    psi.EnvironmentVariables["PGCLIENTENCODING"] = "UTF8";
                    if (!string.IsNullOrEmpty(password)) psi.EnvironmentVariables["PGPASSWORD"] = password;

                    var sbOut = new StringBuilder();
                    using (var proc = new Process { StartInfo = psi })
                    {
                        proc.OutputDataReceived += (s, e) => { if (e.Data != null) sbOut.AppendLine(e.Data); };
                        proc.Start();
                        proc.BeginOutputReadLine();
                        proc.WaitForExit();
                    }

                    var cfgStreams = new Dictionary<string, MemoryStream>(StringComparer.OrdinalIgnoreCase);
                    foreach (var raw in sbOut.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var p = raw.Split('|');
                        if (p.Length < 2) continue;
                        string fn = p[0].Trim().ToLowerInvariant();
                        byte[] chunk = Convert.FromBase64String(p[1].Trim());
                        MemoryStream ms;
                        if (!cfgStreams.TryGetValue(fn, out ms)) { ms = new MemoryStream(); cfgStreams[fn] = ms; }
                        ms.Write(chunk, 0, chunk.Length);
                    }
                    foreach (var kv in cfgStreams) cfgRaw[kv.Key] = kv.Value.ToArray();
                }
                finally
                {
                    try { if (File.Exists(tmpSql)) File.Delete(tmpSql); } catch { }
                }

                return MetadataNameResolver.BuildMetaMap(guidMap, cfgRaw);
            }
            catch
            {
                return null;
            }
        }

        public static Task<int> RunSqlAsync(string psqlPath, string host, int port, string user, string password, string db, string sql, Action<string> onLine, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    FileName = psqlPath,
                    Arguments = string.Format("-h \"{0}\" -p {1} -U \"{2}\" -d \"{3}\" -X -c \"{4}\"",
                        host, port, user, db, sql.Replace("\"", "\\\"")),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                psi.EnvironmentVariables["PGCLIENTENCODING"] = "UTF8";
                if (!string.IsNullOrEmpty(password))
                    psi.EnvironmentVariables["PGPASSWORD"] = password;

                using (var proc = new Process { StartInfo = psi })
                {
                    proc.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) onLine(e.Data); };
                    proc.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) onLine(e.Data); };
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    while (!proc.WaitForExit(200))
                    {
                        if (ct.IsCancellationRequested)
                        {
                            try { proc.Kill(); } catch { }
                            ct.ThrowIfCancellationRequested();
                        }
                    }
                    proc.WaitForExit();
                    return proc.ExitCode;
                }
            }, ct);
        }
    }

    public static class MsSqlHelper
    {
        public static string BuildConnStr(string server, int port, bool useWinAuth, string user, string password, string db)
        {
            string ds = server.Trim();
            if (port > 0 && port != 1433 && !ds.Contains(",") && !ds.Contains("\\"))
                ds = ds + "," + port;

            var b = new SqlConnectionStringBuilder
            {
                DataSource = ds,
                InitialCatalog = string.IsNullOrEmpty(db) ? "master" : db,
                IntegratedSecurity = useWinAuth,
                ConnectTimeout = 8,
                TrustServerCertificate = true
            };
            if (!useWinAuth)
            {
                b.UserID = user ?? "";
                b.Password = password ?? "";
            }
            return b.ConnectionString;
        }

        public static List<ServerDbInfo> GetDatabases(string server, int port, bool useWinAuth, string user, string password, out string error)
        {
            error = null;
            var list = new List<ServerDbInfo>();
            try
            {
                using (var conn = new SqlConnection(BuildConnStr(server, port, useWinAuth, user, password, "master")))
                {
                    conn.Open();
                    string sql = @"
SELECT d.name,
       SUM(CASE WHEN mf.type = 0 THEN CAST(mf.size AS BIGINT) * 8192 ELSE 0 END) AS data_bytes,
       SUM(CASE WHEN mf.type = 1 THEN CAST(mf.size AS BIGINT) * 8192 ELSE 0 END) AS log_bytes,
       d.recovery_model_desc
FROM sys.databases d
JOIN sys.master_files mf ON d.database_id = mf.database_id
WHERE d.database_id > 4
GROUP BY d.name, d.recovery_model_desc
ORDER BY SUM(CAST(mf.size AS BIGINT)) DESC;";
                    using (var cmd = new SqlCommand(sql, conn))
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            long dataB = Convert.ToInt64(r[1]);
                            long logB = Convert.ToInt64(r[2]);
                            string rec = r[3] != DBNull.Value ? r[3].ToString() : "";
                            list.Add(new ServerDbInfo
                            {
                                Name = r[0].ToString(),
                                DataBytes = dataB,
                                LogBytes = logB,
                                TotalBytes = dataB + logB,
                                ExtraInfo = rec
                            });
                        }
                    }
                }
                return list;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        public static List<ServerTableInfo> AnalyzeDatabase(string server, int port, bool useWinAuth, string user, string password, string db, out string error)
        {
            error = null;
            var list = new List<ServerTableInfo>();
            try
            {
                using (var conn = new SqlConnection(BuildConnStr(server, port, useWinAuth, user, password, db)))
                {
                    conn.Open();
                    string sql = @"
SELECT t.name,
       SUM(CASE WHEN i.index_id IN (0,1) AND a.type = 1 THEN a.used_pages ELSE 0 END) * 8192,
       SUM(CASE WHEN a.type IN (2,3) THEN a.used_pages ELSE 0 END) * 8192,
       SUM(CASE WHEN i.index_id > 1 AND a.type = 1 THEN a.used_pages ELSE 0 END) * 8192,
       SUM(a.total_pages) * 8192,
       MAX(CASE WHEN i.index_id IN (0,1) THEN p.rows ELSE 0 END),
       SUM(a.total_pages - a.used_pages) * 8192
FROM sys.tables t
JOIN sys.indexes i ON t.object_id = i.object_id
JOIN sys.partitions p ON i.object_id = p.object_id AND i.index_id = p.index_id
JOIN sys.allocation_units a ON p.partition_id = a.container_id
GROUP BY t.name
ORDER BY SUM(a.total_pages) DESC;";
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.CommandTimeout = 120;
                        using (var r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                string name = r[0].ToString();
                                long dataB = Convert.ToInt64(r[1]);
                                long lobB = Convert.ToInt64(r[2]);
                                long idxB = Convert.ToInt64(r[3]);
                                long totB = Convert.ToInt64(r[4]);
                                long rows = Convert.ToInt64(r[5]);
                                long unusedB = Convert.ToInt64(r[6]);

                                double unusedMB = unusedB / (1024.0 * 1024.0);
                                list.Add(new ServerTableInfo
                                {
                                    TableName = name,
                                    DataBytes = dataB,
                                    BlobBytes = lobB,
                                    IndexBytes = idxB,
                                    TotalBytes = totB,
                                    Rows = rows,
                                    BloatInfo = unusedMB >= 1.0 ? string.Format("{0:N1} МБ пусто", unusedMB) : "0",
                                    IsHighBloat = unusedMB > 200.0
                                });
                            }
                        }
                    }

                    var metaMap = TryLoadMetaMapMsSql(conn);
                    foreach (var t in list)
                    {
                        string friendly, metaName;
                        bool isChngR;
                        MetadataNameResolver.ResolveTableName(t.TableName, metaMap, out friendly, out metaName, out isChngR);
                        string cat, desc;
                        bool cln;
                        MetadataNameResolver.ClassifyTable(t.TableName, friendly, metaName, isChngR, t.BlobBytes, out cat, out desc, out cln);
                        t.FriendlyName = friendly;
                        t.Category = cat;
                        t.Description = desc;
                        t.IsCleanupCandidate = cln;
                    }
                }
                return list;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        private static Dictionary<string, ResolvedMeta> TryLoadMetaMapMsSql(SqlConnection conn)
        {
            try
            {
                var byFile = new Dictionary<string, MemoryStream>(StringComparer.OrdinalIgnoreCase);
                using (var cmd = new SqlCommand("SELECT LOWER(FileName), BinaryData FROM Params WHERE LOWER(FileName) = 'dbnames' OR LOWER(FileName) LIKE 'dbnames-ext-%' ORDER BY FileName, PartNo;", conn))
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        string fn = r[0].ToString();
                        byte[] chunk = r[1] as byte[];
                        if (chunk == null) continue;
                        MemoryStream ms;
                        if (!byFile.TryGetValue(fn, out ms)) { ms = new MemoryStream(); byFile[fn] = ms; }
                        ms.Write(chunk, 0, chunk.Length);
                    }
                }

                var guidMap = MetadataNameResolver.ParseDbNames(byFile.Values.Select(m => m.ToArray()));
                if (guidMap.Count == 0) return null;

                var cfgStreams = new Dictionary<string, MemoryStream>(StringComparer.OrdinalIgnoreCase);
                var guids = guidMap.Keys.ToList();
                for (int i = 0; i < guids.Count; i += 400)
                {
                    var batch = guids.Skip(i).Take(400).Select(g => "'" + g.Replace("'", "") + "'");
                    string sqlCfg = string.Format("SELECT LOWER(FileName), BinaryData FROM Config WHERE LOWER(FileName) IN ({0}) ORDER BY FileName, PartNo;", string.Join(",", batch));
                    using (var cmd = new SqlCommand(sqlCfg, conn))
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            string fn = r[0].ToString().ToLowerInvariant();
                            byte[] chunk = r[1] as byte[];
                            if (chunk == null) continue;
                            MemoryStream ms;
                            if (!cfgStreams.TryGetValue(fn, out ms)) { ms = new MemoryStream(); cfgStreams[fn] = ms; }
                            ms.Write(chunk, 0, chunk.Length);
                        }
                    }
                }

                var cfgRaw = cfgStreams.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
                return MetadataNameResolver.BuildMetaMap(guidMap, cfgRaw);
            }
            catch
            {
                return null;
            }
        }

        public static Task<int> RunSqlAsync(string server, int port, bool useWinAuth, string user, string password, string db, string sql, Action<string> onLine, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                using (var conn = new SqlConnection(BuildConnStr(server, port, useWinAuth, user, password, db)))
                {
                    conn.InfoMessage += (s, e) => { if (!string.IsNullOrEmpty(e.Message)) onLine(e.Message); };
                    conn.Open();
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.CommandTimeout = 0;
                        using (ct.Register(() => { try { cmd.Cancel(); } catch { } }))
                        {
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                return 0;
            }, ct);
        }
    }

    public class CredentialsDialog : Form
    {
        private TextBox txtUser;
        private TextBox txtPass;
        public string EnteredUser { get { return txtUser.Text.Trim(); } }
        public string EnteredPassword { get { return txtPass.Text; } }

        public CredentialsDialog(string dbKind, string server, string defaultUser, string errorHint)
        {
            Text = "Вход в " + dbKind + " (" + server + ")";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Size = new Size(440, 240);
            Font = new Font("Segoe UI", 9.5f);

            var lblHint = new Label
            {
                Text = string.IsNullOrEmpty(errorHint)
                    ? "Введите логин и пароль для подключения к СУБД:"
                    : "Автоматический вход от текущего пользователя Windows не удался:\n" + errorHint,
                Location = new Point(14, 12),
                Size = new Size(398, 56),
                ForeColor = string.IsNullOrEmpty(errorHint) ? Color.FromArgb(51, 65, 85) : Color.FromArgb(180, 83, 9)
            };

            var lblU = new Label { Text = "Логин:", Location = new Point(14, 78), AutoSize = true };
            txtUser = new TextBox { Text = defaultUser ?? "", Location = new Point(90, 75), Size = new Size(320, 25) };

            var lblP = new Label { Text = "Пароль:", Location = new Point(14, 114), AutoSize = true };
            txtPass = new TextBox { Location = new Point(90, 111), Size = new Size(320, 25), UseSystemPasswordChar = true };

            var btnOk = new Button
            {
                Text = "Войти",
                DialogResult = DialogResult.OK,
                Location = new Point(236, 155),
                Size = new Size(84, 30),
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            var btnCancel = new Button
            {
                Text = "Отмена",
                DialogResult = DialogResult.Cancel,
                Location = new Point(326, 155),
                Size = new Size(84, 30)
            };

            AcceptButton = btnOk;
            CancelButton = btnCancel;
            Controls.AddRange(new Control[] { lblHint, lblU, txtUser, lblP, txtPass, btnOk, btnCancel });

            Shown += (s, e) =>
            {
                if (!string.IsNullOrEmpty(txtUser.Text)) txtPass.Focus();
                else txtUser.Focus();
            };
        }
    }

    public class OneCdHeader
    {
        public bool Valid;
        public string Error;
        public string FormatVersion;
        public int Ver1, Ver2, Ver3;
        public int PageSizeBytes;
        public int PageSizeKB { get { return PageSizeBytes / 1024; } }
        public int MaxTableSizeGB { get { return PageSizeKB; } }
        public double CriticalTableSizeGB { get { return Math.Round(MaxTableSizeGB * 0.8, 1); } }
        public int MaxFileSizeTB { get { return PageSizeKB * 4; } }
        public long FileSizeBytes;
        public double FileSizeGB { get { return FileSizeBytes / (1024.0 * 1024.0 * 1024.0); } }
        public double FileSizeMB { get { return FileSizeBytes / (1024.0 * 1024.0); } }
        public uint PagesCount;
        public bool IsLockedByOtherProcess;
        public bool Is838Format { get { return Ver1 > 8 || (Ver1 == 8 && Ver2 > 3) || (Ver1 == 8 && Ver2 == 3 && Ver3 >= 8); } }

        public static OneCdHeader Read(string path)
        {
            var res = new OneCdHeader();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                res.Error = "Файл 1Cv8.1CD не найден";
                return res;
            }

            try
            {
                var fi = new FileInfo(path);
                res.FileSizeBytes = fi.Length;

                try
                {
                    using (var testLock = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        res.IsLockedByOtherProcess = false;
                }
                catch (IOException)
                {
                    res.IsLockedByOtherProcess = true;
                }

                byte[] buf = new byte[36];
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int read = fs.Read(buf, 0, buf.Length);
                    if (read < 16)
                    {
                        res.Error = "Файл слишком мал, не похож на 1CD";
                        return res;
                    }
                }

                string sig = Encoding.ASCII.GetString(buf, 0, 8);
                if (sig != "1CDBMSV8")
                {
                    res.Error = "Неверная сигнатура файла (ожидалось 1CDBMSV8)";
                    return res;
                }

                res.Ver1 = buf[8];
                res.Ver2 = buf[9];
                res.Ver3 = buf[10];
                res.FormatVersion = string.Format("{0}.{1}.{2}", res.Ver1, res.Ver2, res.Ver3);
                res.PagesCount = BitConverter.ToUInt32(buf, 12);

                int pageBytes = 4096;
                if (res.Is838Format)
                {
                    int rawPage20 = BitConverter.ToInt32(buf, 20);
                    int rawPage32 = BitConverter.ToInt32(buf, 32);
                    if (rawPage20 == 4096 || rawPage20 == 8192 || rawPage20 == 16384 || rawPage20 == 32768 || rawPage20 == 65536)
                        pageBytes = rawPage20;
                    else if (rawPage32 == 4096 || rawPage32 == 8192 || rawPage32 == 16384 || rawPage32 == 32768 || rawPage32 == 65536)
                        pageBytes = rawPage32;
                }
                res.PageSizeBytes = pageBytes;
                res.Valid = true;
            }
            catch (Exception ex)
            {
                res.Error = ex.Message;
            }
            return res;
        }
    }

    public class TableSizeInfo
    {
        public string TableName;
        public string FriendlyName;
        public string Category;
        public string Description;
        public long DataBytes;
        public long BlobBytes;
        public long IndexBytes;
        public long TotalBytes { get { return DataBytes + BlobBytes + IndexBytes; } }
        public long MaxPartBytes { get { return Math.Max(DataBytes, Math.Max(BlobBytes, IndexBytes)); } }
        public double DataMB { get { return DataBytes / (1024.0 * 1024.0); } }
        public double BlobMB { get { return BlobBytes / (1024.0 * 1024.0); } }
        public double IndexMB { get { return IndexBytes / (1024.0 * 1024.0); } }
        public double TotalMB { get { return TotalBytes / (1024.0 * 1024.0); } }
        public double LimitPercent;
        public bool IsCleanupCandidate;
    }

    public class OneCdAnalysisResult
    {
        public OneCdHeader Header;
        public List<TableSizeInfo> Tables = new List<TableSizeInfo>();
        public long TotalTablesBytes;
        public double TotalTablesMB { get { return TotalTablesBytes / (1024.0 * 1024.0); } }
        public double TotalTablesGB { get { return TotalTablesBytes / (1024.0 * 1024.0 * 1024.0); } }
        public long FreeOrOverheadBytes { get { return Header != null ? Math.Max(0L, Header.FileSizeBytes - TotalTablesBytes) : 0L; } }
        public double FreeOrOverheadGB { get { return FreeOrOverheadBytes / (1024.0 * 1024.0 * 1024.0); } }
        public int ResolvedNamesCount;
        public string Error;
    }

    public static class OneCdAnalyzer
    {
        private class TableRawMeta
        {
            public TableSizeInfo Info;
            public string DefText;
            public long DataPage;
            public long BlobPage;
        }

        public static OneCdAnalysisResult Analyze(string path)
        {
            var result = new OneCdAnalysisResult();
            result.Header = OneCdHeader.Read(path);
            if (!result.Header.Valid)
            {
                result.Error = result.Header.Error;
                return result;
            }

            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    List<TableRawMeta> rawList = result.Header.Is838Format
                        ? Analyze838(fs, result)
                        : Analyze8214(fs, result);

                    if (rawList != null)
                    {
                        var metaMap = TryLoadMetaMap1CD(fs, result.Header.Is838Format, result.Header.PageSizeBytes, rawList);
                        int resolved = 0;
                        foreach (var rm in rawList)
                        {
                            var t = rm.Info;
                            string friendly, metaName;
                            bool isChngR;
                            MetadataNameResolver.ResolveTableName(t.TableName, metaMap, out friendly, out metaName, out isChngR);
                            if (!string.IsNullOrEmpty(metaName)) resolved++;

                            string cat, desc;
                            bool cln;
                            MetadataNameResolver.ClassifyTable(t.TableName, friendly, metaName, isChngR, t.BlobBytes, out cat, out desc, out cln);
                            t.FriendlyName = friendly;
                            t.Category = cat;
                            t.Description = desc;
                            t.IsCleanupCandidate = cln;
                            result.Tables.Add(t);
                        }
                        result.ResolvedNamesCount = resolved;
                    }
                }

                long limitBytes = (long)result.Header.MaxTableSizeGB * 1024L * 1024L * 1024L;
                long sum = 0;
                foreach (var t in result.Tables)
                {
                    sum += t.TotalBytes;
                    if (limitBytes > 0)
                        t.LimitPercent = (t.MaxPartBytes * 100.0) / limitBytes;
                }
                result.TotalTablesBytes = sum;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }
            return result;
        }

        private static byte[] ReadPage(FileStream fs, long pageNum, int pageSize)
        {
            byte[] buf = new byte[pageSize];
            long offset = pageNum * (long)pageSize;
            if (offset < 0 || offset >= fs.Length) return buf;
            fs.Seek(offset, SeekOrigin.Begin);
            int total = 0;
            while (total < pageSize)
            {
                int r = fs.Read(buf, total, pageSize - total);
                if (r <= 0) break;
                total += r;
            }
            return buf;
        }

        // === Формат 8.2.14 (страница 4096, сигнатура объекта "1CDBOBV8") ===
        private static List<TableRawMeta> Analyze8214(FileStream fs, OneCdAnalysisResult result)
        {
            const int pageSize = 4096;
            long rootLen;
            byte[] rootData = ReadObject8214(fs, 2, pageSize, out rootLen);
            if (rootData == null || rootData.Length < 36)
            {
                result.Error = "Не удалось прочитать корневой объект 8.2.14 (страница 2).";
                return null;
            }

            int numTables = BitConverter.ToInt32(rootData, 32);
            if (numTables < 0 || numTables > 50000 || 36 + numTables * 4 > rootData.Length)
            {
                result.Error = "Некорректное число таблиц в корне 8.2.14: " + numTables;
                return null;
            }

            var list = new List<TableRawMeta>();
            for (int i = 0; i < numTables; i++)
            {
                int tblPage = BitConverter.ToInt32(rootData, 36 + i * 4);
                if (tblPage <= 0) continue;

                long defLen;
                byte[] defBytes = ReadObject8214(fs, tblPage, pageSize, out defLen);
                if (defBytes == null || defBytes.Length == 0) continue;

                int actualLen = (int)Math.Min(defLen, defBytes.Length);
                string defText = Encoding.Unicode.GetString(defBytes, 0, actualLen);
                var rm = ParseTableDefAndSizes(defText, p => GetObjectSize8214(fs, p, pageSize));
                if (rm != null)
                    list.Add(rm);
            }
            return list;
        }

        private static List<int> GetObjectPages8214(FileStream fs, long headerPage, int pageSize, out long length)
        {
            length = 0;
            if (headerPage <= 0) return null;
            byte[] hdr = ReadPage(fs, headerPage, pageSize);
            if (Encoding.ASCII.GetString(hdr, 0, 8) != "1CDBOBV8")
                return null;

            length = BitConverter.ToUInt32(hdr, 8);
            var dataPages = new List<int>();

            int idx = 24;
            while (idx <= pageSize - 4)
            {
                int allocPage = BitConverter.ToInt32(hdr, idx);
                if (allocPage == 0) break;
                idx += 4;

                byte[] allocBuf = ReadPage(fs, allocPage, pageSize);
                int cnt = BitConverter.ToInt32(allocBuf, 0);
                int maxSlots = Math.Min(cnt, (pageSize - 4) / 4);
                for (int j = 0; j < maxSlots; j++)
                {
                    int dp = BitConverter.ToInt32(allocBuf, 4 + j * 4);
                    if (dp == 0) break;
                    dataPages.Add(dp);
                }
            }
            return dataPages;
        }

        private static byte[] ReadObject8214(FileStream fs, long headerPage, int pageSize, out long length)
        {
            var dataPages = GetObjectPages8214(fs, headerPage, pageSize, out length);
            if (dataPages == null) return null;
            using (var ms = new MemoryStream())
            {
                foreach (int dp in dataPages)
                {
                    byte[] pb = ReadPage(fs, dp, pageSize);
                    ms.Write(pb, 0, pb.Length);
                }
                return ms.ToArray();
            }
        }

        private static long GetObjectSize8214(FileStream fs, long headerPage, int pageSize)
        {
            if (headerPage <= 0) return 0;
            byte[] buf = new byte[16];
            long offset = headerPage * (long)pageSize;
            if (offset < 0 || offset + 16 > fs.Length) return 0;
            fs.Seek(offset, SeekOrigin.Begin);
            if (fs.Read(buf, 0, 16) < 12) return 0;
            if (Encoding.ASCII.GetString(buf, 0, 8) != "1CDBOBV8") return 0;
            return BitConverter.ToUInt32(buf, 8);
        }

        // === Формат 8.3.8 (страница 4..64 КБ, object_type = 0xFD1C или 0x01FD1C) ===
        private static List<TableRawMeta> Analyze838(FileStream fs, OneCdAnalysisResult result)
        {
            int pageSize = result.Header.PageSizeBytes;
            long rootLen;
            byte[] rootBlobBytes = ReadObjectData838(fs, 2, pageSize, out rootLen);
            if (rootBlobBytes == null || rootBlobBytes.Length == 0)
            {
                result.Error = "Не удалось прочитать корневой объект 8.3.8 (страница 2).";
                return null;
            }

            byte[] rootCatalog = ReadBlobChain838(rootBlobBytes, 1);
            if (rootCatalog == null || rootCatalog.Length < 36)
            {
                result.Error = "Не удалось прочитать каталог таблиц из корневого BLOB 8.3.8.";
                return null;
            }

            int numTables = BitConverter.ToInt32(rootCatalog, 32);
            if (numTables < 0 || numTables > 50000 || 36 + numTables * 4 > rootCatalog.Length)
            {
                result.Error = "Некорректное число таблиц в каталоге 8.3.8: " + numTables;
                return null;
            }

            var list = new List<TableRawMeta>();
            for (int i = 0; i < numTables; i++)
            {
                int blobIdx = BitConverter.ToInt32(rootCatalog, 36 + i * 4);
                if (blobIdx <= 0) continue;

                byte[] defBytes = ReadBlobChain838(rootBlobBytes, blobIdx);
                if (defBytes == null || defBytes.Length == 0) continue;

                string defText = Encoding.UTF8.GetString(defBytes);
                var rm = ParseTableDefAndSizes(defText, p => GetObjectSize838(fs, p, pageSize));
                if (rm != null)
                    list.Add(rm);
            }
            return list;
        }

        private static List<int> GetObjectPages838(FileStream fs, long headerPage, int pageSize, out long length)
        {
            length = 0;
            if (headerPage <= 0) return null;
            byte[] hdr = ReadPage(fs, headerPage, pageSize);
            int objType = BitConverter.ToInt32(hdr, 0);
            if (objType != 0x0000FD1C && objType != 0x0001FD1C)
                return null;

            length = BitConverter.ToInt64(hdr, 16);
            var dataPages = new List<int>();

            int idx = 24;
            while (idx <= pageSize - 4)
            {
                int p = BitConverter.ToInt32(hdr, idx);
                if (p == 0) break;
                idx += 4;

                if (objType == 0x0000FD1C)
                {
                    dataPages.Add(p);
                }
                else
                {
                    byte[] allocBuf = ReadPage(fs, p, pageSize);
                    for (int off = 0; off <= pageSize - 4; off += 4)
                    {
                        int dp = BitConverter.ToInt32(allocBuf, off);
                        if (dp == 0) break;
                        dataPages.Add(dp);
                    }
                }
            }
            return dataPages;
        }

        private static byte[] ReadObjectData838(FileStream fs, long headerPage, int pageSize, out long length)
        {
            var dataPages = GetObjectPages838(fs, headerPage, pageSize, out length);
            if (dataPages == null) return null;
            using (var ms = new MemoryStream())
            {
                foreach (int dp in dataPages)
                {
                    byte[] pb = ReadPage(fs, dp, pageSize);
                    ms.Write(pb, 0, pb.Length);
                }
                return ms.ToArray();
            }
        }

        private static byte[] ReadBlobChain838(byte[] blobStorage, int startBlock)
        {
            if (startBlock <= 0 || blobStorage == null) return null;
            using (var ms = new MemoryStream())
            {
                int cur = startBlock;
                int guard = 0;
                while (cur > 0 && guard++ < 100000)
                {
                    long pos = (long)cur * 256L;
                    if (pos < 0 || pos + 6 > blobStorage.Length) break;

                    int nextBlock = BitConverter.ToInt32(blobStorage, (int)pos);
                    int chunkLen = BitConverter.ToUInt16(blobStorage, (int)pos + 4);
                    if (chunkLen > 250 || pos + 6 + chunkLen > blobStorage.Length) break;

                    ms.Write(blobStorage, (int)pos + 6, chunkLen);
                    cur = nextBlock;
                }
                return ms.ToArray();
            }
        }

        private static long GetObjectSize838(FileStream fs, long headerPage, int pageSize)
        {
            if (headerPage <= 0) return 0;
            byte[] buf = new byte[24];
            long offset = headerPage * (long)pageSize;
            if (offset < 0 || offset + 24 > fs.Length) return 0;
            fs.Seek(offset, SeekOrigin.Begin);
            if (fs.Read(buf, 0, 24) < 24) return 0;
            int objType = BitConverter.ToInt32(buf, 0);
            if (objType != 0x0000FD1C && objType != 0x0001FD1C) return 0;
            long len = BitConverter.ToInt64(buf, 16);
            return len > 0 ? len : 0;
        }

        private static TableRawMeta ParseTableDefAndSizes(string defText, Func<long, long> getObjSize)
        {
            var mName = Regex.Match(defText, @"^\s*\{\s*""([^""]+)""");
            if (!mName.Success) return null;

            string tableName = mName.Groups[1].Value.Trim();
            long dataPage = 0, blobPage = 0, indexPage = 0;

            var mFiles = Regex.Match(defText, @"\{""Files""\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\}");
            if (mFiles.Success)
            {
                long.TryParse(mFiles.Groups[1].Value, out dataPage);
                long.TryParse(mFiles.Groups[2].Value, out blobPage);
                long.TryParse(mFiles.Groups[3].Value, out indexPage);
            }

            long dataSize = getObjSize(dataPage);
            long blobSize = getObjSize(blobPage);
            long indexSize = getObjSize(indexPage);

            return new TableRawMeta
            {
                Info = new TableSizeInfo
                {
                    TableName = tableName,
                    DataBytes = dataSize,
                    BlobBytes = blobSize,
                    IndexBytes = indexSize
                },
                DefText = defText,
                DataPage = dataPage,
                BlobPage = blobPage
            };
        }

        // === Чтение PARAMS.DBNames + CONFIG для расшифровки понятных имён 1С ===
        private static Dictionary<string, ResolvedMeta> TryLoadMetaMap1CD(
            FileStream fs,
            bool is838,
            int pageSize,
            List<TableRawMeta> rawList)
        {
            try
            {
                TableRawMeta paramsTbl = rawList.FirstOrDefault(x => x.Info.TableName.Equals("PARAMS", StringComparison.OrdinalIgnoreCase));
                TableRawMeta configTbl = rawList.FirstOrDefault(x => x.Info.TableName.Equals("CONFIG", StringComparison.OrdinalIgnoreCase));
                if (paramsTbl == null || configTbl == null) return null;

                var dbnFiles = ReadNamedFilesFrom1CD(fs, is838, pageSize, paramsTbl,
                    fn => fn.Equals("dbnames", StringComparison.OrdinalIgnoreCase) || fn.StartsWith("dbnames-ext-", StringComparison.OrdinalIgnoreCase));
                if (dbnFiles.Count == 0) return null;

                var guidMap = MetadataNameResolver.ParseDbNames(dbnFiles.Values);
                if (guidMap.Count == 0) return null;

                var cfgFiles = ReadNamedFilesFrom1CD(fs, is838, pageSize, configTbl,
                    fn => guidMap.ContainsKey(fn));
                if (cfgFiles.Count == 0) return null;

                return MetadataNameResolver.BuildMetaMap(guidMap, cfgFiles);
            }
            catch
            {
                return null;
            }
        }

        private class TableSchemaOffsets
        {
            public int RowSize;
            public int FileNameOffset = -1;
            public int FileNameMaxLen = 128;
            public int BinaryDataOffset = -1;
            public int PartNoOffset = -1;
            public int PartNoSize = 6;
        }

        private static TableSchemaOffsets ParseFileTableOffsets(string defText)
        {
            var mFields = Regex.Match(defText, @"\{""Fields""([\s\S]*?)\}\s*,\s*\{""Indexes""");
            string block = mFields.Success ? mFields.Groups[1].Value : defText;

            var s = new TableSchemaOffsets();
            int pos = 1; // 1 байт IsDeleted
            var rx = new Regex(@"\{\s*""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)");
            foreach (Match m in rx.Matches(block))
            {
                string fName = m.Groups[1].Value.ToUpperInvariant();
                string fType = m.Groups[2].Value.ToUpperInvariant();
                int canNull = int.Parse(m.Groups[3].Value);
                int fLen = int.Parse(m.Groups[4].Value);

                int fSize = canNull;
                if (fType == "B") fSize += fLen;
                else if (fType == "L") fSize += 1;
                else if (fType == "N") fSize += (fLen + 2) / 2;
                else if (fType == "NC") fSize += fLen * 2;
                else if (fType == "NVC") fSize += fLen * 2 + 2;
                else if (fType == "RV") fSize += 16;
                else if (fType == "I" || fType == "T" || fType == "NT") fSize += 8;
                else if (fType == "DT") fSize += 7;

                if (fName == "FILENAME") { s.FileNameOffset = pos + canNull; s.FileNameMaxLen = fLen; }
                else if (fName == "BINARYDATA") { s.BinaryDataOffset = pos + canNull; }
                else if (fName == "PARTNO") { s.PartNoOffset = pos + canNull; s.PartNoSize = fSize - canNull; }

                pos += fSize;
            }
            s.RowSize = pos;
            return (s.FileNameOffset > 0 && s.BinaryDataOffset > 0 && s.RowSize > 20) ? s : null;
        }

        private static long DecodeBcdNumber(byte[] buf, int offset, int size)
        {
            if (offset < 0 || offset + size > buf.Length) return 0;
            long val = 0;
            for (int i = 0; i < size; i++)
            {
                int b = buf[offset + i];
                int hi = (b >> 4) & 0x0F;
                int lo = b & 0x0F;
                if (i == 0)
                {
                    if (lo <= 9) val = val * 10 + lo;
                }
                else
                {
                    if (hi <= 9) val = val * 10 + hi;
                    if (lo <= 9) val = val * 10 + lo;
                }
            }
            return val;
        }

        private static Dictionary<string, byte[]> ReadNamedFilesFrom1CD(
            FileStream fs,
            bool is838,
            int pageSize,
            TableRawMeta tbl,
            Func<string, bool> nameFilter)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var schema = ParseFileTableOffsets(tbl.DefText);
            if (schema == null || tbl.DataPage <= 0 || tbl.BlobPage <= 0) return result;

            long dataLen, blobLen;
            byte[] dataBytes = is838
                ? ReadObjectData838(fs, tbl.DataPage, pageSize, out dataLen)
                : ReadObject8214(fs, tbl.DataPage, pageSize, out dataLen);
            List<int> blobPages = is838
                ? GetObjectPages838(fs, tbl.BlobPage, pageSize, out blobLen)
                : GetObjectPages8214(fs, tbl.BlobPage, pageSize, out blobLen);

            if (dataBytes == null || blobPages == null || blobPages.Count == 0) return result;

            long actualDataBytes = dataLen > 0 ? Math.Min(dataLen, dataBytes.Length) : dataBytes.Length;
            var partsMap = new Dictionary<string, List<KeyValuePair<long, byte[]>>>(StringComparer.OrdinalIgnoreCase);
            byte[] blockBuf = new byte[256];

            for (long rowPos = schema.RowSize; rowPos + schema.RowSize <= actualDataBytes; rowPos += schema.RowSize)
            {
                int rp = (int)rowPos;
                if (dataBytes[rp] != 0) continue; // IsDeleted

                int strLen = BitConverter.ToUInt16(dataBytes, rp + schema.FileNameOffset);
                if (strLen <= 0 || strLen > schema.FileNameMaxLen) continue;
                int strBytePos = rp + schema.FileNameOffset + 2;
                if (strBytePos + strLen * 2 > dataBytes.Length) continue;

                string fname = Encoding.Unicode.GetString(dataBytes, strBytePos, strLen * 2).Trim();
                if (string.IsNullOrEmpty(fname) || !nameFilter(fname)) continue;

                int blobIdx = BitConverter.ToInt32(dataBytes, rp + schema.BinaryDataOffset);
                int blobSize = BitConverter.ToInt32(dataBytes, rp + schema.BinaryDataOffset + 4);
                long partNo = schema.PartNoOffset > 0 ? DecodeBcdNumber(dataBytes, rp + schema.PartNoOffset, schema.PartNoSize) : 0;

                byte[] payload = (blobIdx > 0 && blobSize > 0)
                    ? ReadBlobDirect(fs, blobPages, pageSize, blobIdx, blobSize, blockBuf)
                    : new byte[0];

                List<KeyValuePair<long, byte[]>> lst;
                if (!partsMap.TryGetValue(fname, out lst))
                {
                    lst = new List<KeyValuePair<long, byte[]>>();
                    partsMap[fname] = lst;
                }
                lst.Add(new KeyValuePair<long, byte[]>(partNo, payload));
            }

            foreach (var kv in partsMap)
            {
                if (kv.Value.Count == 1)
                {
                    result[kv.Key.ToLowerInvariant()] = kv.Value[0].Value;
                }
                else
                {
                    using (var ms = new MemoryStream())
                    {
                        foreach (var p in kv.Value.OrderBy(x => x.Key))
                            ms.Write(p.Value, 0, p.Value.Length);
                        result[kv.Key.ToLowerInvariant()] = ms.ToArray();
                    }
                }
            }
            return result;
        }

        private static byte[] ReadBlobDirect(FileStream fs, List<int> blobPages, int pageSize, int startBlock, int exactSize, byte[] blockBuf)
        {
            if (startBlock <= 0 || exactSize <= 0 || exactSize > 64 * 1024 * 1024) return new byte[0];
            using (var ms = new MemoryStream(exactSize))
            {
                int cur = startBlock;
                int guard = 0;
                while (cur > 0 && ms.Length < exactSize && guard++ < 300000)
                {
                    long byteOffset = (long)cur * 256L;
                    int pageIdx = (int)(byteOffset / pageSize);
                    int offInPage = (int)(byteOffset % pageSize);
                    if (pageIdx < 0 || pageIdx >= blobPages.Count || offInPage + 6 > pageSize) break;

                    long fileOff = (long)blobPages[pageIdx] * (long)pageSize + offInPage;
                    fs.Seek(fileOff, SeekOrigin.Begin);
                    int r = fs.Read(blockBuf, 0, Math.Min(256, pageSize - offInPage));
                    if (r < 6) break;

                    int nextBlock = BitConverter.ToInt32(blockBuf, 0);
                    int chunkLen = BitConverter.ToUInt16(blockBuf, 4);
                    if (chunkLen > 250 || 6 + chunkLen > r) break;

                    int toWrite = (int)Math.Min(chunkLen, exactSize - ms.Length);
                    ms.Write(blockBuf, 6, toWrite);
                    cur = nextBlock;
                }
                return ms.ToArray();
            }
        }
    }

    public static class Runner
    {
        public static int RunToolSync(string exePath, string arguments, out string output)
        {
            var sb = new StringBuilder();
            Encoding oemEnc;
            try { oemEnc = Encoding.GetEncoding(866); } catch { oemEnc = Encoding.Default; }

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = oemEnc,
                StandardErrorEncoding = oemEnc
            };
            using (var proc = new Process { StartInfo = psi })
            {
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();
                output = sb.ToString().Trim();
                return proc.ExitCode;
            }
        }

        public static Task<int> RunToolAsync(string exePath, string arguments, Action<string> onLine, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                Encoding oemEnc;
                try { oemEnc = Encoding.GetEncoding(866); } catch { oemEnc = Encoding.Default; }

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = oemEnc,
                    StandardErrorEncoding = oemEnc
                };

                using (var proc = new Process { StartInfo = psi })
                {
                    proc.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) onLine(e.Data); };
                    proc.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) onLine("[ERR] " + e.Data); };
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    while (!proc.WaitForExit(200))
                    {
                        if (ct.IsCancellationRequested)
                        {
                            try { proc.Kill(); } catch { }
                            ct.ThrowIfCancellationRequested();
                        }
                    }
                    proc.WaitForExit();
                    return proc.ExitCode;
                }
            }, ct);
        }
    }

    public class MainForm : Form
    {
        private ComboBox cmbPlatform;
        private Button btnBrowsePlatform;
        private Button btnRefreshPlatforms;

        private ComboBox cmbKnownBases;
        private TextBox txtFilePath;
        private Button btnBrowseFile;
        private Button btnOpenFolder;

        private Panel pnlStatus;
        private Label lblStatusTitle;
        private Label lblStatusDetails;
        private Label lblDiskInfo;

        private TabControl tabControl;

        // Вкладка 1: Анализ
        private Button btnAnalyze;
        private Button btnExportCsv;
        private Button btnOpenEpfIn1C;
        private Button btnOpenDesigner;
        private TextBox txtTableFilter;
        private Label lblAnalyzeSummary;
        private DataGridView gridTables;
        private DataTable _tablesDt;

        // Вкладка 2: Конвертация
        private ComboBox cmbTargetFormat;
        private ComboBox cmbTargetPage;
        private Label lblTargetHint;
        private CheckBox chkBackup;
        private TextBox txtBackupDir;
        private Button btnBrowseBackupDir;
        private CheckBox chkRunChdbflBefore;
        private Button btnConvert;
        private Button btnCheckInfo;
        private Button btnRunChdbfl;
        private Button btnCancel;
        private ProgressBar progressBar;
        private Label lblProgress;
        private TextBox txtLog;

        private List<PlatformInfo> _platforms = new List<PlatformInfo>();
        private OneCdHeader _currentHeader;
        private OneCdAnalysisResult _lastAnalysis;
        private CancellationTokenSource _cts;
        private bool _isBusy;

        // Вкладка 3: Клиент-сервер (PostgreSQL / MS SQL)
        private ComboBox cmbSrvType;
        private ComboBox cmbPsql;
        private Button btnBrowsePsql;
        private Label lblPsqlHint;
        private TextBox txtSrvHost;
        private TextBox txtSrvPort;
        private Button btnSrvConnect;
        private Button btnSrvCreds;
        private Label lblSrvAuthStatus;
        private ComboBox cmbSrvDbs;
        private Button btnSrvAnalyze;
        private Button btnSrvMaintain;
        private Button btnSrvShrink;
        private Button btnSrvExportCsv;
        private ComboBox cmbServer1cBases;
        private Button btnSrvOpenEpf;
        private TextBox txtSrvFilter;
        private Label lblSrvSummary;
        private DataGridView gridSrvTables;
        private DataTable _srvDt;

        private List<PsqlInfo> _psqls = new List<PsqlInfo>();
        private bool _srvHasCustomCreds;
        private string _srvActiveUser;
        private string _srvActivePass;
        private string _srvAuthModeText;

        public MainForm(string initialPath)
        {
            Text = "1С Мастер БД — Анализ (1CD / PostgreSQL / MS SQL) и Конвертер (8.3 / 8.5)";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(960, 800);
            MinimumSize = new Size(860, 700);
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.FromArgb(248, 249, 251);
            AllowDrop = true;

            DragEnter += MainForm_DragEnter;
            DragDrop += MainForm_DragDrop;

            BuildUi();
            LoadPlatforms();
            LoadPsqls();
            LoadKnownBases();

            if (!string.IsNullOrEmpty(initialPath))
                SetSelectedPath(initialPath);
        }

        private static Button MakeBtn(string text, Color? back = null, bool bold = false)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 3, 8, 3),
                Margin = new Padding(0, 2, 6, 2),
                MinimumSize = new Size(0, 28)
            };
            if (back.HasValue)
            {
                b.BackColor = back.Value;
                b.ForeColor = Color.White;
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 0;
            }
            if (bold) b.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            return b;
        }

        private static Label MakeLbl(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, 6, 4)
            };
        }

        private void BuildUi()
        {
            Padding = new Padding(10);

            var rootLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4
            };
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // --- 1. Платформа 1С ---
            var grpPlat = new GroupBox
            {
                Text = "1. Платформа 1С (автоматически выбрана самая новая в системе: 8.5 / 8.3)",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 4, 8, 6),
                Margin = new Padding(0, 0, 0, 6)
            };
            var platRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1 };
            platRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            platRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            platRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            platRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            cmbPlatform = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 3, 6, 3) };
            btnBrowsePlatform = MakeBtn("Обзор...");
            btnBrowsePlatform.Click += BtnBrowsePlatform_Click;
            btnRefreshPlatforms = MakeBtn("Обновить");
            btnRefreshPlatforms.Click += (s, e) => LoadPlatforms();
            var btnLimitsHelp = MakeBtn("Лимиты форматов");
            btnLimitsHelp.BackColor = Color.FromArgb(239, 246, 255);
            btnLimitsHelp.Margin = new Padding(0, 2, 0, 2);
            btnLimitsHelp.Click += (s, e) => ShowLimitsDialog();

            platRow.Controls.Add(cmbPlatform, 0, 0);
            platRow.Controls.Add(btnBrowsePlatform, 1, 0);
            platRow.Controls.Add(btnRefreshPlatforms, 2, 0);
            platRow.Controls.Add(btnLimitsHelp, 3, 0);
            grpPlat.Controls.Add(platRow);

            // --- 2. База 1Cv8.1CD ---
            var grpFile = new GroupBox
            {
                Text = "2. Файл базы 1Cv8.1CD (список баз 1С, «Обзор» или перетащите мышкой)",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 4, 8, 6),
                Margin = new Padding(0, 0, 0, 6)
            };
            var fileTbl = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 2 };
            fileTbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fileTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fileTbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fileTbl.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            cmbKnownBases = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 3, 0, 4) };
            cmbKnownBases.SelectedIndexChanged += CmbKnownBases_SelectedIndexChanged;

            txtFilePath = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 6, 3) };
            txtFilePath.Leave += (s, e) => InspectCurrentFile();
            txtFilePath.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) InspectCurrentFile(); };

            btnBrowseFile = MakeBtn("Обзор...");
            btnBrowseFile.Click += BtnBrowseFile_Click;
            btnOpenFolder = MakeBtn("Папка");
            btnOpenFolder.Margin = new Padding(0, 2, 0, 2);
            btnOpenFolder.Click += BtnOpenFolder_Click;

            fileTbl.Controls.Add(MakeLbl("Из списка 1С:"), 0, 0);
            fileTbl.Controls.Add(cmbKnownBases, 1, 0);
            fileTbl.SetColumnSpan(cmbKnownBases, 3);
            fileTbl.Controls.Add(MakeLbl("Файл 1CD:"), 0, 1);
            fileTbl.Controls.Add(txtFilePath, 1, 1);
            fileTbl.Controls.Add(btnBrowseFile, 2, 1);
            fileTbl.Controls.Add(btnOpenFolder, 3, 1);
            grpFile.Controls.Add(fileTbl);

            // --- 3. Диагностика ---
            pnlStatus = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(10, 6, 10, 6),
                Margin = new Padding(0, 0, 0, 6)
            };
            var statusTbl = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 3 };
            statusTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            lblStatusTitle = new Label
            {
                Text = "Выберите файл 1Cv8.1CD — формат, размер страницы и лимит таблиц определятся сразу",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(45, 55, 72),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 2)
            };
            lblStatusDetails = new Label
            {
                Text = "Форматы 1CD: 8.2.14 (страница 4 КБ, макс. 1 таблица 4 ГБ) | 8.3.8 (страница 4/8/16/32/64 КБ → макс. таблица 4/8/16/32/64 ГБ).",
                ForeColor = Color.FromArgb(74, 85, 104),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 2)
            };
            lblDiskInfo = new Label
            {
                Text = "",
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0)
            };
            statusTbl.Controls.Add(lblStatusTitle, 0, 0);
            statusTbl.Controls.Add(lblStatusDetails, 0, 1);
            statusTbl.Controls.Add(lblDiskInfo, 0, 2);
            pnlStatus.Controls.Add(statusTbl);

            // --- 4. Вкладки ---
            tabControl = new TabControl { Dock = DockStyle.Fill, Margin = new Padding(0) };

            var tabAnalyze = new TabPage("1. Анализ таблиц (МБ и лимиты)") { BackColor = Color.FromArgb(248, 249, 251), Padding = new Padding(8) };
            var tabConvert = new TabPage("2. Конвертация формата и страниц (cnvdbfl)") { BackColor = Color.FromArgb(248, 249, 251), Padding = new Padding(8) };
            var tabServer = new TabPage("3. Клиент-сервер (PostgreSQL / MS SQL)") { BackColor = Color.FromArgb(248, 249, 251), Padding = new Padding(8) };

            tabControl.TabPages.Add(tabAnalyze);
            tabControl.TabPages.Add(tabConvert);
            tabControl.TabPages.Add(tabServer);

            BuildAnalyzeTab(tabAnalyze);
            BuildConvertTab(tabConvert);
            BuildServerTab(tabServer);

            rootLayout.Controls.Add(grpPlat, 0, 0);
            rootLayout.Controls.Add(grpFile, 0, 1);
            rootLayout.Controls.Add(pnlStatus, 0, 2);
            rootLayout.Controls.Add(tabControl, 0, 3);
            Controls.Add(rootLayout);
        }

        private void BuildAnalyzeTab(TabPage tab)
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var flowBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
            btnAnalyze = MakeBtn("Анализировать таблицы (МБ)", Color.FromArgb(37, 99, 235), true);
            btnAnalyze.Click += BtnAnalyze_Click;
            btnOpenEpfIn1C = MakeBtn("Открыть чистку в 1С (EPF)", Color.FromArgb(22, 163, 74), true);
            btnOpenEpfIn1C.Click += BtnOpenEpfIn1C_Click;
            btnOpenDesigner = MakeBtn("Конфигуратор (ТиИ / Сжатие)");
            btnOpenDesigner.Click += BtnOpenDesigner_Click;
            btnExportCsv = MakeBtn("Экспорт CSV");
            btnExportCsv.Click += BtnExportCsv_Click;
            flowBtns.Controls.AddRange(new Control[] { btnAnalyze, btnOpenEpfIn1C, btnOpenDesigner, btnExportCsv });

            var fltRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 4) };
            fltRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fltRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
            fltRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            txtTableFilter = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 10, 2) };
            txtTableFilter.TextChanged += (s, e) => ApplyTableFilter();
            lblAnalyzeSummary = new Label
            {
                Text = "Нажмите «Анализировать таблицы (МБ)» — читает 1Cv8.1CD напрямую за 1-2 сек (даже если база открыта в 1С).",
                AutoSize = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                ForeColor = Color.FromArgb(51, 65, 85),
                Margin = new Padding(0, 4, 0, 4)
            };
            fltRow.Controls.Add(MakeLbl("Фильтр:"), 0, 0);
            fltRow.Controls.Add(txtTableFilter, 1, 0);
            fltRow.Controls.Add(lblAnalyzeSummary, 2, 0);

            _tablesDt = new DataTable();
            _tablesDt.Columns.Add("Объект 1С (понятное имя)", typeof(string));
            _tablesDt.Columns.Add("Категория", typeof(string));
            _tablesDt.Columns.Add("Всего (МБ)", typeof(double));
            _tablesDt.Columns.Add("Данные (МБ)", typeof(double));
            _tablesDt.Columns.Add("Файлы/BLOB (МБ)", typeof(double));
            _tablesDt.Columns.Add("Индексы (МБ)", typeof(double));
            _tablesDt.Columns.Add("% лимита", typeof(double));
            _tablesDt.Columns.Add("Таблица БД", typeof(string));
            _tablesDt.Columns.Add("Рекомендация", typeof(string));

            gridTables = new DataGridView
            {
                Dock = DockStyle.Fill,
                DataSource = _tablesDt,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                BackgroundColor = Color.White
            };
            gridTables.CellFormatting += GridTables_CellFormatting;

            layout.Controls.Add(flowBtns, 0, 0);
            layout.Controls.Add(fltRow, 0, 1);
            layout.Controls.Add(gridTables, 0, 2);
            tab.Controls.Add(layout);
        }

        private void BuildConvertTab(TabPage tab)
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var grpOpt = new GroupBox
            {
                Text = "Параметры конвертации (cnvdbfl.exe) и резервная копия",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 4, 8, 6),
                Margin = new Padding(0, 0, 0, 6)
            };
            var optTbl = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 4 };
            optTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var rowFmt = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 2) };
            cmbTargetFormat = new ComboBox { Width = 110, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 2, 14, 2) };
            cmbTargetFormat.Items.Add("8.3.8");
            cmbTargetFormat.Items.Add("8.2.14");
            cmbTargetFormat.SelectedIndex = 0;
            cmbTargetFormat.SelectedIndexChanged += CmbTargetFormat_SelectedIndexChanged;

            cmbTargetPage = new ComboBox { Width = 330, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 2, 0, 2) };
            cmbTargetPage.Items.AddRange(new object[]
            {
                "4K  (макс. таблица 4 ГБ)",
                "8K  (макс. таблица 8 ГБ)",
                "16K (макс. таблица 16 ГБ)",
                "32K (макс. таблица 32 ГБ — рек. для 15–30 ГБ)",
                "64K (макс. таблица 64 ГБ — для баз 30+ ГБ)"
            });
            cmbTargetPage.SelectedIndex = 3;
            cmbTargetPage.SelectedIndexChanged += (s, e) => UpdateTargetHint();
            rowFmt.Controls.AddRange(new Control[] { MakeLbl("Формат БД:"), cmbTargetFormat, MakeLbl("Размер страницы:"), cmbTargetPage });

            lblTargetHint = new Label
            {
                Text = "Формат 8.3.8 работает на всех платформах 8.3.8+ и 8.5. Страница 32K/64K снимает риск ошибки «Превышен размер таблицы».",
                ForeColor = Color.FromArgb(37, 99, 235),
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 4)
            };

            var rowBak = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 2) };
            rowBak.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rowBak.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rowBak.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            chkBackup = new CheckBox { Text = "Резервная копия 1Cv8.1CD в папку:", Checked = true, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 6, 4) };
            chkBackup.CheckedChanged += (s, e) =>
            {
                txtBackupDir.Enabled = chkBackup.Checked;
                btnBrowseBackupDir.Enabled = chkBackup.Checked;
                UpdateDiskInfo();
            };
            txtBackupDir = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 6, 3) };
            btnBrowseBackupDir = MakeBtn("Обзор...");
            btnBrowseBackupDir.Margin = new Padding(0, 2, 0, 2);
            btnBrowseBackupDir.Click += BtnBrowseBackupDir_Click;
            rowBak.Controls.Add(chkBackup, 0, 0);
            rowBak.Controls.Add(txtBackupDir, 1, 0);
            rowBak.Controls.Add(btnBrowseBackupDir, 2, 0);

            chkRunChdbflBefore = new CheckBox
            {
                Text = "Запустить chdbfl.exe (проверка физических ошибок) ПЕРЕД конвертацией",
                Checked = false,
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 0)
            };

            optTbl.Controls.Add(rowFmt, 0, 0);
            optTbl.Controls.Add(lblTargetHint, 0, 1);
            optTbl.Controls.Add(rowBak, 0, 2);
            optTbl.Controls.Add(chkRunChdbflBefore, 0, 3);
            grpOpt.Controls.Add(optTbl);

            var flowAct = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
            btnConvert = MakeBtn("Конвертировать 1Cv8.1CD", Color.FromArgb(22, 163, 74), true);
            btnConvert.Click += BtnConvert_Click;
            btnCheckInfo = MakeBtn("Проверить (cnvdbfl --info)");
            btnCheckInfo.Click += BtnCheckInfo_Click;
            btnRunChdbfl = MakeBtn("Открыть chdbfl.exe");
            btnRunChdbfl.Click += BtnRunChdbfl_Click;
            btnCancel = MakeBtn("Отмена");
            btnCancel.Enabled = false;
            btnCancel.Click += (s, e) => { if (_cts != null) _cts.Cancel(); };
            flowAct.Controls.AddRange(new Control[] { btnConvert, btnCheckInfo, btnRunChdbfl, btnCancel });

            progressBar = new ProgressBar { Dock = DockStyle.Fill, Height = 18, Margin = new Padding(0, 0, 0, 4) };
            lblProgress = new Label { Text = "Готово к работе.", AutoSize = true, Dock = DockStyle.Fill, ForeColor = Color.FromArgb(51, 65, 85), Margin = new Padding(0, 0, 0, 4) };

            txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9f),
                BackColor = Color.FromArgb(15, 23, 42),
                ForeColor = Color.FromArgb(226, 232, 240)
            };

            layout.Controls.Add(grpOpt, 0, 0);
            layout.Controls.Add(flowAct, 0, 1);
            layout.Controls.Add(progressBar, 0, 2);
            layout.Controls.Add(lblProgress, 0, 3);
            layout.Controls.Add(txtLog, 0, 4);
            tab.Controls.Add(layout);
        }

        private void Log(string msg)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(Log), msg);
                return;
            }
            txtLog.AppendText(string.Format("[{0:HH:mm:ss}] {1}{2}", DateTime.Now, msg, Environment.NewLine));
        }

        private void LoadPlatforms()
        {
            _platforms = PlatformFinder.FindAll();
            cmbPlatform.Items.Clear();
            foreach (var p in _platforms)
                cmbPlatform.Items.Add(p);

            if (cmbPlatform.Items.Count > 0)
            {
                cmbPlatform.SelectedIndex = 0;
                Log("Найдено платформ 1С: " + _platforms.Count + ". Выбрана самая новая: " + _platforms[0].VersionText + " (" + _platforms[0].Arch + ")");
            }
            else
            {
                Log("ВНИМАНИЕ: платформы 1С (8.3 / 8.5) не найдены. Укажите cnvdbfl.exe через «Обзор...».");
            }
        }

        private void LoadKnownBases()
        {
            var bases = IbasesFinder.FindFileBases();
            cmbKnownBases.Items.Clear();
            cmbKnownBases.Items.Add("-- выберите файловую базу из списка 1С --");
            foreach (var b in bases)
                cmbKnownBases.Items.Add(b);
            cmbKnownBases.SelectedIndex = 0;
        }

        private void CmbKnownBases_SelectedIndexChanged(object sender, EventArgs e)
        {
            var entry = cmbKnownBases.SelectedItem as IbListEntry;
            if (entry != null)
                SetSelectedPath(entry.FilePath1CD);
        }

        private void MainForm_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
        }

        private void MainForm_DragDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
                SetSelectedPath(files[0]);
        }

        private void SetSelectedPath(string inputPath)
        {
            if (string.IsNullOrWhiteSpace(inputPath)) return;
            string p = inputPath.Trim().Trim('"');
            if (Directory.Exists(p))
            {
                string candidate = Path.Combine(p, "1Cv8.1CD");
                if (File.Exists(candidate)) p = candidate;
            }
            txtFilePath.Text = p;
            if (File.Exists(p) && string.IsNullOrWhiteSpace(txtBackupDir.Text))
                txtBackupDir.Text = Path.GetDirectoryName(p);
            InspectCurrentFile();
        }

        private void InspectCurrentFile()
        {
            string path = txtFilePath.Text.Trim().Trim('"');
            if (string.IsNullOrEmpty(path)) return;

            _currentHeader = OneCdHeader.Read(path);
            if (!_currentHeader.Valid)
            {
                pnlStatus.BackColor = Color.FromArgb(254, 242, 242);
                lblStatusTitle.ForeColor = Color.FromArgb(185, 28, 28);
                lblStatusTitle.Text = "Ошибка чтения 1Cv8.1CD: " + _currentHeader.Error;
                lblStatusDetails.Text = path;
                lblDiskInfo.Text = "";
                return;
            }

            if (string.IsNullOrWhiteSpace(txtBackupDir.Text))
                txtBackupDir.Text = Path.GetDirectoryName(path);

            if (cmbTargetFormat.SelectedItem.ToString() == "8.3.8")
            {
                if (_currentHeader.FileSizeGB >= 25) cmbTargetPage.SelectedIndex = 4;
                else if (_currentHeader.FileSizeGB >= 10) cmbTargetPage.SelectedIndex = 3;
                else if (_currentHeader.FileSizeGB >= 3.5) cmbTargetPage.SelectedIndex = 2;
                else cmbTargetPage.SelectedIndex = 1;
            }

            bool overLimit = _currentHeader.FileSizeGB >= _currentHeader.MaxTableSizeGB;
            bool nearCrit = _currentHeader.FileSizeGB >= _currentHeader.CriticalTableSizeGB;
            bool oldFormat = _currentHeader.FormatVersion == "8.2.14";

            string limitsLine = string.Format(
                "Формат {0} | Страница {1} КБ | Предел 1 таблицы: {2} ГБ (критично ≥ {3:N1} ГБ) | Предел файла: {4} ТБ | Сейчас: {5:N2} ГБ ({6:N0} МБ)",
                _currentHeader.FormatVersion, _currentHeader.PageSizeKB, _currentHeader.MaxTableSizeGB,
                _currentHeader.CriticalTableSizeGB, _currentHeader.MaxFileSizeTB, _currentHeader.FileSizeGB, _currentHeader.FileSizeMB);

            if (_currentHeader.IsLockedByOtherProcess)
            {
                pnlStatus.BackColor = Color.FromArgb(254, 242, 242);
                lblStatusTitle.ForeColor = Color.FromArgb(185, 28, 28);
                lblStatusTitle.Text = "БАЗА ОТКРЫТА В 1С | " + limitsLine;
                lblStatusDetails.Text = "Анализ таблиц работает и сейчас. Перед конвертацией или сжатием закройте все окна 1С с этой базой!";
            }
            else if (overLimit || oldFormat)
            {
                pnlStatus.BackColor = Color.FromArgb(255, 251, 235);
                lblStatusTitle.ForeColor = Color.FromArgb(180, 83, 9);
                lblStatusTitle.Text = "ВНИМАНИЕ | " + limitsLine;
                lblStatusDetails.Text = oldFormat
                    ? "Устаревший формат 8.2.14 (жёсткий предел 4 ГБ на таблицу, критично от 3.2 ГБ). Переведите в 8.3.8 со страницей 16–64 КБ."
                    : string.Format("Размер базы ({0:N2} ГБ) >= лимита 1 таблицы ({1} ГБ)! Проверьте таблицы на вкладке 1 и/или увеличьте страницу до 32K–64K.",
                        _currentHeader.FileSizeGB, _currentHeader.MaxTableSizeGB);
            }
            else if (nearCrit)
            {
                pnlStatus.BackColor = Color.FromArgb(255, 251, 235);
                lblStatusTitle.ForeColor = Color.FromArgb(180, 83, 9);
                lblStatusTitle.Text = "БЛИЗКО К ПОРОГУ | " + limitsLine;
                lblStatusDetails.Text = "Размер базы достиг 80% от предела одной таблицы. Проверьте размер таблиц и при необходимости увеличьте страницу.";
            }
            else
            {
                pnlStatus.BackColor = Color.FromArgb(240, 253, 244);
                lblStatusTitle.ForeColor = Color.FromArgb(21, 128, 61);
                lblStatusTitle.Text = "ОК | " + limitsLine;
                lblStatusDetails.Text = "Файл свободен. Запас до критичного порога 1 таблицы достаточный.";
            }

            UpdateDiskInfo();
        }

        private void UpdateDiskInfo()
        {
            if (_currentHeader == null || !_currentHeader.Valid) return;
            try
            {
                string dbRoot = Path.GetPathRoot(txtFilePath.Text.Trim());
                double dbFreeGB = new DriveInfo(dbRoot).AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);

                string bakDir = txtBackupDir.Text.Trim();
                double bakFreeGB = dbFreeGB;
                string bakRoot = dbRoot;
                if (chkBackup.Checked && !string.IsNullOrEmpty(bakDir))
                {
                    bakRoot = Path.GetPathRoot(bakDir);
                    if (!string.IsNullOrEmpty(bakRoot))
                        bakFreeGB = new DriveInfo(bakRoot).AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                }

                double needForBackup = chkBackup.Checked ? _currentHeader.FileSizeGB * 1.05 : 0;
                bool lowSpace = chkBackup.Checked && bakFreeGB < needForBackup;

                lblDiskInfo.ForeColor = lowSpace ? Color.FromArgb(185, 28, 28) : Color.FromArgb(100, 116, 139);
                lblDiskInfo.Text = string.Format("Диск базы ({0}): свободно {1:N1} ГБ | Папка копии ({2}): свободно {3:N1} ГБ{4}",
                    dbRoot, dbFreeGB, bakRoot, bakFreeGB,
                    lowSpace ? " — МАЛО МЕСТА ПОД КОПИЮ!" : "");
            }
            catch
            {
                lblDiskInfo.Text = "";
            }
        }

        // === Вкладка 1: Анализ таблиц ===
        private async void BtnAnalyze_Click(object sender, EventArgs e)
        {
            string path = txtFilePath.Text.Trim().Trim('"');
            if (!File.Exists(path))
            {
                MessageBox.Show("Укажите существующий файл 1Cv8.1CD.", "Файл не найден", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            InspectCurrentFile();
            SetBusy(true);
            lblAnalyzeSummary.Text = "Чтение структуры и размеров таблиц из 1Cv8.1CD...";
            try
            {
                var sw = Stopwatch.StartNew();
                var res = await Task.Run(() => OneCdAnalyzer.Analyze(path));
                sw.Stop();

                _lastAnalysis = res;
                if (!string.IsNullOrEmpty(res.Error))
                {
                    MessageBox.Show("Ошибка анализа: " + res.Error, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    lblAnalyzeSummary.Text = "Ошибка: " + res.Error;
                    return;
                }

                _tablesDt.Rows.Clear();
                foreach (var t in res.Tables.OrderByDescending(x => x.TotalBytes))
                {
                    _tablesDt.Rows.Add(
                        t.FriendlyName ?? t.TableName,
                        t.Category,
                        Math.Round(t.TotalMB, 2),
                        Math.Round(t.DataMB, 2),
                        Math.Round(t.BlobMB, 2),
                        Math.Round(t.IndexMB, 2),
                        Math.Round(t.LimitPercent, 1),
                        t.TableName,
                        t.Description
                    );
                }

                if (gridTables.Columns.Count >= 9)
                {
                    gridTables.Columns[0].FillWeight = 210;
                    gridTables.Columns[1].FillWeight = 105;
                    gridTables.Columns[2].FillWeight = 65;
                    gridTables.Columns[3].FillWeight = 60;
                    gridTables.Columns[4].FillWeight = 70;
                    gridTables.Columns[5].FillWeight = 60;
                    gridTables.Columns[6].FillWeight = 55;
                    gridTables.Columns[7].FillWeight = 85;
                    gridTables.Columns[8].FillWeight = 160;
                    for (int c = 2; c <= 6; c++)
                        gridTables.Columns[c].DefaultCellStyle.Format = "N2";
                }

                lblAnalyzeSummary.Text = string.Format(
                    "Таблиц: {0} (имён 1С: {1}) | Занято таблицами: {2:N2} ГБ | Пустое место: {3:N2} ГБ ({4:N1} сек)",
                    res.Tables.Count, res.ResolvedNamesCount, res.TotalTablesGB, res.FreeOrOverheadGB, sw.Elapsed.TotalSeconds);

                Log(string.Format("Анализ таблиц {0}: {1} таблиц (расшифровано {2}), сумма {3:N2} ГБ, свободное место {4:N2} ГБ.",
                    Path.GetFileName(path), res.Tables.Count, res.ResolvedNamesCount, res.TotalTablesGB, res.FreeOrOverheadGB));
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void ApplyTableFilter()
        {
            string q = txtTableFilter.Text.Trim().Replace("'", "''");
            if (string.IsNullOrEmpty(q))
                _tablesDt.DefaultView.RowFilter = "";
            else
                _tablesDt.DefaultView.RowFilter = string.Format(
                    "[Объект 1С (понятное имя)] LIKE '%{0}%' OR [Таблица БД] LIKE '%{0}%' OR Категория LIKE '%{0}%' OR Рекомендация LIKE '%{0}%'", q);
        }

        private void GridTables_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = gridTables.Rows[e.RowIndex];
            object pctObj = row.Cells["% лимита"].Value;
            object catObj = row.Cells["Категория"].Value;
            double pct = pctObj is double ? (double)pctObj : 0;
            string cat = catObj != null ? catObj.ToString() : "";

            if (pct >= 80.0)
                row.DefaultCellStyle.BackColor = Color.FromArgb(254, 226, 226);
            else if (pct >= 50.0)
                row.DefaultCellStyle.BackColor = Color.FromArgb(254, 243, 199);
            else if (cat == "МУСОР (можно чистить)")
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 247, 237);
            else if (cat == "ОЧЕРЕДЬ ОБМЕНА" || cat == "ПОЛНОТЕКСТ. ПОИСК" || cat == "ФАЙЛЫ (проверить)")
                row.DefaultCellStyle.BackColor = Color.FromArgb(239, 246, 255);
            else
                row.DefaultCellStyle.BackColor = Color.White;
        }

        private void BtnExportCsv_Click(object sender, EventArgs e)
        {
            if (_tablesDt.Rows.Count == 0)
            {
                MessageBox.Show("Сначала выполните анализ таблиц.", "Нет данных", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var sfd = new SaveFileDialog
            {
                Title = "Сохранить отчёт по таблицам 1CD",
                Filter = "CSV (разделитель ;)|*.csv",
                FileName = "1CD_таблицы_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv"
            })
            {
                if (sfd.ShowDialog() != DialogResult.OK) return;
                var sb = new StringBuilder();
                sb.AppendLine("Объект 1С;Категория;Всего (МБ);Данные (МБ);Файлы/BLOB (МБ);Индексы (МБ);% лимита;Таблица БД;Рекомендация");
                foreach (DataRow r in _tablesDt.Rows)
                {
                    sb.AppendLine(string.Join(";", new[]
                    {
                        "\"" + r[0].ToString().Replace("\"", "\"\"") + "\"",
                        r[1].ToString(), r[2].ToString(), r[3].ToString(),
                        r[4].ToString(), r[5].ToString(), r[6].ToString(), r[7].ToString(),
                        "\"" + r[8].ToString().Replace("\"", "\"\"") + "\""
                    }));
                }
                File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                MessageBox.Show("Сохранено: " + sfd.FileName, "Экспорт CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void BtnOpenEpfIn1C_Click(object sender, EventArgs e)
        {
            var plat = GetSelectedPlatform();
            string path = txtFilePath.Text.Trim().Trim('"');
            if (plat == null || !File.Exists(plat.OneCv8Path))
            {
                MessageBox.Show("Не найден 1cv8.exe в выбранной платформе.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!File.Exists(path))
            {
                MessageBox.Show("Выберите файл 1Cv8.1CD.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string epfLocal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "АнализИОчисткаРазмераИБ.epf");
            string epfProject = @"C:\Users\admin\1c-analiz-razmera-ib\АнализИОчисткаРазмераИБ.epf";
            string epfPath = File.Exists(epfLocal) ? epfLocal : (File.Exists(epfProject) ? epfProject : null);

            if (epfPath == null)
            {
                using (var ofd = new OpenFileDialog
                {
                    Title = "Укажите файл обработки АнализИОчисткаРазмераИБ.epf",
                    Filter = "Внешняя обработка 1С (*.epf)|*.epf"
                })
                {
                    if (ofd.ShowDialog() != DialogResult.OK) return;
                    epfPath = ofd.FileName;
                }
            }

            string ibDir = Path.GetDirectoryName(path);
            string args = string.Format("ENTERPRISE /F\"{0}\" /Execute \"{1}\"", ibDir, epfPath);
            Process.Start(plat.OneCv8Path, args);
            Log("Запущена 1С Предприятие с обработкой чистки: " + args);
        }

        private void BtnOpenDesigner_Click(object sender, EventArgs e)
        {
            var plat = GetSelectedPlatform();
            string path = txtFilePath.Text.Trim().Trim('"');
            if (plat == null || !File.Exists(plat.OneCv8Path))
            {
                MessageBox.Show("Не найден 1cv8.exe в выбранной платформе.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!File.Exists(path))
            {
                MessageBox.Show("Выберите файл 1Cv8.1CD.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string ibDir = Path.GetDirectoryName(path);
            Process.Start(plat.OneCv8Path, string.Format("DESIGNER /F\"{0}\"", ibDir));
            Log("Запущен Конфигуратор 1С для сжатия таблиц (Тестирование и исправление): " + ibDir);
        }

        // === Вкладка 2: Конвертация ===
        private void CmbTargetFormat_SelectedIndexChanged(object sender, EventArgs e)
        {
            bool is8214 = cmbTargetFormat.SelectedItem.ToString() == "8.2.14";
            if (is8214)
            {
                cmbTargetPage.SelectedIndex = 0;
                cmbTargetPage.Enabled = false;
            }
            else
            {
                cmbTargetPage.Enabled = true;
            }
            UpdateTargetHint();
        }

        private void UpdateTargetHint()
        {
            string fmt = cmbTargetFormat.SelectedItem.ToString();
            if (fmt == "8.2.14")
            {
                lblTargetHint.ForeColor = Color.FromArgb(180, 83, 9);
                lblTargetHint.Text = "Внимание: формат 8.2.14 поддерживает ТОЛЬКО страницу 4 КБ (лимит 1 таблицы 4 ГБ). Нужен только для старой 1С до 8.3.7.";
            }
            else
            {
                lblTargetHint.ForeColor = Color.FromArgb(37, 99, 235);
                lblTargetHint.Text = "Формат 8.3.8 работает на всех платформах 8.3.8+ и 8.5. Страница 32K/64K снимает риск ошибки «Превышен размер таблицы».";
            }
        }

        private string GetSelectedPageArg()
        {
            string s = cmbTargetPage.SelectedItem.ToString();
            int sp = s.IndexOf(' ');
            return sp > 0 ? s.Substring(0, sp).Trim() : "32K";
        }

        private PlatformInfo GetSelectedPlatform()
        {
            return cmbPlatform.SelectedItem as PlatformInfo;
        }

        private void BtnBrowsePlatform_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog
            {
                Title = "Укажите cnvdbfl.exe из папки bin платформы 1С",
                Filter = "cnvdbfl.exe|cnvdbfl.exe|Все исполняемые (*.exe)|*.exe"
            })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    var dict = new Dictionary<string, PlatformInfo>(StringComparer.OrdinalIgnoreCase);
                    PlatformFinder.TryAddBin(Path.GetDirectoryName(ofd.FileName), null, dict);
                    if (dict.Count > 0)
                    {
                        var added = dict.Values.First();
                        _platforms.Insert(0, added);
                        cmbPlatform.Items.Insert(0, added);
                        cmbPlatform.SelectedIndex = 0;
                        Log("Добавлена платформа вручную: " + added);
                    }
                }
            }
        }

        private void BtnBrowseFile_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog
            {
                Title = "Выберите файл базы данных 1Cv8.1CD",
                Filter = "База 1С (1Cv8.1CD)|*.1CD|Все файлы (*.*)|*.*"
            })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                    SetSelectedPath(ofd.FileName);
            }
        }

        private void BtnBrowseBackupDir_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog { Description = "Выберите папку для сохранения резервной копии 1Cv8.1CD" })
            {
                if (Directory.Exists(txtBackupDir.Text))
                    fbd.SelectedPath = txtBackupDir.Text;
                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    txtBackupDir.Text = fbd.SelectedPath;
                    UpdateDiskInfo();
                }
            }
        }

        private void BtnOpenFolder_Click(object sender, EventArgs e)
        {
            string p = txtFilePath.Text.Trim().Trim('"');
            if (File.Exists(p))
                Process.Start("explorer.exe", "/select,\"" + p + "\"");
            else if (Directory.Exists(p))
                Process.Start("explorer.exe", "\"" + p + "\"");
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            btnAnalyze.Enabled = !busy;
            btnConvert.Enabled = !busy;
            btnCheckInfo.Enabled = !busy;
            btnRunChdbfl.Enabled = !busy;
            cmbPlatform.Enabled = !busy;
            cmbKnownBases.Enabled = !busy;
            txtFilePath.Enabled = !busy;
            btnBrowseFile.Enabled = !busy;
            cmbTargetFormat.Enabled = !busy;
            cmbTargetPage.Enabled = !busy && cmbTargetFormat.SelectedItem.ToString() != "8.2.14";
            chkBackup.Enabled = !busy;
            txtBackupDir.Enabled = !busy && chkBackup.Checked;
            btnBrowseBackupDir.Enabled = !busy && chkBackup.Checked;
            chkRunChdbflBefore.Enabled = !busy;
            btnCancel.Enabled = busy;
            if (btnSrvConnect != null)
            {
                btnSrvConnect.Enabled = !busy;
                btnSrvAnalyze.Enabled = !busy;
                btnSrvMaintain.Enabled = !busy;
                btnSrvShrink.Enabled = !busy;
            }
        }

        private async void BtnCheckInfo_Click(object sender, EventArgs e)
        {
            var plat = GetSelectedPlatform();
            string path = txtFilePath.Text.Trim().Trim('"');
            if (plat == null) { MessageBox.Show("Не выбрана платформа 1С.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!File.Exists(path)) { MessageBox.Show("Файл 1Cv8.1CD не найден.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            InspectCurrentFile();
            SetBusy(true);
            _cts = new CancellationTokenSource();
            progressBar.Style = ProgressBarStyle.Marquee;
            lblProgress.Text = "Запуск cnvdbfl --info...";
            try
            {
                Log(">> " + plat.CnvdbflPath + " --info \"" + path + "\"");
                int code = await Runner.RunToolAsync(plat.CnvdbflPath, "--info \"" + path + "\"", Log, _cts.Token);
                Log("Код завершения cnvdbfl --info: " + code);
            }
            catch (Exception ex) { Log("Ошибка: " + ex.Message); }
            finally
            {
                progressBar.Style = ProgressBarStyle.Continuous;
                progressBar.Value = 0;
                lblProgress.Text = "Готово.";
                SetBusy(false);
            }
        }

        private void BtnRunChdbfl_Click(object sender, EventArgs e)
        {
            var plat = GetSelectedPlatform();
            if (plat == null || !File.Exists(plat.ChdbflPath))
            {
                MessageBox.Show("В выбранной платформе не найден chdbfl.exe.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Process.Start(plat.ChdbflPath);
            Log("Запущен chdbfl.exe из платформы " + plat.VersionText);
        }

        private async void BtnConvert_Click(object sender, EventArgs e)
        {
            var plat = GetSelectedPlatform();
            string path = txtFilePath.Text.Trim().Trim('"');
            if (plat == null) { MessageBox.Show("Не выбрана платформа 1С.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!File.Exists(path)) { MessageBox.Show("Файл 1Cv8.1CD не найден.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            InspectCurrentFile();
            if (_currentHeader == null || !_currentHeader.Valid)
            {
                MessageBox.Show("Файл не прошёл проверку заголовка 1CD.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (_currentHeader.IsLockedByOtherProcess)
            {
                MessageBox.Show("Файл 1Cv8.1CD сейчас открыт в 1С!\nЗакройте все окна 1С и Конфигуратора с этой базой.",
                    "База занята", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string targetFmt = cmbTargetFormat.SelectedItem.ToString();
            string targetPage = GetSelectedPageArg();
            int targetPageKB = int.Parse(targetPage.TrimEnd('K', 'k'));

            if (_currentHeader.FormatVersion == targetFmt && _currentHeader.PageSizeKB == targetPageKB)
            {
                if (MessageBox.Show(string.Format("База уже в формате {0} / {1} КБ. Всё равно переконвертировать?", targetFmt, targetPageKB),
                    "Уже в нужном формате", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }

            if (chkBackup.Checked)
            {
                string bakDir = txtBackupDir.Text.Trim();
                if (string.IsNullOrEmpty(bakDir) || !Directory.Exists(bakDir))
                {
                    MessageBox.Show("Укажите существующую папку для резервной копии.", "Папка копии", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                var drv = new DriveInfo(Path.GetPathRoot(bakDir));
                if (drv.AvailableFreeSpace < _currentHeader.FileSizeBytes + 200L * 1024 * 1024)
                {
                    MessageBox.Show(string.Format("Недостаточно места на диске {0} под копию! Нужно {1:N2} ГБ, свободно {2:N2} ГБ.",
                        drv.Name, _currentHeader.FileSizeGB + 0.2, drv.AvailableFreeSpace / (1024.0 * 1024 * 1024)),
                        "Мало места", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            string confirmText = string.Format(
                "Запустить конвертацию файла:\n{0}\n\nБыло: формат {1}, страница {2} КБ (лимит таблицы {3} ГБ)\n" +
                "Станет: формат {4}, страница {5} КБ (лимит таблицы {5} ГБ)\nПлатформа: {6}\nРезервная копия: {7}",
                path, _currentHeader.FormatVersion, _currentHeader.PageSizeKB, _currentHeader.MaxTableSizeGB,
                targetFmt, targetPageKB, plat.VersionText,
                chkBackup.Checked ? ("ДА → " + txtBackupDir.Text.Trim()) : "НЕТ");

            if (MessageBox.Show(confirmText, "Подтверждение конвертации", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SetBusy(true);
            _cts = new CancellationTokenSource();
            var swTotal = Stopwatch.StartNew();

            try
            {
                if (chkBackup.Checked)
                {
                    string bakName = string.Format("1Cv8.1CD.bak_{0:yyyyMMdd_HHmmss}", DateTime.Now);
                    string bakPath = Path.Combine(txtBackupDir.Text.Trim(), bakName);
                    Log("Шаг 1: Создание резервной копии → " + bakPath);
                    progressBar.Style = ProgressBarStyle.Continuous;
                    progressBar.Value = 0;
                    await CopyFileWithProgressAsync(path, bakPath, _cts.Token);
                    Log("Резервная копия создана (" + bakName + ").");
                }

                if (chkRunChdbflBefore.Checked && File.Exists(plat.ChdbflPath))
                {
                    Log("Шаг 2: Запуск chdbfl.exe. После проверки закройте окно chdbfl для продолжения...");
                    lblProgress.Text = "Ожидание завершения chdbfl.exe...";
                    progressBar.Style = ProgressBarStyle.Marquee;
                    await Task.Run(() =>
                    {
                        using (var p = Process.Start(plat.ChdbflPath))
                            if (p != null) p.WaitForExit();
                    }, _cts.Token);
                    Log("chdbfl.exe закрыт.");
                }

                string args = targetFmt == "8.2.14"
                    ? string.Format("--convert --format=8.2.14 \"{0}\"", path)
                    : string.Format("--convert --format=8.3.8 --page={0} \"{1}\"", targetPage, path);

                Log("Запуск конвертации: \"" + plat.CnvdbflPath + "\" " + args);
                lblProgress.Text = "Идёт конвертация 1Cv8.1CD (для 17 ГБ занимает несколько минут — не закрывайте окно)...";
                progressBar.Style = ProgressBarStyle.Marquee;

                int exitCode = await Runner.RunToolAsync(plat.CnvdbflPath, args, Log, _cts.Token);
                swTotal.Stop();

                if (exitCode == 0)
                {
                    var after = OneCdHeader.Read(path);
                    InspectCurrentFile();
                    string okMsg = string.Format("ГОТОВО за {0:mm\\:ss}!\nФормат: {1}, страница: {2} КБ (макс. 1 таблица: {3} ГБ), размер: {4:N2} ГБ.",
                        swTotal.Elapsed, after.FormatVersion, after.PageSizeKB, after.MaxTableSizeGB, after.FileSizeGB);
                    Log(okMsg.Replace("\n", " "));
                    MessageBox.Show(okMsg, "Конвертация завершена", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    Log("ОШИБКА: cnvdbfl.exe завершился с кодом " + exitCode);
                    MessageBox.Show("cnvdbfl.exe завершился с ошибкой (код " + exitCode + "). Подробности в журнале.",
                        "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (OperationCanceledException)
            {
                Log("Операция отменена пользователем.");
                MessageBox.Show("Операция отменена.", "Отмена", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                Log("ИСКЛЮЧЕНИЕ: " + ex.Message);
                MessageBox.Show("Ошибка: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                progressBar.Style = ProgressBarStyle.Continuous;
                progressBar.Value = 0;
                lblProgress.Text = "Готово.";
                SetBusy(false);
            }
        }

        private Task CopyFileWithProgressAsync(string src, string dst, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                const int bufSize = 4 * 1024 * 1024;
                byte[] buffer = new byte[bufSize];
                long total = new FileInfo(src).Length;
                long copied = 0;
                var sw = Stopwatch.StartNew();
                long lastUi = 0;

                using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, bufSize))
                using (var output = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufSize))
                {
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, read);
                        copied += read;

                        if (sw.ElapsedMilliseconds - lastUi >= 250 || copied == total)
                        {
                            lastUi = sw.ElapsedMilliseconds;
                            int pct = total > 0 ? (int)Math.Min(100, copied * 100 / total) : 100;
                            double mbSec = sw.Elapsed.TotalSeconds > 0.1 ? (copied / (1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds : 0;
                            double doneGB = copied / (1024.0 * 1024.0 * 1024.0);
                            double totGB = total / (1024.0 * 1024.0 * 1024.0);
                            BeginInvoke(new Action(() =>
                            {
                                progressBar.Value = pct;
                                lblProgress.Text = string.Format("Копирование резервной копии: {0}% ({1:N2} / {2:N2} ГБ, {3:N0} МБ/с)",
                                    pct, doneGB, totGB, mbSec);
                            }));
                        }
                    }
                }
            }, ct);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_isBusy)
            {
                MessageBox.Show("Дождитесь завершения операции или нажмите «Отмена».", "Идёт работа", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        // === Вкладка 3: Клиент-сервер (PostgreSQL / MS SQL) ===
        private void BuildServerTab(TabPage tab)
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // Строка 1: СУБД + psql.exe / подсказка MS SQL
            var row1 = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1, Margin = new Padding(0, 0, 0, 4) };
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            cmbSrvType = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 3, 8, 3) };
            cmbSrvType.Items.Add("PostgreSQL");
            cmbSrvType.Items.Add("MS SQL Server");
            cmbSrvType.SelectedIndex = 0;
            cmbSrvType.SelectedIndexChanged += CmbSrvType_SelectedIndexChanged;

            var pnlPsql = new Panel { Dock = DockStyle.Fill, Height = 28, MinimumSize = new Size(120, 28), Margin = new Padding(0, 2, 0, 2) };
            cmbPsql = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            lblPsqlHint = new Label
            {
                Text = "Встроенный клиент MS SQL (System.Data.SqlClient), сторонние утилиты не нужны.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(71, 85, 105),
                Visible = false
            };
            pnlPsql.Controls.Add(cmbPsql);
            pnlPsql.Controls.Add(lblPsqlHint);

            btnBrowsePsql = MakeBtn("psql...");
            btnBrowsePsql.Margin = new Padding(6, 2, 0, 2);
            btnBrowsePsql.Click += BtnBrowsePsql_Click;

            row1.Controls.Add(MakeLbl("СУБД:"), 0, 0);
            row1.Controls.Add(cmbSrvType, 1, 0);
            row1.Controls.Add(pnlPsql, 2, 0);
            row1.Controls.Add(btnBrowsePsql, 3, 0);

            // Строка 2: Сервер, Порт, Подключиться, Учётные данные, статус входа
            var row2 = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
            txtSrvHost = new TextBox { Text = "127.0.0.1", Width = 175, Margin = new Padding(0, 4, 10, 3) };
            txtSrvHost.TextChanged += (s, e) => ResetSrvCreds();
            txtSrvPort = new TextBox { Text = "5432", Width = 64, Margin = new Padding(0, 4, 10, 3) };

            btnSrvConnect = MakeBtn("Подключиться", Color.FromArgb(37, 99, 235), true);
            btnSrvConnect.Click += BtnSrvConnect_Click;
            btnSrvCreds = MakeBtn("Учётные данные...");
            btnSrvCreds.Click += BtnSrvCreds_Click;
            lblSrvAuthStatus = new Label
            {
                Text = "Вход: текущий пользователь (" + Environment.UserName + ")",
                AutoSize = true,
                ForeColor = Color.FromArgb(71, 85, 105),
                Margin = new Padding(6, 7, 0, 4)
            };
            row2.Controls.AddRange(new Control[] { MakeLbl("Сервер:"), txtSrvHost, MakeLbl("Порт:"), txtSrvPort, btnSrvConnect, btnSrvCreds, lblSrvAuthStatus });

            // Строка 3: База СУБД + кнопки анализа и обслуживания
            var row3 = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 6, RowCount = 1, Margin = new Padding(0, 0, 0, 4) };
            row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row3.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            cmbSrvDbs = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 3, 8, 3) };
            btnSrvAnalyze = MakeBtn("Анализ таблиц (МБ)", Color.FromArgb(22, 163, 74), true);
            btnSrvAnalyze.Click += BtnSrvAnalyze_Click;
            btnSrvMaintain = MakeBtn("VACUUM / Статистика");
            btnSrvMaintain.Click += BtnSrvMaintain_Click;
            btnSrvShrink = MakeBtn("Сжать БД");
            btnSrvShrink.Click += BtnSrvShrink_Click;
            btnSrvExportCsv = MakeBtn("CSV");
            btnSrvExportCsv.Margin = new Padding(0, 2, 0, 2);
            btnSrvExportCsv.Click += BtnSrvExportCsv_Click;

            row3.Controls.Add(MakeLbl("База СУБД:"), 0, 0);
            row3.Controls.Add(cmbSrvDbs, 1, 0);
            row3.Controls.Add(btnSrvAnalyze, 2, 0);
            row3.Controls.Add(btnSrvMaintain, 3, 0);
            row3.Controls.Add(btnSrvShrink, 4, 0);
            row3.Controls.Add(btnSrvExportCsv, 5, 0);

            // Строка 4: Серверная 1С + кнопка чистки EPF
            var row4 = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 4) };
            row4.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row4.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row4.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            cmbServer1cBases = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown, Margin = new Padding(0, 3, 8, 3) };
            btnSrvOpenEpf = MakeBtn("Открыть чистку в 1С (EPF)", Color.FromArgb(22, 163, 74), true);
            btnSrvOpenEpf.Margin = new Padding(0, 2, 0, 2);
            btnSrvOpenEpf.Click += BtnSrvOpenEpf_Click;

            row4.Controls.Add(MakeLbl("Серверная 1С:"), 0, 0);
            row4.Controls.Add(cmbServer1cBases, 1, 0);
            row4.Controls.Add(btnSrvOpenEpf, 2, 0);

            // Строка 5: Фильтр + сводка
            var row5 = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 4) };
            row5.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row5.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            row5.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            txtSrvFilter = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 10, 2) };
            txtSrvFilter.TextChanged += (s, e) => ApplySrvFilter();
            lblSrvSummary = new Label
            {
                Text = "Нажмите «Подключиться»: сначала вход от текущего пользователя Windows, при отказе — запрос логина и пароля.",
                AutoSize = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                ForeColor = Color.FromArgb(51, 65, 85),
                Margin = new Padding(0, 4, 0, 4)
            };
            row5.Controls.Add(MakeLbl("Фильтр:"), 0, 0);
            row5.Controls.Add(txtSrvFilter, 1, 0);
            row5.Controls.Add(lblSrvSummary, 2, 0);

            _srvDt = new DataTable();
            _srvDt.Columns.Add("Объект 1С (понятное имя)", typeof(string));
            _srvDt.Columns.Add("Категория", typeof(string));
            _srvDt.Columns.Add("Всего (МБ)", typeof(double));
            _srvDt.Columns.Add("Данные (МБ)", typeof(double));
            _srvDt.Columns.Add("BLOB/TOAST (МБ)", typeof(double));
            _srvDt.Columns.Add("Индексы (МБ)", typeof(double));
            _srvDt.Columns.Add("Строк", typeof(long));
            _srvDt.Columns.Add("Мёртвых / Пусто", typeof(string));
            _srvDt.Columns.Add("Таблица БД", typeof(string));
            _srvDt.Columns.Add("Рекомендация", typeof(string));
            _srvDt.Columns.Add("HighBloat", typeof(bool));

            gridSrvTables = new DataGridView
            {
                Dock = DockStyle.Fill,
                DataSource = _srvDt,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                BackgroundColor = Color.White
            };
            gridSrvTables.DataBindingComplete += (s, e) =>
            {
                if (gridSrvTables.Columns.Contains("HighBloat"))
                    gridSrvTables.Columns["HighBloat"].Visible = false;
            };
            gridSrvTables.CellFormatting += GridSrvTables_CellFormatting;

            layout.Controls.Add(row1, 0, 0);
            layout.Controls.Add(row2, 0, 1);
            layout.Controls.Add(row3, 0, 2);
            layout.Controls.Add(row4, 0, 3);
            layout.Controls.Add(row5, 0, 4);
            layout.Controls.Add(gridSrvTables, 0, 5);
            tab.Controls.Add(layout);

            LoadServer1cBases();
        }

        private void LoadPsqls()
        {
            _psqls = PsqlFinder.FindAll();
            cmbPsql.Items.Clear();
            foreach (var p in _psqls)
                cmbPsql.Items.Add(p);
            if (cmbPsql.Items.Count > 0)
                cmbPsql.SelectedIndex = 0;
        }

        private void LoadServer1cBases()
        {
            var sbases = IbasesFinder.FindServerBases();
            cmbServer1cBases.Items.Clear();
            foreach (var b in sbases)
                cmbServer1cBases.Items.Add(b);
            if (cmbServer1cBases.Items.Count > 0)
                cmbServer1cBases.SelectedIndex = 0;
            else
                cmbServer1cBases.Text = "localhost\\ИмяБазы1С";
        }

        private bool IsMsSqlSelected()
        {
            return cmbSrvType != null && cmbSrvType.SelectedIndex == 1;
        }

        private void ResetSrvCreds()
        {
            _srvHasCustomCreds = false;
            _srvActiveUser = null;
            _srvActivePass = null;
            if (lblSrvAuthStatus != null)
            {
                lblSrvAuthStatus.ForeColor = Color.FromArgb(71, 85, 105);
                lblSrvAuthStatus.Text = "Вход: текущий пользователь (" + Environment.UserName + ")";
            }
        }

        private void CmbSrvType_SelectedIndexChanged(object sender, EventArgs e)
        {
            bool ms = IsMsSqlSelected();
            cmbPsql.Visible = !ms;
            btnBrowsePsql.Visible = !ms;
            lblPsqlHint.Visible = ms;
            txtSrvHost.Text = ms ? "localhost" : "127.0.0.1";
            txtSrvPort.Text = ms ? "1433" : "5432";
            cmbSrvDbs.Items.Clear();
            _srvDt.Rows.Clear();
            ResetSrvCreds();
        }

        private void BtnBrowsePsql_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog { Title = "Укажите psql.exe", Filter = "psql.exe|psql.exe|Все (*.exe)|*.exe" })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    var d = new Dictionary<string, PsqlInfo>(StringComparer.OrdinalIgnoreCase);
                    PsqlFinder.TryAddPsql(ofd.FileName, null, d);
                    if (d.Count > 0)
                    {
                        var added = d.Values.First();
                        _psqls.Insert(0, added);
                        cmbPsql.Items.Insert(0, added);
                        cmbPsql.SelectedIndex = 0;
                    }
                }
            }
        }

        private int GetSrvPort(int defPort)
        {
            int p;
            return int.TryParse(txtSrvPort.Text.Trim(), out p) && p > 0 ? p : defPort;
        }

        private PsqlInfo GetSelectedPsql()
        {
            return cmbPsql.SelectedItem as PsqlInfo;
        }

        private void BtnSrvCreds_Click(object sender, EventArgs e)
        {
            bool ms = IsMsSqlSelected();
            string defUser = !string.IsNullOrEmpty(_srvActiveUser) ? _srvActiveUser : (ms ? "sa" : "postgres");
            using (var dlg = new CredentialsDialog(ms ? "MS SQL" : "PostgreSQL", txtSrvHost.Text.Trim(), defUser, null))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _srvHasCustomCreds = true;
                    _srvActiveUser = dlg.EnteredUser;
                    _srvActivePass = dlg.EnteredPassword;
                    BtnSrvConnect_Click(sender, e);
                }
            }
        }

        private void BtnSrvConnect_Click(object sender, EventArgs e)
        {
            bool ms = IsMsSqlSelected();
            string host = txtSrvHost.Text.Trim();
            if (string.IsNullOrEmpty(host)) { MessageBox.Show("Укажите сервер.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            List<ServerDbInfo> dbs = null;
            string err = null;

            if (ms)
            {
                int port = GetSrvPort(1433);
                if (!_srvHasCustomCreds)
                {
                    // 1. По умолчанию: текущий пользователь Windows (Integrated Security)
                    dbs = MsSqlHelper.GetDatabases(host, port, true, null, null, out err);
                    if (dbs != null)
                    {
                        _srvAuthModeText = "Windows-вход (" + Environment.UserName + ")";
                    }
                    else
                    {
                        // 2. Не удалось — спрашиваем логин и пароль
                        using (var dlg = new CredentialsDialog("MS SQL Server", host, "sa", err))
                        {
                            if (dlg.ShowDialog(this) != DialogResult.OK) return;
                            _srvHasCustomCreds = true;
                            _srvActiveUser = dlg.EnteredUser;
                            _srvActivePass = dlg.EnteredPassword;
                            dbs = MsSqlHelper.GetDatabases(host, port, false, _srvActiveUser, _srvActivePass, out err);
                            if (dbs != null) _srvAuthModeText = "SQL-логин: " + _srvActiveUser;
                        }
                    }
                }
                else
                {
                    dbs = MsSqlHelper.GetDatabases(host, port, false, _srvActiveUser, _srvActivePass, out err);
                    if (dbs == null)
                    {
                        using (var dlg = new CredentialsDialog("MS SQL Server", host, _srvActiveUser, err))
                        {
                            if (dlg.ShowDialog(this) != DialogResult.OK) return;
                            _srvActiveUser = dlg.EnteredUser;
                            _srvActivePass = dlg.EnteredPassword;
                            dbs = MsSqlHelper.GetDatabases(host, port, false, _srvActiveUser, _srvActivePass, out err);
                        }
                    }
                    if (dbs != null) _srvAuthModeText = "SQL-логин: " + _srvActiveUser;
                }
            }
            else
            {
                var psql = GetSelectedPsql();
                if (psql == null)
                {
                    MessageBox.Show("Не найден psql.exe. Установите клиент PostgreSQL или укажите путь кнопкой «psql...».", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                int port = GetSrvPort(5432);

                if (!_srvHasCustomCreds)
                {
                    // 1. Текущий пользователь Windows без пароля
                    dbs = PgHelper.GetDatabases(psql.PsqlPath, host, port, Environment.UserName, "", out err);
                    if (dbs != null)
                    {
                        _srvActiveUser = Environment.UserName;
                        _srvActivePass = "";
                        _srvAuthModeText = "Автовход (" + _srvActiveUser + ")";
                    }
                    else
                    {
                        // 2. Пользователь postgres без пароля (типовая локальная установка 1С)
                        string errPg;
                        dbs = PgHelper.GetDatabases(psql.PsqlPath, host, port, "postgres", "", out errPg);
                        if (dbs != null)
                        {
                            _srvActiveUser = "postgres";
                            _srvActivePass = "";
                            _srvAuthModeText = "Автовход (postgres)";
                        }
                        else
                        {
                            // 3. Не удалось — спрашиваем логин и пароль
                            using (var dlg = new CredentialsDialog("PostgreSQL", host, "postgres", errPg))
                            {
                                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                                _srvHasCustomCreds = true;
                                _srvActiveUser = dlg.EnteredUser;
                                _srvActivePass = dlg.EnteredPassword;
                                dbs = PgHelper.GetDatabases(psql.PsqlPath, host, port, _srvActiveUser, _srvActivePass, out err);
                                if (dbs != null) _srvAuthModeText = "Логин: " + _srvActiveUser;
                            }
                        }
                    }
                }
                else
                {
                    dbs = PgHelper.GetDatabases(psql.PsqlPath, host, port, _srvActiveUser, _srvActivePass, out err);
                    if (dbs == null)
                    {
                        using (var dlg = new CredentialsDialog("PostgreSQL", host, _srvActiveUser, err))
                        {
                            if (dlg.ShowDialog(this) != DialogResult.OK) return;
                            _srvActiveUser = dlg.EnteredUser;
                            _srvActivePass = dlg.EnteredPassword;
                            dbs = PgHelper.GetDatabases(psql.PsqlPath, host, port, _srvActiveUser, _srvActivePass, out err);
                        }
                    }
                    if (dbs != null) _srvAuthModeText = "Логин: " + _srvActiveUser;
                }
            }

            if (dbs == null)
            {
                lblSrvAuthStatus.ForeColor = Color.FromArgb(185, 28, 28);
                lblSrvAuthStatus.Text = "Ошибка входа";
                MessageBox.Show("Не удалось подключиться:\n" + err, "Ошибка подключения", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            lblSrvAuthStatus.ForeColor = Color.FromArgb(21, 128, 61);
            lblSrvAuthStatus.Text = _srvAuthModeText;

            cmbSrvDbs.Items.Clear();
            foreach (var d in dbs)
                cmbSrvDbs.Items.Add(d);
            if (cmbSrvDbs.Items.Count > 0)
                cmbSrvDbs.SelectedIndex = 0;

            lblSrvSummary.Text = string.Format("Подключено ({0}). Найдено баз: {1}. Выберите базу и нажмите «Анализ таблиц (МБ)».",
                _srvAuthModeText, dbs.Count);
        }

        private async void BtnSrvAnalyze_Click(object sender, EventArgs e)
        {
            var dbInfo = cmbSrvDbs.SelectedItem as ServerDbInfo;
            if (dbInfo == null)
            {
                MessageBox.Show("Сначала нажмите «Подключиться» и выберите базу данных.", "Нет базы", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool ms = IsMsSqlSelected();
            string host = txtSrvHost.Text.Trim();
            int port = GetSrvPort(ms ? 1433 : 5432);
            var psql = GetSelectedPsql();
            if (!ms && psql == null) return;

            SetBusy(true);
            lblSrvSummary.Text = "Чтение размеров таблиц в " + dbInfo.Name + "...";
            try
            {
                string err = null;
                var sw = Stopwatch.StartNew();
                var tables = await Task.Run(() => ms
                    ? MsSqlHelper.AnalyzeDatabase(host, port, !_srvHasCustomCreds, _srvActiveUser, _srvActivePass, dbInfo.Name, out err)
                    : PgHelper.AnalyzeDatabase(psql.PsqlPath, host, port, _srvActiveUser ?? "postgres", _srvActivePass ?? "", dbInfo.Name, out err));
                sw.Stop();

                if (tables == null)
                {
                    MessageBox.Show("Ошибка анализа: " + err, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    lblSrvSummary.Text = "Ошибка: " + err;
                    return;
                }

                _srvDt.Rows.Clear();
                long sumTot = 0, sumBlob = 0;
                foreach (var t in tables)
                {
                    sumTot += t.TotalBytes;
                    sumBlob += t.BlobBytes;
                    _srvDt.Rows.Add(
                        t.FriendlyName ?? t.TableName,
                        t.Category,
                        Math.Round(t.TotalMB, 2),
                        Math.Round(t.DataMB, 2),
                        Math.Round(t.BlobMB, 2),
                        Math.Round(t.IndexMB, 2),
                        t.Rows,
                        t.BloatInfo,
                        t.TableName,
                        t.Description,
                        t.IsHighBloat
                    );
                }

                if (gridSrvTables.Columns.Count >= 11)
                {
                    gridSrvTables.Columns["HighBloat"].Visible = false;
                    gridSrvTables.Columns[0].FillWeight = 200;
                    gridSrvTables.Columns[1].FillWeight = 100;
                    gridSrvTables.Columns[2].FillWeight = 62;
                    gridSrvTables.Columns[3].FillWeight = 58;
                    gridSrvTables.Columns[4].FillWeight = 68;
                    gridSrvTables.Columns[5].FillWeight = 58;
                    gridSrvTables.Columns[6].FillWeight = 60;
                    gridSrvTables.Columns[7].FillWeight = 75;
                    gridSrvTables.Columns[8].FillWeight = 85;
                    gridSrvTables.Columns[9].FillWeight = 155;
                    for (int c = 2; c <= 5; c++)
                        gridSrvTables.Columns[c].DefaultCellStyle.Format = "N2";
                    gridSrvTables.Columns[6].DefaultCellStyle.Format = "N0";
                }

                string logNote = ms && dbInfo.LogMB > 100
                    ? string.Format(" | Лог .ldf: {0:N2} ГБ ({1})", dbInfo.LogMB / 1024.0, dbInfo.ExtraInfo)
                    : "";
                lblSrvSummary.Text = string.Format(
                    "Таблиц: {0} | Сумма таблиц: {1:N2} ГБ | BLOB/TOAST: {2:N2} ГБ{3} (время: {4:N1} сек)",
                    tables.Count, sumTot / (1024.0 * 1024.0 * 1024.0), sumBlob / (1024.0 * 1024.0 * 1024.0), logNote, sw.Elapsed.TotalSeconds);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void BtnSrvMaintain_Click(object sender, EventArgs e)
        {
            var dbInfo = cmbSrvDbs.SelectedItem as ServerDbInfo;
            if (dbInfo == null) { MessageBox.Show("Сначала выберите базу.", "Нет базы", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            bool ms = IsMsSqlSelected();
            string cmdDesc = ms ? "EXEC sp_updatestats;" : "VACUUM ANALYZE;";
            if (MessageBox.Show("Выполнить обслуживание базы «" + dbInfo.Name + "» (" + cmdDesc + ")?\nБлокировок работы пользователей не создаёт.",
                "Обслуживание БД", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            await ExecuteServerSqlAsync(dbInfo.Name, cmdDesc, "Обслуживание");
        }

        private async void BtnSrvShrink_Click(object sender, EventArgs e)
        {
            var dbInfo = cmbSrvDbs.SelectedItem as ServerDbInfo;
            if (dbInfo == null) { MessageBox.Show("Сначала выберите базу.", "Нет базы", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            bool ms = IsMsSqlSelected();
            string warn = ms
                ? string.Format("ВНИМАНИЕ! DBCC SHRINKDATABASE('{0}') сжимает файлы на диске (включая {1:N0} МБ в логе), но сильно фрагментирует индексы.\nПосле сжатия желательно перестроить индексы.\n\nПродолжить?", dbInfo.Name, dbInfo.LogMB)
                : string.Format("ВНИМАНИЕ! VACUUM FULL в PostgreSQL для базы «{0}» БЛОКИРУЕТ таблицы на время выполнения и требует свободного места на диске.\nВыполняйте после очистки данных в нерабочее время!\n\nПродолжить?", dbInfo.Name);

            if (MessageBox.Show(warn, "Сжатие базы данных", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            string sql = ms ? string.Format("DBCC SHRINKDATABASE(N'{0}');", dbInfo.Name.Replace("'", "''")) : "VACUUM FULL VERBOSE;";
            await ExecuteServerSqlAsync(dbInfo.Name, sql, "Сжатие БД");
            BtnSrvConnect_Click(sender, e);
            BtnSrvAnalyze_Click(sender, e);
        }

        private async Task ExecuteServerSqlAsync(string dbName, string sql, string title)
        {
            bool ms = IsMsSqlSelected();
            string host = txtSrvHost.Text.Trim();
            int port = GetSrvPort(ms ? 1433 : 5432);
            var psql = GetSelectedPsql();
            if (!ms && psql == null) return;

            SetBusy(true);
            _cts = new CancellationTokenSource();
            lblSrvSummary.Text = title + ": выполняется " + sql + " (не закрывайте окно)...";
            try
            {
                Log(">> [" + dbName + "] " + sql);
                int code = ms
                    ? await MsSqlHelper.RunSqlAsync(host, port, !_srvHasCustomCreds, _srvActiveUser, _srvActivePass, dbName, sql, Log, _cts.Token)
                    : await PgHelper.RunSqlAsync(psql.PsqlPath, host, port, _srvActiveUser ?? "postgres", _srvActivePass ?? "", dbName, sql, Log, _cts.Token);

                Log(title + " завершено (код " + code + ").");
                MessageBox.Show(title + " выполнено успешно.", "Готово", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log("Ошибка " + title + ": " + ex.Message);
                MessageBox.Show("Ошибка: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void BtnSrvExportCsv_Click(object sender, EventArgs e)
        {
            if (_srvDt.Rows.Count == 0) { MessageBox.Show("Сначала выполните анализ таблиц.", "Нет данных", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var sfd = new SaveFileDialog
            {
                Title = "Сохранить отчёт по таблицам СУБД",
                Filter = "CSV (разделитель ;)|*.csv",
                FileName = "SQL_таблицы_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv"
            })
            {
                if (sfd.ShowDialog() != DialogResult.OK) return;
                var sb = new StringBuilder();
                sb.AppendLine("Объект 1С;Категория;Всего (МБ);Данные (МБ);BLOB/TOAST (МБ);Индексы (МБ);Строк;Мёртвых/Пусто;Таблица БД;Рекомендация");
                foreach (DataRow r in _srvDt.Rows)
                {
                    sb.AppendLine(string.Join(";", new[]
                    {
                        "\"" + r[0].ToString().Replace("\"", "\"\"") + "\"",
                        r[1].ToString(), r[2].ToString(), r[3].ToString(),
                        r[4].ToString(), r[5].ToString(), r[6].ToString(), r[7].ToString(), r[8].ToString(),
                        "\"" + r[9].ToString().Replace("\"", "\"\"") + "\""
                    }));
                }
                File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                MessageBox.Show("Сохранено: " + sfd.FileName, "Экспорт CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void BtnSrvOpenEpf_Click(object sender, EventArgs e)
        {
            var plat = GetSelectedPlatform();
            if (plat == null || !File.Exists(plat.OneCv8Path))
            {
                MessageBox.Show("Не найден 1cv8.exe в выбранной платформе.", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string srvArg = null;
            var sel = cmbServer1cBases.SelectedItem as ServerBaseEntry;
            if (sel != null)
                srvArg = sel.ConnectArg;
            else if (!string.IsNullOrWhiteSpace(cmbServer1cBases.Text))
                srvArg = cmbServer1cBases.Text.Trim();

            if (string.IsNullOrEmpty(srvArg) || !srvArg.Contains("\\"))
            {
                MessageBox.Show("Укажите серверную базу 1С в формате: ИмяСервера1С\\ИмяБазы", "Серверная база 1С", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string epfLocal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "АнализИОчисткаРазмераИБ.epf");
            string epfProject = @"C:\Users\admin\1c-analiz-razmera-ib\АнализИОчисткаРазмераИБ.epf";
            string epfPath = File.Exists(epfLocal) ? epfLocal : (File.Exists(epfProject) ? epfProject : null);
            if (epfPath == null)
            {
                using (var ofd = new OpenFileDialog { Title = "Укажите АнализИОчисткаРазмераИБ.epf", Filter = "Внешняя обработка (*.epf)|*.epf" })
                {
                    if (ofd.ShowDialog() != DialogResult.OK) return;
                    epfPath = ofd.FileName;
                }
            }

            string args = string.Format("ENTERPRISE /S\"{0}\" /Execute \"{1}\"", srvArg, epfPath);
            Process.Start(plat.OneCv8Path, args);
            Log("Запущена серверная база 1С с обработкой чистки: " + args);
        }

        private void ApplySrvFilter()
        {
            string q = txtSrvFilter.Text.Trim().Replace("'", "''");
            if (string.IsNullOrEmpty(q))
                _srvDt.DefaultView.RowFilter = "";
            else
                _srvDt.DefaultView.RowFilter = string.Format(
                    "[Объект 1С (понятное имя)] LIKE '%{0}%' OR [Таблица БД] LIKE '%{0}%' OR Категория LIKE '%{0}%' OR Рекомендация LIKE '%{0}%'", q);
        }

        private void GridSrvTables_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var row = gridSrvTables.Rows[e.RowIndex];
            object blobObj = row.Cells["BLOB/TOAST (МБ)"].Value;
            object catObj = row.Cells["Категория"].Value;
            object bloatObj = row.Cells["HighBloat"].Value;

            double blobMB = blobObj is double ? (double)blobObj : 0;
            string cat = catObj != null ? catObj.ToString() : "";
            bool highBloat = bloatObj is bool && (bool)bloatObj;

            if (highBloat || blobMB >= 500.0)
                row.DefaultCellStyle.BackColor = Color.FromArgb(254, 226, 226);
            else if (blobMB >= 100.0)
                row.DefaultCellStyle.BackColor = Color.FromArgb(254, 243, 199);
            else if (cat == "МУСОР (можно чистить)")
                row.DefaultCellStyle.BackColor = Color.FromArgb(255, 247, 237);
            else if (cat == "ОЧЕРЕДЬ ОБМЕНА" || cat == "ПОЛНОТЕКСТ. ПОИСК" || cat == "ФАЙЛЫ (проверить)")
                row.DefaultCellStyle.BackColor = Color.FromArgb(239, 246, 255);
            else
                row.DefaultCellStyle.BackColor = Color.White;
        }

        private void ShowLimitsDialog()
        {
            using (var f = new Form
            {
                Text = "Предельные и критичные размеры баз 1С (1CD / PostgreSQL / MS SQL)",
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(860, 540),
                MinimumSize = new Size(760, 480),
                Font = new Font("Segoe UI", 9.5f),
                BackColor = Color.FromArgb(248, 249, 251)
            })
            {
                int pad = 12;
                int w = f.ClientSize.Width - pad * 2;

                var lbl1 = new Label
                {
                    Text = "1. Файловый вариант (1Cv8.1CD) — предел действует отдельно на DATA, BLOB и INDEX каждой таблицы:",
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Location = new Point(pad, 10),
                    Size = new Size(w, 22),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                };

                var dt1 = new DataTable();
                dt1.Columns.Add("Формат", typeof(string));
                dt1.Columns.Add("Страница", typeof(string));
                dt1.Columns.Add("Предел 1 таблицы", typeof(string));
                dt1.Columns.Add("Критично (80%)", typeof(string));
                dt1.Columns.Add("Предел файла 1CD", typeof(string));
                dt1.Columns.Add("Назначение / комментарий", typeof(string));

                dt1.Rows.Add("8.2.14", "4 КБ", "4 ГБ", "3,2 ГБ", "16 ТБ", "Устаревший формат, падения при таблице > 3,2 ГБ");
                dt1.Rows.Add("8.3.8", "4 КБ", "4 ГБ", "3,2 ГБ", "16 ТБ", "Маленькие базы до ~3 ГБ");
                dt1.Rows.Add("8.3.8", "8 КБ", "8 ГБ", "6,4 ГБ", "32 ТБ", "Небольшие базы до ~6–7 ГБ");
                dt1.Rows.Add("8.3.8", "16 КБ", "16 ГБ", "12,8 ГБ", "64 ТБ", "Средние базы 8–15 ГБ");
                dt1.Rows.Add("8.3.8", "32 КБ", "32 ГБ", "25,6 ГБ", "128 ТБ", "Рекомендуется для баз 15–30 ГБ");
                dt1.Rows.Add("8.3.8", "64 КБ", "64 ГБ", "51,2 ГБ", "256 ТБ", "Максимум для 1CD (базы 30+ ГБ)");

                var g1 = new DataGridView
                {
                    Location = new Point(pad, 34),
                    Size = new Size(w, 185),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                    DataSource = dt1,
                    ReadOnly = true,
                    AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false,
                    RowHeadersVisible = false,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    BackgroundColor = Color.White
                };
                g1.DataBindingComplete += (s, e) =>
                {
                    if (g1.Columns.Count >= 6)
                    {
                        g1.Columns[0].FillWeight = 55;
                        g1.Columns[1].FillWeight = 60;
                        g1.Columns[2].FillWeight = 85;
                        g1.Columns[3].FillWeight = 80;
                        g1.Columns[4].FillWeight = 85;
                        g1.Columns[5].FillWeight = 200;
                    }
                    if (g1.Rows.Count > 0) g1.Rows[0].DefaultCellStyle.BackColor = Color.FromArgb(254, 243, 199);
                    if (g1.Rows.Count > 4) g1.Rows[4].DefaultCellStyle.BackColor = Color.FromArgb(240, 253, 244);
                };

                var lbl2 = new Label
                {
                    Text = "2. Клиент-серверный вариант (PostgreSQL / MS SQL Server):",
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Location = new Point(pad, 228),
                    Size = new Size(w, 22),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                };

                var dt2 = new DataTable();
                dt2.Columns.Add("СУБД", typeof(string));
                dt2.Columns.Add("Предел 1 таблицы", typeof(string));
                dt2.Columns.Add("Предел 1 БД", typeof(string));
                dt2.Columns.Add("Критично / на что смотреть", typeof(string));

                dt2.Rows.Add("PostgreSQL", "32 ТБ", "Не ограничен (ТБ)", "Мёртвые строки (bloat) и TOAST; после чистки в 1С нужен VACUUM FULL");
                dt2.Rows.Add("MS SQL Express", "как в таблице", "10 ГБ (только .mdf)", "Критично >= 9 ГБ (на 10 ГБ база встанет!); лог .ldf отдельно забивает диск");
                dt2.Rows.Add("MS SQL Standard / Ent.", "сотни ТБ", "524 ПБ", "Раздутие журнала .ldf в модели FULL без бэкапов лога");

                var g2 = new DataGridView
                {
                    Location = new Point(pad, 252),
                    Size = new Size(w, 130),
                    Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                    DataSource = dt2,
                    ReadOnly = true,
                    AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false,
                    RowHeadersVisible = false,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    BackgroundColor = Color.White
                };
                g2.DataBindingComplete += (s, e) =>
                {
                    if (g2.Columns.Count >= 4)
                    {
                        g2.Columns[0].FillWeight = 95;
                        g2.Columns[1].FillWeight = 80;
                        g2.Columns[2].FillWeight = 95;
                        g2.Columns[3].FillWeight = 230;
                    }
                    if (g2.Rows.Count > 1) g2.Rows[1].DefaultCellStyle.BackColor = Color.FromArgb(254, 226, 226);
                };

                var lblNote = new Label
                {
                    Text = "Важно: комфортный практический предел файловой 1С (1CD) — до 15–20 ГБ; выше рекомендуются PostgreSQL / MS SQL. После удаления данных в 1С размер файла уменьшается только после сжатия (ТиИ в Конфигураторе / VACUUM FULL / SHRINK).",
                    Location = new Point(pad, f.ClientSize.Height - 92),
                    Size = new Size(w, 42),
                    ForeColor = Color.FromArgb(51, 65, 85),
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
                };

                var btnClose = new Button
                {
                    Text = "Закрыть",
                    Location = new Point(f.ClientSize.Width - pad - 110, f.ClientSize.Height - 44),
                    Size = new Size(110, 32),
                    DialogResult = DialogResult.OK,
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Right
                };

                f.Controls.AddRange(new Control[] { lbl1, g1, lbl2, g2, lblNote, btnClose });
                f.AcceptButton = btnClose;
                f.CancelButton = btnClose;
                f.ShowDialog(this);
            }
        }
    }
}
