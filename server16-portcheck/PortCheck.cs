// Проверка «виден ли порт из интернета» для окна публикации ИИ-Агента oblako.tech.
// Служба Windows на сервере 16. Слушает через http.sys ТОЛЬКО адреса
//   http://16.oblako.tech:80/pc/  и  https://16.oblako.tech:443/pc/
// (IIS и служба Kontakt не трогаются: остальные пути http.sys отдаёт как раньше).
//
// Запрос:  GET /pc/?port=18302,19580
// Сервер берёт IP, с которого ПРИШЁЛ сам запрос (адрес клиента), и пробует
// подключиться к нему обратно по этим портам. Чужой адрес указать нельзя: это
// не сканер, клиент проверяет только самого себя.
// Ответ JSON: {"ip":"89.232.37.102","ports":[{"port":18302,"state":"open"},{"port":19580,"state":"refused"}]}
//   open    - порт виден из интернета (кто-то слушает, проброс есть)
//   refused - адрес достижим, но порт закрыт (нет проброса / сервер не слушает наружу)
//   timeout - ответа нет (фаервол молча отбросил или адрес недостижим)
// Сборка: csc.exe /target:exe /out:PortCheck.exe /r:System.ServiceProcess.dll PortCheck.cs  (C# 5, .NET 4.8)
// Проверка без службы: PortCheck.exe console http://127.0.0.1:18742/pc/
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.ServiceProcess;
using System.Text;
using System.Threading;

class PortCheck : ServiceBase
{
    const string DataDir = @"C:\ProgramData\PortCheck";
    static string[] Prefixes = { "http://16.oblako.tech:80/pc/", "https://16.oblako.tech:443/pc/" };
    const int ConnectTimeoutMs = 3000;   // сколько ждём ответа от порта клиента
    const int MaxPorts = 4;              // не больше портов за один запрос
    const int MinGapMs = 1500;           // не чаще одного запроса в 1,5 с с одного IP

