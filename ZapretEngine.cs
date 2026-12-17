using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ZapretGUI;

public sealed class ZapretEngine
{
    public string Root { get; }
    string Bin   => Path.Combine(Root, "bin");
    string Lists => Path.Combine(Root, "lists");
    string Lua   => Path.Combine(Root, "lua");
    string Utils => Path.Combine(Root, "utils");
    string Winws => Path.Combine(Bin, File.Exists(Path.Combine(Bin, "winws2.exe")) ? "winws2.exe" : "winws.exe");

    Process? _proc;
    public event Action<string>? Log;

    public ZapretEngine(string root) => Root = root;

    // ---------- 📋 Стратегии ----------
    public List<string> Strategies()
    {
        var list = Directory.GetFiles(Root, "general*.bat").Select(Path.GetFileNameWithoutExtension).ToList();
        return list.OrderBy(n => Regex.Replace(n!, @"\d+", m => m.Value.PadLeft(8, '0'))).ToList()!;
    }

    // Парсинг bat ровно как в service.bat: берём строку start ... winws2.exe и продолжения через ^
    public string BuildArgs(string strategy, bool forService)
    {
        var sb = new StringBuilder();
        bool capture = false;
        foreach (var raw in File.ReadAllLines(Path.Combine(Root, strategy + ".bat"), Encoding.UTF8))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue; // for /f в service.bat тоже пропускает пустые строки
            if (!capture)
            {
                if (!line.StartsWith("start ", StringComparison.OrdinalIgnoreCase)) continue;
                int i = line.IndexOf("winws2.exe", StringComparison.OrdinalIgnoreCase), len = 10;
                if (i < 0) { i = line.IndexOf("winws.exe", StringComparison.OrdinalIgnoreCase); len = 9; }
                if (i < 0) continue;
                line = line[(i + len)..].TrimStart('"', ' ');
                capture = true;
            }
            bool cont = line.EndsWith('^');
            if (cont) line = line[..^1];
            sb.Append(line.Trim()).Append(' ');
            if (!cont) break;
        }
        if (!capture) throw new InvalidOperationException($"В {strategy}.bat не найден запуск winws");

        var (gt, gu) = GamePorts();
        string bin   = forService ? @".\"         : Bin + @"\";
        string lists = forService ? @"..\lists\"  : Lists + @"\";
        string lua   = forService ? @"..\lua\"    : Lua + @"\";
        var (wsOpts, wsProfile) = WsArgs(lua);

        var s = sb.ToString()
            .Replace("%BIN%", bin).Replace("%LISTS%", lists).Replace("%LUA%", lua)
            .Replace("%GameFilterTCP%", gt).Replace("%GameFilterUDP%", gu).Replace("%GameFilter%", gt)
            .Replace("%YoutubeWSOptions%", wsOpts).Replace("%YoutubeWSProfile%", wsProfile);
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    // Токенизация с учётом кавычек: --hostlist="C:\path\list.txt" -> один аргумент
    static List<string> Tokenize(string s) =>
        Regex.Matches(s, @"(?:[^\s""]|""[^""]*"")+").Select(m => m.Value.Replace("\"", "")).ToList();

    // ---------- ▶️ Ручной запуск ----------
public void Start(string strategy)
{
    if (ServiceRunning()) throw new InvalidOperationException("Служба zapret уже запущена — сначала удалите её (конфликт WinDivert)");
    Stop();
    EnsureUserLists();
    Run("netsh", "interface", "tcp", "set", "global", "timestamps=enabled");

    var psi = new ProcessStartInfo(Winws)
    {
        WorkingDirectory = Bin, UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardOutput = true, RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
    };
    foreach (var t in Tokenize(BuildArgs(strategy, false))) psi.ArgumentList.Add(t);
    _proc = Process.Start(psi)!;
    // 🤫 читаем поток (иначе winws заблокируется), но НЕ выводим сырой лог в GUI
    _proc.OutputDataReceived += (_, _) => { };
    _proc.ErrorDataReceived += (_, _) => { };
    _proc.BeginOutputReadLine(); _proc.BeginErrorReadLine();
    Log?.Invoke($"▶ Запущена стратегия: {strategy}");
}

    public void Stop()
    {
        foreach (var n in new[] { "winws2", "winws" })
            foreach (var p in Process.GetProcessesByName(n))
                try { p.Kill(true); p.WaitForExit(3000); } catch { }
        _proc = null;
    }

    public bool ManualRunning() =>
        Process.GetProcessesByName("winws2").Length > 0 || Process.GetProcessesByName("winws").Length > 0;

    // ---------- 🛠 Служба ----------
    public bool ServiceRunning() => Sc("query", "zapret").Contains("RUNNING");

