using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace ZapretGUI;

public sealed record TargetResult(string Name, string Http, string Tls12, string Tls13, double? PingMs);

public sealed class TestResults
{
    public string? Best { get; private set; }
    public DateTime When { get; private set; }
    readonly Dictionary<string, double> _ping = new();
    readonly Dictionary<string, List<TargetResult>> _targets = new();
    public double? PingFor(string n) => _ping.TryGetValue(n, out var v) ? v : null;
    public IReadOnlyList<TargetResult> TargetsFor(string n) => _targets.TryGetValue(n, out var v) ? v : Array.Empty<TargetResult>();

    public static TestResults? LoadLatest(string root)
    {
        try
        {
            var dir = Path.Combine(root, "utils", "test results");
            if (!Directory.Exists(dir)) return null;
            var file = new DirectoryInfo(dir).GetFiles("test_results_*.txt").OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
            if (file == null) return null;
            var r = new TestResults { When = file.LastWriteTime };
            string? cur = null;

            foreach (var line in File.ReadAllLines(file.FullName))
            {
                var m = Regex.Match(line, @"^Config:\s*(.+?)\s*\(Type:");
                if (m.Success) { cur = Path.GetFileNameWithoutExtension(m.Groups[1].Value.Trim()); r._targets[cur] = new List<TargetResult>(); continue; }
                m = Regex.Match(line, @"^Best strategy:\s*(.+)$");
                if (m.Success) { var b = Path.GetFileNameWithoutExtension(m.Groups[1].Value.Trim()); if (b.Length > 0) r.Best = b; continue; }
                m = Regex.Match(line, @"^Started\s*:\s*(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})");
                if (m.Success && DateTime.TryParse(m.Groups[1].Value, out var dt)) { r.When = dt; continue; }

                if (cur == null) continue;
                var tm = Regex.Match(line, @"^\s*([A-Za-z0-9]+)\s*:\s*(.*?)\s*\|\s*Ping:\s*(.+)$");
                if (!tm.Success) continue;
                string http = "", t12 = "", t13 = "";
                foreach (Match tok in Regex.Matches(tm.Groups[2].Value, @"([A-Za-z0-9.]+):([A-Za-z]+)"))
                {
                    var label = tok.Groups[1].Value; var st = tok.Groups[2].Value.ToUpperInvariant();
                    if (label == "HTTP") http = st; else if (label == "TLS1.2") t12 = st; else if (label == "TLS1.3") t13 = st;
                }
                double? ping = null;
                var pm = Regex.Match(tm.Groups[3].Value, @"([\d][\d\s.,]*)\s*ms");
                if (pm.Success && double.TryParse(pm.Groups[1].Value.Replace(" ", "").Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)) ping = ms;
                r._targets[cur].Add(new TargetResult(tm.Groups[1].Value, http, t12, t13, ping));
            }
            foreach (var (k, list) in r._targets)
            {
                var pings = list.Where(t => t.PingMs.HasValue).Select(t => t.PingMs!.Value).ToList();
                if (pings.Count > 0) r._ping[k] = pings.Average();
            }
            return r;
        }
        catch { return null; }
    }
}

public sealed class StrategyItem
{
    public required string Name { get; init; }
    public double? PingMs { get; init; }
    public bool IsBest { get; init; }
    public string PingText => PingMs is double p ? $"· {p:0} ms" : "";
    public Brush PingBrush => PingMs is double p ? (p < 80 ? Brushes.MediumSeaGreen : p < 200 ? Brushes.Goldenrod : Brushes.IndianRed) : Brushes.Gray;
    public override string ToString() => Name;
}