    static HttpListener listener;
    static readonly object logLock = new object();
    static readonly object rlLock = new object();
    static readonly Dictionary<string, DateTime> lastSeen = new Dictionary<string, DateTime>();

    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "console")
        {
            if (args.Length > 1) { Prefixes = new string[args.Length - 1]; Array.Copy(args, 1, Prefixes, 0, args.Length - 1); }
            StartListening();
            Console.WriteLine("Слушаю: " + string.Join(" ", Prefixes));
            if (Console.ReadLine() == null) Thread.Sleep(Timeout.Infinite);
            try { listener.Stop(); } catch { }
            return;
        }
        ServiceBase.Run(new PortCheck());
    }

    public PortCheck() { ServiceName = "PortCheck"; }
    protected override void OnStart(string[] args) { StartListening(); }
    protected override void OnStop() { try { listener.Stop(); } catch { } }

    static void StartListening()
    {
        Directory.CreateDirectory(DataDir);
        listener = new HttpListener();
        listener.IgnoreWriteExceptions = true;
        foreach (string p in Prefixes) listener.Prefixes.Add(p);
        listener.Start();
        Log("START " + string.Join(" ", Prefixes));
        Thread th = new Thread(delegate ()
        {
            while (listener.IsListening)
            {
                try
                {
                    HttpListenerContext ctx = listener.GetContext();
                    ThreadPool.QueueUserWorkItem(delegate (object o) { Handle((HttpListenerContext)o); }, ctx);
                }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { Log("ACCEPT " + ex.Message); }
            }
        });
        th.IsBackground = true;
        th.Start();
    }

    // Адрес клиента: по умолчанию тот, с кем установлено соединение.
    // X-Forwarded-For берём ТОЛЬКО если запрос пришёл с localhost (т.е. через свой же прокси),
    // иначе клиент мог бы подсунуть чужой адрес и превратить службу в сканер.
    static IPAddress ClientIp(HttpListenerContext ctx)
    {
        IPAddress peer = ctx.Request.RemoteEndPoint.Address;
        if (IPAddress.IsLoopback(peer))
        {
            string xff = ctx.Request.Headers["X-Forwarded-For"];
            if (!string.IsNullOrEmpty(xff))
            {
                string[] parts = xff.Split(',');
                IPAddress a;
                if (IPAddress.TryParse(parts[parts.Length - 1].Trim(), out a)) return a;
            }
        }
        return peer;
    }

    // Внутренние и служебные адреса не проверяем: обратный коннект должен идти только в интернет.
    static bool Private(IPAddress a)
    {
        if (IPAddress.IsLoopback(a)) return true;
        if (a.AddressFamily != AddressFamily.InterNetwork) return true;  // только IPv4
        byte[] x = a.GetAddressBytes();
        return x[0] == 10 || x[0] == 0
            || (x[0] == 172 && x[1] >= 16 && x[1] <= 31)
            || (x[0] == 192 && x[1] == 168)
            || (x[0] == 169 && x[1] == 254)
            || (x[0] == 100 && x[1] >= 64 && x[1] <= 127)   // CGNAT провайдера
            || x[0] >= 224;                                 // multicast/reserved
    }

    static bool TooOften(string ip)
    {
        lock (rlLock)
        {
            DateTime now = DateTime.UtcNow, last;
            if (lastSeen.TryGetValue(ip, out last) && (now - last).TotalMilliseconds < MinGapMs) return true;
            lastSeen[ip] = now;
            if (lastSeen.Count > 5000) lastSeen.Clear();   // не растём бесконечно
            return false;
        }
    }

    static void Handle(HttpListenerContext ctx)
    {
        try
        {
            IPAddress ip = ClientIp(ctx);
            string path = ctx.Request.Url.AbsolutePath;
            if (!path.TrimEnd('/').EndsWith("/pc", StringComparison.OrdinalIgnoreCase))
            { Send(ctx, 404, "{\"error\":\"not found\"}"); return; }

            if (Private(ip)) { Send(ctx, 400, "{\"error\":\"private address\"}"); return; }
            if (TooOften(ip.ToString())) { Send(ctx, 429, "{\"error\":\"too often\"}"); return; }

            List<int> ports = ParsePorts(ctx.Request.QueryString["port"]);
            if (ports.Count == 0) { Send(ctx, 400, "{\"error\":\"no ports\"}"); return; }

            var sb = new StringBuilder();
            sb.Append("{\"ip\":\"").Append(ip).Append("\",\"ports\":[");
            for (int i = 0; i < ports.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"port\":").Append(ports[i]).Append(",\"state\":\"").Append(Probe(ip, ports[i])).Append("\"}");
            }
            sb.Append("]}");
            Log("CHECK " + ip + " " + string.Join(",", ports.ConvertAll(p => p.ToString()).ToArray()));
            Send(ctx, 200, sb.ToString());
        }
        catch (Exception ex) { Log("HANDLE " + ex.Message); try { Send(ctx, 500, "{\"error\":\"server\"}"); } catch { } }
    }

    static List<int> ParsePorts(string s)
    {
        var r = new List<int>();
        if (string.IsNullOrEmpty(s)) return r;
        foreach (string part in s.Split(','))
        {
            int p;
            if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out p)
                && p >= 1 && p <= 65535 && !r.Contains(p))
            { r.Add(p); if (r.Count >= MaxPorts) break; }
        }
        return r;
    }

    // Пытаемся открыть TCP-соединение к клиенту на его порт.
    static string Probe(IPAddress ip, int port)
    {
        var client = new TcpClient();
        try
        {
            IAsyncResult ar = client.BeginConnect(ip, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(ConnectTimeoutMs))
                return "timeout";
            client.EndConnect(ar);
            return "open";
        }
        catch (SocketException ex)
        {
            if (ex.SocketErrorCode == SocketError.ConnectionRefused) return "refused";
            if (ex.SocketErrorCode == SocketError.TimedOut) return "timeout";
            return "refused";   // host unreachable и прочее трактуем как «порт недоступен»
        }
        catch { return "timeout"; }
        finally { try { client.Close(); } catch { } }
    }

    static void Send(HttpListenerContext ctx, int code, string json)
    {
        byte[] b = Encoding.UTF8.GetBytes(json);
        ctx.Response.StatusCode = code;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.Headers["Cache-Control"] = "no-store";
        ctx.Response.ContentLength64 = b.Length;
        ctx.Response.OutputStream.Write(b, 0, b.Length);
        ctx.Response.OutputStream.Close();
    }

    static void Log(string s)
    {
        try
        {
            lock (logLock)
                File.AppendAllText(Path.Combine(DataDir, "log.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + s + Environment.NewLine, Encoding.UTF8);
        }
        catch { }
    }
}