    public string? InstalledStrategy()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret");
        return k?.GetValue("zapret-discord-youtube") as string;
    }

    public void InstallService(string strategy)
    {
        EnsureUserLists();
        Run("netsh", "interface", "tcp", "set", "global", "timestamps=enabled");
        Stop();
        Sc("stop", "zapret"); Sc("delete", "zapret");
        // Формат binPath один в один как в service.bat: кавычки аргументов -> \"
        var args = BuildArgs(strategy, true).Replace("\"", "\\\"");
        Sc("create", "zapret", "binPath=", $"\"{Winws}\" --chdir {args}", "DisplayName=", "zapret", "start=", "auto");
        Sc("description", "zapret", "Zapret DPI bypass software");
        Sc("start", "zapret");
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret", true);
        k?.SetValue("zapret-discord-youtube", strategy);
        Log?.Invoke($"🛠 Служба установлена: {strategy}");
    }

    public void RemoveServices()
    {
        Stop();
        Sc("stop", "zapret");     Sc("delete", "zapret");
        Sc("stop", "WinDivert");  Sc("delete", "WinDivert");
        Sc("stop", "WinDivert14"); Sc("delete", "WinDivert14");
        Log?.Invoke("🧹 Службы zapret/WinDivert удалены");
    }

    // ---------- ⚙️ Game Filter (utils\game_filter.enabled) ----------
    (string mode, string tcp, string udp) GameCfg()
    {
        string mode = "disabled", tcp = "1024-65535", udp = "1024-65535";
        var f = Path.Combine(Utils, "game_filter.enabled");
        if (File.Exists(f))
            foreach (var l in File.ReadAllLines(f))
            {
                var p = l.Split('=', 2); if (p.Length != 2) continue;
                var k = p[0].Trim().ToLowerInvariant(); var v = p[1].Trim();
                if (k == "mode" && v.Length > 0) mode = v.ToLowerInvariant();
                if (k == "tcp"  && v.Length > 0) tcp = v;
                if (k == "udp"  && v.Length > 0) udp = v;
            }
        if (mode is not ("all" or "tcp" or "udp")) mode = "disabled";
        return (mode, tcp, udp);
    }
    public string GameFilterMode() => GameCfg().mode;
    public void SetGameFilter(string mode)
    {
        var c = GameCfg(); Directory.CreateDirectory(Utils);
        File.WriteAllLines(Path.Combine(Utils, "game_filter.enabled"), new[] { $"mode={mode}", $"tcp={c.tcp}", $"udp={c.udp}" });
    }
    (string, string) GamePorts()
    {
        var (m, t, u) = GameCfg();
        return m switch { "all" => (t, u), "tcp" => (t, "12"), "udp" => ("12", u), _ => ("12", "12") };
    }

    // ---------- 📺 YouTube WS (utils\youtube_ws.enabled) ----------
    public string YoutubeWsMode
    {
        get
        {
            var f = Path.Combine(Utils, "youtube_ws.enabled");
            if (File.Exists(f))
                foreach (var l in File.ReadAllLines(f))
                {
                    var p = l.Split('=', 2);
                    if (p.Length == 2 && p[0].Trim() == "mode") return p[1].Trim();
                }
            return "ws-disorder"; // дефолт как в service.bat
        }
    }
    public void SetYoutubeWs(string mode)
    {
        Directory.CreateDirectory(Utils);
        File.WriteAllText(Path.Combine(Utils, "youtube_ws.enabled"), $"mode={mode}\n");
    }
    (string, string) WsArgs(string lua)
    {
        var mode = YoutubeWsMode;
        string actions = mode switch
        {
            "ws-fake"     => "--lua-desync=fake:blob=gz:tcp_seq=-10000:tcp_ack=-66000:ip_id=zero:repeats=5 --lua-desync=multidisorder:pos=1,midsld:ip_id=zero",
            "ws-disorder" => "--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero",
            "ws-disorder2"=> "--lua-desync=multidisorder:pos=1,sld+2,midsld+2,endhost-3:ip_id=zero",
            _ => ""
        };
        if (actions.Length == 0) return ("", "");
        string extra = mode == "ws-fake" ? " --blob=gz:0x00000000" : "";
        string opts = $"--wf-tcp-empty=1 --ipcache-hostname=1 --lua-init=@\"{lua}wssize-compensate.lua\" --lua-init=@\"{lua}wssize-retry.lua\"{extra}";
        string profile = $"--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all --in-range=-s1 --lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x --lua-desync=wssize:wsize=1:scale=1 --payload=tls_client_hello {actions} --new";
        return (opts, profile);
    }

    // ---------- 🌐 IPSet Filter (none / loaded / any) ----------
    public string IpsetMode()
    {
        var f = Path.Combine(Lists, "ipset-all.txt");
        if (!File.Exists(f)) return "none";
        var t = File.ReadAllText(f);
        if (t.Trim().Length == 0) return "any";
        return t.Contains("203.0.113.113/32") ? "none" : "loaded";
    }
    public void SetIpsetMode(string mode)
    {
        var f = Path.Combine(Lists, "ipset-all.txt"); var b = f + ".backup";
        var cur = IpsetMode();
        if (mode == cur) return;
        if (mode == "loaded")
        {
            if (!File.Exists(b)) throw new InvalidOperationException("Нет резервной копии — сначала обновите список ipset");
            File.Copy(b, f, true); File.Delete(b);
        }
        else
        {
            if (cur == "loaded") File.Copy(f, b, true);
            File.WriteAllText(f, mode == "none" ? "203.0.113.113/32\n" : "");
        }
    }

    // ---------- 🔧 Утилиты ----------
    void EnsureUserLists()
    {
        Directory.CreateDirectory(Lists);
        void Ensure(string n, string c) { var p = Path.Combine(Lists, n); if (!File.Exists(p)) File.WriteAllText(p, c); }
        Ensure("ipset-exclude-user.txt", "203.0.113.113/32\n");
        Ensure("list-general-user.txt", "# Never leave this file empty\ndomain.example.abc\n");
        Ensure("list-exclude-user.txt", "domain.example.abc\n");
    }
    static string Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(10000);
        return o;
    }
    static string Sc(params string[] a) => Run("sc.exe", a);

