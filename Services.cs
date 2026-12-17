using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZapretGUI;

public sealed class AppConfig
{
    public string? ZapretPath { get; set; }
    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZapretGUI");
    static string FilePath => Path.Combine(Dir, "config.json");
    public static AppConfig Load()
    {
        try { return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

public sealed class TestRunner
{
    Process? _p;
    public event Action<string>? Output;
    public event Action? Exited;
    public bool Running => _p is { HasExited: false };

    static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[A-Za-z]|\x1B\][^\x07]*(\x07|\x1B\\)", RegexOptions.Compiled);

    public void Start(string root)
    {
        if (Running) return;
        var script = Path.Combine(root, "utils", "test zapret.ps1").Replace("'", "''");
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add($"[Console]::OutputEncoding=[Text.Encoding]::UTF8; & '{script}'");
        _p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _p.OutputDataReceived += (_, e) => { if (e.Data != null) Output?.Invoke(Ansi.Replace(e.Data, "")); };
        _p.ErrorDataReceived += (_, e) => { if (e.Data != null) Output?.Invoke("[stderr] " + Ansi.Replace(e.Data, "")); };
        _p.Exited += (_, _) =>
        {
            try { _p.WaitForExit(); } catch { } // гарантируем, что весь вывод обработан до сигнала завершения
            Exited?.Invoke();
        };
        _p.Start();
        _p.BeginOutputReadLine(); _p.BeginErrorReadLine();
    }
    public void Send(string line) { try { _p?.StandardInput.WriteLine(line); _p?.StandardInput.Flush(); } catch { } }
    public void Stop() { try { _p?.Kill(true); } catch { } }
}