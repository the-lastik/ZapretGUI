using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;
using Path = System.IO.Path;

namespace ZapretGUI;

public partial class MainWindow : Window
{
    readonly AppConfig _cfg = AppConfig.Load();
    readonly TestRunner _runner = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    ZapretEngine? _z;
    TestResults? _results;
    ReleaseInfo? _updateRel;
    WinForms.NotifyIcon? _tray;
    bool _loading = true, _exit, _balloonShown, _pulseOn, _spinOn, _testPulseOn, _updating, _testFinalized;
    string _pattern = "standard";
    bool _answeredType, _answeredMode, _testDone;
    string? _currentList, _lastError;
    DateTime _testStart;

    static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
    static readonly Brush BGreen = new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80));
    static readonly Brush BYellow = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
    static readonly Brush BRed = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
    static readonly Brush BMain = new SolidColorBrush(Color.FromRgb(0xEA, 0xEA, 0xEA));
    static readonly Brush BDim = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));

    static readonly (string title, string body)[] Kb =
    {
        ("🎮 Game Filter", "Обход для игр и приложений, использующих UDP/TCP на портах выше 1023.\n\nРежимы:\n• disabled — выключено (рекомендуется, если игры не нужны);\n• all — обход и TCP, и UDP;\n• tcp / udp — только выбранный протокол.\n\nПосле изменения режима перезапустите стратегию. Если игра ломается — верните disabled и IPSet в none."),
        ("📺 YouTube WS", "Дополнительный профиль для загрузки видео YouTube (googlevideo.com).\n\nРежимы:\n• disabled — без доп. профиля;\n• ws-disorder / ws-disorder2 — «перемешивание» пакетов;\n• ws-fake — подмена фейковыми пакетами.\n\nЕсли видео тормозит или не грузится — попробуйте другой режим и перезапустите стратегию."),
        ("🌐 IPSet Filter", "Определяет, какие IP попадают под обход:\n• none — никакие IP не проверяются (безопасно);\n• loaded — IP проверяются по списку ipset-all.txt;\n• any — любой IP попадает под фильтр.\n\nРежим any может ломать обычные сайты — не используйте его постоянно. Для игр добавляйте нужные IP в ipset-all.txt."),
        ("🧭 Стратегии", "Каждый general*.bat — отдельный способ обхода (ALT, FAKE, SIMPLE FAKE и т.д.). Работоспособность зависит от провайдера и времени.\n\nВстроенный тест прогоняет все стратегии и выбирает лучшую по доступности серверов и ping. Лучшая подсвечивается и может автозапускаться."),
        ("🛡 WinDivert", "Драйвер перехвата трафика, необходимый для работы zapret. Антивирусы часто помечают его как RiskTool — добавьте папку zapret в исключения.\n\nКнопка «Полное выключение» останавливает winws и выгружает драйвер WinDivert."),
        ("🚀 Служба и автозапуск", "Галочка «Автозапуск стратегии» ставит выбранную стратегию как службу Windows: она стартует при загрузке ПК от SYSTEM, до входа в систему и без запроса UAC.\n\nСнятие галочки удаляет службу (аналог service.bat → Remove Services)."),
    };

    public MainWindow()
    {
        InitializeComponent();
        Opacity = 0;
        Loaded += (_, _) => { Anim(this, OpacityProperty, 1, 350); Anim(RootShift, TranslateTransform.YProperty, 0, 420); };
        PowerBtn.MouseEnter += (_, _) => { Anim(PowerScale, ScaleTransform.ScaleXProperty, 1.06, 150); Anim(PowerScale, ScaleTransform.ScaleYProperty, 1.06, 150); };
        PowerBtn.MouseLeave += (_, _) => { Anim(PowerScale, ScaleTransform.ScaleXProperty, 1.0, 150); Anim(PowerScale, ScaleTransform.ScaleYProperty, 1.0, 150); };

        _runner.Output += s => Dispatcher.Invoke(() => ProcessTestLine(s));
        _runner.Exited += () => Dispatcher.Invoke(() =>
        {
            if (_testFinalized) return;
            StopSpin(); SetTestUi(false);
            StdPatternBtn.IsEnabled = true; DpiPatternBtn.IsEnabled = true; TestStopBtn.IsEnabled = false;
            ReloadResults(auto: true, hint: true);
            bool success = _testDone || (_results != null && _results.When >= _testStart.AddSeconds(-3));
            if (success) FinalizeTest();
            else { TestNow.Text = "⚠ Тест не завершён"; TestHint.Text = _lastError ?? "Возможно, не хватило прав или произошла ошибка"; UpdatePowerArea(); RefreshStatus(); }
        });

        InitTray();
        PathBox.Text = _cfg.ZapretPath ?? @"C:\zapret";
        _timer.Tick += (_, _) => RefreshStatus();
        if (ZapretEngine.ValidateFolder(_cfg.ZapretPath).ok) EnterApp(_cfg.ZapretPath!);
    }

    static void Anim(object target, DependencyProperty prop, double to, int ms)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease };
        ((IAnimatable)target).BeginAnimation(prop, a);
    }

    void EnterApp(string root)
    {
        _loading = true;
        _cfg.ZapretPath = root; _cfg.Save();
        _z = new ZapretEngine(root);
        _z.Log += s => Dispatcher.Invoke(() => Say(s));
        GameBox.ItemsSource = new[] { "disabled", "all", "tcp", "udp" };
        WsBox.ItemsSource = new[] { "disabled", "ws-fake", "ws-disorder", "ws-disorder2" };
        IpsetBox.ItemsSource = new[] { "none", "loaded", "any" };
        SyncSettings();
        ReloadResults(auto: true);
        TrayNotifyBox.IsChecked = _cfg.ShowTrayBalloon;
        AppAutoStartBox.IsChecked = _z.AppAutoStartEnabled();
        WelcomeOverlay.Visibility = Visibility.Collapsed;
        _loading = false;
        Say($"📁 Папка zapret: {root}");
        _ = LoadVersionAsync();
        _timer.Start();
        RefreshStatus();
    }

    async Task LoadVersionAsync()
    {
        var local = _z!.LocalVersion();
        var rel = await GitHub.GetLatestAsync();
        if (rel == null) { VersionNote.Text = $"Версия: {local ?? "?"} · не удалось проверить обновление"; UpdateBtn.Visibility = Visibility.Collapsed; return; }
        bool ok = local != null && Version.TryParse(local, out var lv) && Version.TryParse(rel.Version, out var rv) && lv >= rv;
        if (ok) { VersionNote.Text = $"Версия: {local} · актуальная ✅"; UpdateBtn.Visibility = Visibility.Collapsed; }
        else { _updateRel = rel; VersionNote.Text = $"Версия: {local ?? "?"} · доступна {rel.Version}"; UpdateBtn.Visibility = Visibility.Visible; }
    }

    void ReloadResults(bool auto, bool hint = false)
    {
        if (_z == null) return;
        _results = TestResults.LoadLatest(_z.Root);
        var items = _z.Strategies().Select(n => new StrategyItem { Name = n, PingMs = _results?.PingFor(n) }).ToList();
        _loading = true;
        StrategyBox.ItemsSource = items;
        StrategyItem? pick = null;
        if (auto && _results?.Best is string b) pick = items.FirstOrDefault(i => i.Name == b);
        if (pick != null)
        {
            var ms = _results!.PingFor(pick.Name);
            AutoPickNote.Text = $"🤖 Выбрано автоматически по тесту от {_results.When:dd.MM HH:mm}" + (ms is double p ? $" · ~{p:0} ms" : "");
            AutoPickNote.Foreground = BGreen; AutoPickNote.Visibility = Visibility.Visible;
        }
        else
        {
            var inst = _z.InstalledStrategy();
            pick = items.FirstOrDefault(i => i.Name == inst) ?? items.FirstOrDefault();
            AutoPickNote.Visibility = Visibility.Collapsed;
        }
        if (pick != null) StrategyBox.SelectedItem = pick;
        _loading = false;
        if (hint && pick != null && _z.ServiceInstalled() && _z.InstalledStrategy() != pick.Name) ShowRestartHint();
        UpdatePowerArea(); UpdateAvailability();
    }

    void Say(string s) { LogBox.AppendText(s + "\n"); LogBox.ScrollToEnd(); }
    string Strategy => ((StrategyItem)StrategyBox.SelectedItem).Name;

    void Guard(Action a)
    {
        try { a(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Zapret GUI", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { SyncSettings(); RefreshStatus(); }
    }

    void SyncSettings()
    {
        if (_z == null) return;
        _loading = true;
        GameBox.SelectedItem = _z.GameFilterMode();
        var ws = _z.YoutubeWsMode;
        WsBox.SelectedItem = ((string[])WsBox.ItemsSource).Contains(ws) ? ws : "ws-disorder";
        IpsetBox.SelectedItem = _z.IpsetMode();
        _loading = false;
    }

    void SetTitle(string t)
    {
        if (StatusTitle.Text == t) return;
        StatusTitle.Text = t; StatusTitle.Opacity = 0.25; Anim(StatusTitle, OpacityProperty, 1, 300);
    }

    void RefreshStatus()
    {
        if (_z == null) return;
        bool testing = _runner.Running;
        bool svcRun = _z.ServiceRunning(), man = _z.ManualRunning(), run = svcRun || man;
        if (testing) { SetTitle("Идёт тестирование…"); StatusSub.Text = "проверка стратегий, подождите"; }
        else
        {
            SetTitle(run ? "Zapret запущен" : "Zapret остановлен");
            var curName = svcRun ? _z.InstalledStrategy() : (StrategyBox.SelectedItem as StrategyItem)?.Name;
            var ping = curName != null ? _results?.PingFor(curName) : null;
            var baseTxt = svcRun ? $"служба · {curName}" : man ? "ручной режим" : (_results == null ? "сначала проведите тест" : "нажмите кнопку питания");
            StatusSub.Text = baseTxt + (ping is double p ? $" · ~{p:0} ms" : "");
            PowerBg.Fill = (Brush)FindResource(run ? "PowerOnBrush" : "PowerOffBrush");
            if (run && !_pulseOn) { PowerGlow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.5, 1, TimeSpan.FromSeconds(1.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }); _pulseOn = true; }
            else if (!run && _pulseOn) { PowerGlow.BeginAnimation(DropShadowEffect.OpacityProperty, null); PowerGlow.Opacity = 0; _pulseOn = false; }
        }
        UpdatePowerArea();
        FullKillBtn.Visibility = (!testing && _z.WinDivertRunning()) ? Visibility.Visible : Visibility.Collapsed;
        _loading = true; ServiceAutoStartBox.IsChecked = _z.ServiceInstalled(); _loading = false;
    }

    void UpdatePowerArea()
    {
        bool testing = _runner.Running, hasResults = _results != null;
        PowerBtn.Visibility = (!testing && hasResults) ? Visibility.Visible : Visibility.Collapsed;
        TestFirstBtn.Visibility = (!testing && !hasResults) ? Visibility.Visible : Visibility.Collapsed;
        TestingPulseBtn.Visibility = testing ? Visibility.Visible : Visibility.Collapsed;
        if (testing && !_testPulseOn) { TestingPulseBtn.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromSeconds(1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }); _testPulseOn = true; }
        else if (!testing && _testPulseOn) { TestingPulseBtn.BeginAnimation(OpacityProperty, null); TestingPulseBtn.Opacity = 1; _testPulseOn = false; }
    }

    void ShowRestartHint()
    {
        if (_z == null || !(_z.ServiceInstalled() || _z.ManualRunning())) return;
        if (RestartBanner.Visibility == Visibility.Visible) return;
        RestartBanner.Visibility = Visibility.Visible; RestartBanner.Opacity = 0; BannerShift.Y = -8;
        Anim(RestartBanner, OpacityProperty, 1, 250); Anim(BannerShift, TranslateTransform.YProperty, 0, 300);
    }

    void Power_Click(object s, RoutedEventArgs e) => Guard(() =>
    {
        if (_z!.ServiceRunning() || _z.ManualRunning())
        {
            if (_z.ServiceInstalled()) { _z.StopService(); Say("⏹ Служба остановлена"); }
            else { _z.Stop(); Say("⏹ Обход остановлен"); }
        }
        else if (_z.ServiceInstalled()) { _z.StartService(); Say("▶ Служба запущена"); }
        else _z.Start(Strategy);
    });

    void FullKill_Click(object s, RoutedEventArgs e) => Guard(() => { _z!.FullShutdown(); RestartBanner.Visibility = Visibility.Collapsed; });

    void ServiceAutoStart_Click(object s, RoutedEventArgs e)
    {
        if (_loading || _z == null) return;
        Guard(() =>
        {
            if (ServiceAutoStartBox.IsChecked == true) { _z.InstallService(Strategy); Say("🛠 Служба установлена — стратегия будет стартовать при загрузке ПК"); }
            else { _z.RemoveServices(); Say("🧹 Служба удалена (Remove Services)"); }
        });
    }

    void Strategy_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || _z == null) return;
        var best = _results?.Best; var name = (StrategyBox.SelectedItem as StrategyItem)?.Name;
        if (best != null && name == best) { AutoPickNote.Text = "🤖 лучшая по тесту"; AutoPickNote.Foreground = BGreen; }
        else { AutoPickNote.Text = "выбрано вручную"; AutoPickNote.Foreground = BDim; }
        AutoPickNote.Visibility = Visibility.Visible;
        UpdateAvailability(); ShowRestartHint();
    }
    void Game_Changed(object s, SelectionChangedEventArgs e) { if (!_loading && _z != null) Guard(() => { _z.SetGameFilter((string)GameBox.SelectedItem); ShowRestartHint(); }); }
    void Ws_Changed(object s, SelectionChangedEventArgs e) { if (!_loading && _z != null) Guard(() => { _z.SetYoutubeWs((string)WsBox.SelectedItem); ShowRestartHint(); }); }
    void Ipset_Changed(object s, SelectionChangedEventArgs e) { if (!_loading && _z != null) Guard(() => { _z.SetIpsetMode((string)IpsetBox.SelectedItem); ShowRestartHint(); }); }

    void Restart_Click(object s, RoutedEventArgs e) => Guard(() =>
    {
        if (_z!.ServiceInstalled()) _z.InstallService(Strategy); else _z.Start(Strategy);
        RestartBanner.Visibility = Visibility.Collapsed; Say("🔄 Перезапущено с новыми настройками");
    });

    void OpenTest_Click(object s, RoutedEventArgs e)
    {
        if (_z == null) return;
        TestNow.Text = "Выберите тип проверки"; TestHint.Text = "Стандартная — сайты и ping · DPI — проверка блокировок";
        TestProgress.Value = 0; TestProgressLabel.Text = "";
        TestPanel.Visibility = Visibility.Visible; TestSplitter.Visibility = Visibility.Visible;
        MainRow.Height = new GridLength(1, GridUnitType.Star); TestRow.Height = new GridLength(1, GridUnitType.Star);
        ApplyConsoleLimits();
        TestPanel.Opacity = 0; TestShift.Y = 16;
        Anim(TestPanel, OpacityProperty, 1, 300); Anim(TestShift, TranslateTransform.YProperty, 0, 350);
        StdPatternBtn.IsEnabled = true; DpiPatternBtn.IsEnabled = true;
        TestStopBtn.IsEnabled = false; TestSpinner.Visibility = Visibility.Collapsed;
    }

    void Pattern_Click(object s, RoutedEventArgs e)
    {
        if (_z == null || _runner.Running) return;
        _pattern = (string)((Button)s).Tag;
        if (_z.ServiceInstalled())
        {
            if (MessageBox.Show("Для теста нужно временно удалить службу zapret. Удалить и начать?", "Тест", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _z.RemoveServices();
        }
        _answeredType = false; _answeredMode = false; _testDone = false; _testFinalized = false; _lastError = null; _testStart = DateTime.Now;
        TestNow.Text = "Запуск теста…"; TestHint.Text = "";
        TestProgress.Value = 0; TestProgressLabel.Text = "";
        StdPatternBtn.IsEnabled = false; DpiPatternBtn.IsEnabled = false; TestStopBtn.IsEnabled = true;
        TestSpinner.Visibility = Visibility.Visible;
        TestSpinAngle.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        _spinOn = true;
        SetTestUi(true); UpdatePowerArea();
        _runner.Start(_z.Root);
        Say($"🧪 Запущен тест: {(_pattern == "dpi" ? "Проверка DPI" : "Стандартная проверка")}");
    }

    void SetTestUi(bool running)
    {
        TestRunBtn.IsEnabled = !running; ServiceAutoStartBox.IsEnabled = !running; FullKillBtn.IsEnabled = !running;
        StrategyBox.IsEnabled = !running; GameBox.IsEnabled = !running; WsBox.IsEnabled = !running; IpsetBox.IsEnabled = !running;
    }
    void StopSpin()
    {
        if (_spinOn) { TestSpinAngle.BeginAnimation(RotateTransform.AngleProperty, null); _spinOn = false; }
        TestSpinner.Visibility = Visibility.Collapsed;
    }

    void ProcessTestLine(string line)
    {
        if (!_answeredType && line.Contains("Select test type")) { _answeredType = true; _runner.Send(_pattern == "dpi" ? "2" : "1"); }
        else if (!_answeredMode && line.Contains("Select test run mode")) { _answeredMode = true; _runner.Send("1"); }
        if (line.Contains("[ERROR]")) _lastError = line.Trim();
        var m = Regex.Match(line, @"\[(\d+)/(\d+)\]\s*(.+)");
        if (m.Success)
        {
            int n = int.Parse(m.Groups[1].Value), total = int.Parse(m.Groups[2].Value);
            TestProgress.Value = total > 0 ? n * 100.0 / total : 0; TestProgressLabel.Text = $"{n}/{total}";
            TestNow.Text = $"Тестируем стратегию: {Path.GetFileNameWithoutExtension(m.Groups[3].Value.Trim())}";
            TestHint.Text = "это может занять несколько минут";
        }
        if (line.Contains("All tests finished")) { TestProgress.Value = 100; _testDone = true; TestNow.Text = "Готово ✅"; TestHint.Text = "сохраняем результаты…"; }
        if (line.Contains("Results saved to")) FinalizeTest();
    }

    void FinalizeTest()
    {
        if (_testFinalized) return;
        _testFinalized = true;
        _runner.Stop(); _z?.RestoreTestIpset();
        StopSpin(); SetTestUi(false);
        ReloadResults(auto: true, hint: true);
        Say(_results?.Best is string b ? $"✅ Тест завершён · лучшая стратегия: {b}" : "✅ Тест завершён");
        CloseTestPanel(); ApplyBestAndStart();
    }

    void TestStop_Click(object s, RoutedEventArgs e) { if (_runner.Running) { _runner.Stop(); Say("⚠ Тест прерван"); } }
    void TestClose_Click(object s, RoutedEventArgs e) => CloseTestPanel();
    void CloseTestPanel()
    {
        _runner.Stop(); StopSpin();
        TestPanel.Visibility = Visibility.Collapsed; TestSplitter.Visibility = Visibility.Collapsed;
        TestRow.Height = new GridLength(0); MainRow.Height = new GridLength(1, GridUnitType.Star);
        ApplyConsoleLimits(); SetTestUi(false); UpdatePowerArea(); RefreshStatus();
    }

    void ApplyBestAndStart()
    {
        if (_z == null) return;
        var best = _results?.Best;
        var name = best != null && StrategyBox.Items.Cast<StrategyItem>().Any(i => i.Name == best) ? best : (StrategyBox.SelectedItem as StrategyItem)?.Name;
        if (name == null) return;
        try { _z.InstallService(name); Say($"🚀 Автозапуск: {name} установлена и запущена"); }
        catch (Exception ex) { Say("⚠ Автозапуск не удался: " + ex.Message); }
        RefreshStatus();
    }

    void ConsoleArea_SizeChanged(object s, SizeChangedEventArgs e) => ApplyConsoleLimits();
    void ApplyConsoleLimits()
    {
        if (TestPanel.Visibility != Visibility.Visible)
        {
            MainRow.MinHeight = 0; MainRow.MaxHeight = double.PositiveInfinity;
            TestRow.MinHeight = 0; TestRow.MaxHeight = double.PositiveInfinity; return;
        }
        double h = ConsoleArea.ActualHeight; if (h <= 0) return;
        double min = h * 0.25, max = h * 0.5;
        MainRow.MinHeight = min; MainRow.MaxHeight = max; TestRow.MinHeight = min; TestRow.MaxHeight = max;
    }

    // 🌳 Дерево доступности серверов из test results
    static string GroupOf(string n) => n.Contains("DNS") ? "DNS" : n.StartsWith("Discord") ? "Discord" : n.StartsWith("YouTube") ? "YouTube" : n.StartsWith("Google") ? "Google" : n.StartsWith("Cloudflare") ? "Cloudflare" : "Прочее";
    static int Rank(TargetResult t)
    {
        int r = 0; bool has = false;
        foreach (var s in new[] { t.Http, t.Tls12, t.Tls13 }) { if (s.Length == 0) continue; has = true; r = Math.Max(r, s == "OK" ? 0 : s == "UNSUP" ? 1 : 2); }
        if (!has) r = t.PingMs.HasValue ? 0 : 2;
        return r;
    }
    static Brush WorstBrush(int w) => w == 0 ? BGreen : w == 1 ? BYellow : BRed;
    static Brush StatusBrush(string s) => s == "OK" ? BGreen : s == "UNSUP" ? BYellow : BRed;

    void UpdateAvailability()
    {
        AvailabilityTree.Items.Clear();
        var name = (StrategyBox.SelectedItem as StrategyItem)?.Name;
        var targets = name != null ? _results?.TargetsFor(name) : null;
        if (targets == null || targets.Count == 0)
        {
            AvailabilityTree.Items.Add(new TreeViewItem { Header = new TextBlock { Text = "нет данных — запустите тест", FontSize = 11, Foreground = BDim } });
            return;
        }
        var groups = new Dictionary<string, List<TargetResult>>();
        foreach (var t in targets)
        {
            var g = GroupOf(t.Name);
            if (!groups.TryGetValue(g, out var l)) { l = new List<TargetResult>(); groups[g] = l; }
            l.Add(t);
        }
        foreach (var (g, list) in groups)
        {
            int worst = 0; double sum = 0; int n = 0;
            foreach (var t in list) { worst = Math.Max(worst, Rank(t)); if (t.PingMs is double p) { sum += p; n++; } }
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = WorstBrush(worst), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            head.Children.Add(new TextBlock { Text = g, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = BMain, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = n > 0 ? $"· {sum / n:0} ms" : "· —", FontSize = 11, Foreground = BDim, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var node = new TreeViewItem { Header = head, IsExpanded = true };
            foreach (var t in list) node.Items.Add(new TreeViewItem { Header = LeafHeader(t) });
            AvailabilityTree.Items.Add(node);
        }
    }

    static WrapPanel LeafHeader(TargetResult t)
    {
        var wp = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        wp.Children.Add(new TextBlock { Text = t.Name, FontSize = 11, Foreground = BMain, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        bool has = t.Http.Length > 0 || t.Tls12.Length > 0 || t.Tls13.Length > 0;
        if (has)
        {
            foreach (var (lab, st) in new[] { ("HTTP", t.Http), ("TLS1.2", t.Tls12), ("TLS1.3", t.Tls13) })
                if (st.Length > 0)
                    wp.Children.Add(new TextBlock { Text = $"{lab}:{st}", FontSize = 10, Foreground = StatusBrush(st), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        else wp.Children.Add(new TextBlock { Text = "ping", FontSize = 10, Foreground = BDim, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        wp.Children.Add(new TextBlock { Text = t.PingMs is double p ? $"{p:0} ms" : "timeout", FontSize = 10, Foreground = t.PingMs.HasValue ? BGreen : BRed, VerticalAlignment = VerticalAlignment.Center });
        return wp;
    }

    // ⚙️ Системные настройки
    void TrayNotify_Click(object s, RoutedEventArgs e) { _cfg.ShowTrayBalloon = TrayNotifyBox.IsChecked == true; _cfg.Save(); }
    void AppAutoStart_Click(object s, RoutedEventArgs e)
    {
        if (_z == null) return;
        Guard(() => { _z.SetAppAutoStart(AppAutoStartBox.IsChecked == true); _cfg.AppAutoStart = AppAutoStartBox.IsChecked == true; _cfg.Save(); Say(AppAutoStartBox.IsChecked == true ? "🚀 Приложение добавлено в автозапуск Windows" : "🧹 Автозапуск приложения удалён"); });
    }
    void ChangePath_Click(object s, RoutedEventArgs e)
    {
        var dlg = new WinForms.FolderBrowserDialog { Description = "Новая папка zapret" };
        if (dlg.ShowDialog() != WinForms.DialogResult.OK) return;
        var (ok, err) = ZapretEngine.ValidateFolder(dlg.SelectedPath);
        if (!ok) { MessageBox.Show(err, "Zapret GUI", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        EnterApp(dlg.SelectedPath);
    }

    // 📚 База знаний
    void Knowledge_Click(object s, RoutedEventArgs e)
    {
        KbPanel.Children.Clear();
        foreach (var (title, body) in Kb)
        {
            var b = new Button { Style = (Style)FindResource("Ghost"), Content = title, Tag = body, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Stretch };
            b.Click += (_, _) => KbText.Text = body;
            KbPanel.Children.Add(b);
        }
        KbText.Text = Kb[0].body;
        KnowledgeOverlay.Visibility = Visibility.Visible;
    }
    void KnowledgeClose_Click(object s, RoutedEventArgs e) => KnowledgeOverlay.Visibility = Visibility.Collapsed;

    // 📂 Списки
    void Lists_Click(object s, RoutedEventArgs e)
    {
        if (_z == null) return;
        FilesPanel.Children.Clear();
        foreach (var f in Directory.GetFiles(Path.Combine(_z.Root, "lists"), "*.txt").OrderBy(x => x))
        {
            var b = new Button { Style = (Style)FindResource("Ghost"), Content = Path.GetFileName(f), Tag = f, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Stretch };
            b.Click += File_Click; FilesPanel.Children.Add(b);
        }
        ListsOverlay.Visibility = Visibility.Visible;
        if (FilesPanel.Children.Count > 0) LoadList((string)((Button)FilesPanel.Children[0]).Tag);
    }
    void File_Click(object s, RoutedEventArgs e) => LoadList((string)((Button)s).Tag);
    void LoadList(string path)
    {
        _currentList = path; ListFileName.Text = Path.GetFileName(path);
        try { ListEditor.Text = File.ReadAllText(path); } catch (Exception ex) { ListEditor.Text = "⚠ " + ex.Message; }
        ListStatus.Text = "";
    }
    void ListSave_Click(object s, RoutedEventArgs e)
    {
        if (_currentList == null) return;
        try { File.WriteAllText(_currentList, ListEditor.Text); ListStatus.Text = "сохранено ✓"; ShowRestartHint(); }
        catch (Exception ex) { ListStatus.Text = "⚠ " + ex.Message; }
    }
    void ListsClose_Click(object s, RoutedEventArgs e) => ListsOverlay.Visibility = Visibility.Collapsed;

    // 👋 Оверлей
    void ReleasesLink_Click(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(GitHub.ReleasesPage) { UseShellExecute = true });
    async void Download_Click(object s, RoutedEventArgs e)
    {
        DownloadBtn.IsEnabled = false;
        var prog = new Progress<string>(t => DownloadStatus.Text = t);
        try
        {
            DownloadStatus.Text = "Получаем сведения о релизе…";
            var rel = await GitHub.GetLatestAsync();
            if (rel == null || rel.ZipUrl.Length == 0) { DownloadStatus.Text = "⚠ Не удалось получить релиз — откройте страницу релизов."; return; }
            var zip = await GitHub.DownloadZipAsync(rel.ZipUrl, prog);
            DownloadStatus.Text = "Распаковка…";
            var target = Directory.Exists(@"C:\zapret") ? @"C:\zapret-new" : @"C:\zapret";
            var folder = await Task.Run(() => GitHub.Extract(zip, target));
            PathBox.Text = folder;
            var (ok, err) = ZapretEngine.ValidateFolder(folder);
            DownloadStatus.Text = ok ? $"✅ Распаковано в {folder}. Нажмите «Продолжить»." : "⚠ " + err;
        }
        catch (Exception ex) { DownloadStatus.Text = "⚠ Ошибка: " + ex.Message; }
        finally { DownloadBtn.IsEnabled = true; }
    }
    void Browse_Click(object s, RoutedEventArgs e)
    {
        var dlg = new WinForms.FolderBrowserDialog { Description = "Папка zapret (service.bat, general*.bat, bin)" };
        if (dlg.ShowDialog() == WinForms.DialogResult.OK) PathBox.Text = dlg.SelectedPath;
    }
    void Continue_Click(object s, RoutedEventArgs e)
    {
        var path = PathBox.Text.Trim();
        var (ok, err) = ZapretEngine.ValidateFolder(path);
        if (!ok) { WelcomeError.Text = "⚠ " + err; return; }
        WelcomeError.Text = ""; EnterApp(path);
    }
    void PathBox_KeyDown(object s, KeyEventArgs e) { if (e.Key == Key.Enter) Continue_Click(s, e); }
    void OverlayExit_Click(object s, RoutedEventArgs e) { _exit = true; Close(); }

    // ⬆ Обновление
    void Update_Click(object s, RoutedEventArgs e)
    {
        if (_updateRel == null) return;
        UpdateTitle.Text = $"Обновление до {_updateRel.Version}"; UpdateStatus.Text = "";
        UpdateOverlay.Visibility = Visibility.Visible;
    }
    void UpdateKeep_Click(object s, RoutedEventArgs e) => _ = DoUpdate(false);
    void UpdateDelete_Click(object s, RoutedEventArgs e) => _ = DoUpdate(true);
    void UpdateCancel_Click(object s, RoutedEventArgs e) { if (!_updating) UpdateOverlay.Visibility = Visibility.Collapsed; }
    async Task DoUpdate(bool deleteOld)
    {
        if (_z == null || _updateRel == null || _updating) return;
        _updating = true; UpdateKeepBtn.IsEnabled = false; UpdateDeleteBtn.IsEnabled = false;
        var prog = new Progress<string>(t => UpdateStatus.Text = t);
        var oldRoot = _z.Root;
        try
        {
            UpdateStatus.Text = "Останавливаем zapret…"; _z.RemoveServices(); _z.FullShutdown();
            UpdateStatus.Text = "Загрузка новой версии…";
            var zip = await GitHub.DownloadZipAsync(_updateRel.ZipUrl, prog);
            UpdateStatus.Text = "Распаковка…";
            var folder = await Task.Run(() => GitHub.Extract(zip, $@"C:\zapret-{_updateRel.Version}"));
            UpdateStatus.Text = "Переносим ваши списки и настройки…";
            await Task.Run(() => GitHub.MigrateUserData(oldRoot, folder));
            if (deleteOld) { UpdateStatus.Text = "Удаляем старую папку…"; await Task.Run(() => { try { Directory.Delete(oldRoot, true); } catch { } }); }
            UpdateOverlay.Visibility = Visibility.Collapsed;
            EnterApp(folder);
            Say($"⬆ Обновлено до {_updateRel.Version}{(deleteOld ? " · старая папка удалена" : " · старая папка сохранена")}");
            if (_results?.Best != null) ApplyBestAndStart();
        }
        catch (Exception ex) { UpdateStatus.Text = "⚠ Ошибка: " + ex.Message; }
        finally { _updating = false; UpdateKeepBtn.IsEnabled = true; UpdateDeleteBtn.IsEnabled = true; }
    }

    void TitleBar_Drag(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }
    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object s, RoutedEventArgs e) => HideToTray();
    void HideToTray()
    {
        Hide(); ShowInTaskbar = false;
        if (_cfg.ShowTrayBalloon && !_balloonShown) { _balloonShown = true; _tray?.ShowBalloonTip(2500, "Zapret GUI", "Приложение в трее — обход продолжает работать", WinForms.ToolTipIcon.Info); }
    }
    void ShowFromTray() { Show(); ShowInTaskbar = true; WindowState = WindowState.Normal; Activate(); }

    void InitTray()
    {
        _tray = new WinForms.NotifyIcon { Icon = Drawing.SystemIcons.Shield, Visible = true, Text = "Zapret GUI" };
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Открыть", null, (_, _) => Dispatcher.Invoke(ShowFromTray));
        menu.Items.Add("Остановить обход", null, (_, _) => Dispatcher.Invoke(() => Guard(() => { if (_z == null) return; if (_z.ServiceInstalled()) _z.StopService(); else _z.Stop(); })));
        menu.Items.Add("🛑 Полное выключение", null, (_, _) => Dispatcher.Invoke(() => Guard(() => _z?.FullShutdown())));
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(() => { _exit = true; _runner.Stop(); _tray!.Visible = false; Close(); }));
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFromTray);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_exit) { e.Cancel = true; HideToTray(); }
        else _tray?.Dispose();
        base.OnClosing(e);
    }
}