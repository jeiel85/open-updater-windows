using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

namespace WpfAutoUpdater;

public partial class App : Application
{
    private static Mutex? _instanceMutex;
    private static bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        var installDir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule?.FileName)
                         ?? AppDomain.CurrentDomain.BaseDirectory;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(installDir.ToLowerInvariant())));
        var mutexName = $"Local\\OpenUpdater_{hash[..16]}";

        _instanceMutex = new Mutex(true, mutexName, out _ownsMutex);

        if (!_ownsMutex)
        {
            MessageBox.Show(
                "이미 OpenUpdater가 실행 중입니다.\n기존 창을 확인해 주세요.",
                "중복 실행 방지",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_instanceMutex != null)
        {
            try { if (_ownsMutex) _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
        base.OnExit(e);
    }
}