// ✅ Валидация папки (пункты 6–7)
    public static (bool ok, string error) ValidateFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return (false, "Папка не существует");
        if (!File.Exists(Path.Combine(path, "service.bat"))) return (false, "В папке нет service.bat");
        if (Directory.GetFiles(path, "general*.bat").Length == 0) return (false, "В папке нет general*.bat");
        var bin = Path.Combine(path, "bin");
        if (!Directory.Exists(bin)) return (false, "Нет подпапки bin");
        if (!File.Exists(Path.Combine(bin, "winws2.exe")) && !File.Exists(Path.Combine(bin, "winws.exe")))
            return (false, "В bin нет winws2.exe / winws.exe");
        return (true, "");
    }

    // 🛠 Для галочки автозапуска и кнопки питания
    public bool ServiceInstalled() => Sc("query", "zapret").Contains("SERVICE_NAME");
    public void StartService() => Sc("start", "zapret");
    public void StopService() => Sc("stop", "zapret");

    // 🛑 Полное выключение: процесс + драйвер WinDivert (службу zapret НЕ удаляем — автозапуск сохраняется)
    public void FullShutdown()
    {
        Stop();
        Sc("stop", "zapret");
        Sc("stop", "WinDivert");   Sc("delete", "WinDivert");
        Sc("stop", "WinDivert14"); Sc("delete", "WinDivert14");
        Log?.Invoke("🛑 Полное выключение: winws остановлен, драйвер WinDivert выгружен");
    }

    public bool WinDivertRunning() =>
        Sc("query", "WinDivert").Contains("RUNNING") || Sc("query", "WinDivert14").Contains("RUNNING");

    public string? LocalVersion()
    {
        try
        {
            var svc = Path.Combine(Root, "service.bat");
            if (File.Exists(svc))
                foreach (var line in File.ReadLines(svc))
                    if (line.Contains("LOCAL_VERSION="))
                        return Regex.Match(line, @"LOCAL_VERSION=([^""\s]+)").Groups[1].Value.Trim();
            var f = Path.Combine(Root, ".service", "version.txt");
            return File.Exists(f) ? File.ReadAllText(f).Trim() : null;
        }
        catch { return null; }
    }

    public void RestoreTestIpset()
    {
        try
        {
            var f = Path.Combine(Lists, "ipset-all.txt");
            var b = Path.Combine(Lists, "ipset-all.txt.test-backup.txt");
            if (File.Exists(b)) { File.Copy(b, f, true); File.Delete(b); }
            var flag = Path.Combine(Root, "ipset_switched.flag");
            if (File.Exists(flag)) File.Delete(flag);
        }
        catch { }
    }

    static int RunCode(string exe, params string[] args)
{
    var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var a in args) psi.ArgumentList.Add(a);
    using var p = Process.Start(psi)!;
    p.WaitForExit(8000);
    return p.ExitCode;
}
public bool AppAutoStartEnabled() => RunCode("schtasks", "/Query", "/TN", "ZapretGUI") == 0;
public void SetAppAutoStart(bool on)
{
    if (on) Run("schtasks", "/Create", "/TN", "ZapretGUI", "/TR", $"\"{Environment.ProcessPath}\"", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F");
    else Run("schtasks", "/Delete", "/TN", "ZapretGUI", "/F");
}
}