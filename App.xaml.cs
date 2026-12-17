using System.Threading;
using System.Windows;

namespace ZapretGUI;

public partial class App : Application
{
    Mutex? _mutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, "ZapretGUI_SingleInstance", out bool createdNew);
        if (!createdNew) { Shutdown(); return; } // 🚫 защита от второго экземпляра/двух иконок в трее
        base.OnStartup(e);
    }
}