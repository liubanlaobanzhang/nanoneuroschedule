using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace NanoNeuroSchedule;

public static class Program
{
    public static string? StartupProtocolUri { get; private set; }

    [STAThread]
    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log($"AppDomain.UnhandledException: {e.ExceptionObject}");

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            EnsureUriProtocolRegistered();

            var isRedirect = DecideRedirection(args);
            if (!isRedirect)
            {
                Application.Start(p =>
                {
                    var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                    SynchronizationContext.SetSynchronizationContext(context);
                    _ = new App();
                });
            }
        }
        catch (Exception ex)
        {
            Log($"Main exception: {ex}");
        }

        return 0;
    }

    internal static void Log(string message)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "nanoneuro_startup.log");
            File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private static void EnsureUriProtocolRegistered()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return;

            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\nanoneuro");
            key.SetValue(string.Empty, "URL:NanoNeuro WorkBench Protocol");
            key.SetValue("URL Protocol", string.Empty);

            using var cmdKey = key.CreateSubKey(@"shell\open\command");
            cmdKey.SetValue(string.Empty, $"\"{exePath}\" \"%1\"");
        }
        catch
        {
            // Ignore registry errors in restricted environments.
        }
    }

    private static bool DecideRedirection(string[] args)
    {
        try
        {
            var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activatedArgs.Kind == ExtendedActivationKind.Protocol &&
                activatedArgs.Data is IProtocolActivatedEventArgs protocolArgs)
            {
                StartupProtocolUri = protocolArgs.Uri?.AbsoluteUri;
            }
            else if (args.Length > 0 && args[0].StartsWith("nanoneuro://", StringComparison.OrdinalIgnoreCase))
            {
                StartupProtocolUri = args[0];
            }

            var mainInstance = AppInstance.FindOrRegisterForKey("NanoNeuroSchedule_SingleInstance");
            if (!mainInstance.IsCurrent)
            {
                mainInstance.RedirectActivationToAsync(activatedArgs).AsTask().GetAwaiter().GetResult();
                return true;
            }

            mainInstance.Activated += OnMainInstanceActivated;
            return false;
        }
        catch
        {
            // Fallback for unpackaged dev runs where AppLifecycle redirection may not apply.
            if (args.Length > 0 && args[0].StartsWith("nanoneuro://", StringComparison.OrdinalIgnoreCase))
            {
                StartupProtocolUri = args[0];
            }
            return false;
        }
    }

    private static void OnMainInstanceActivated(object? sender, AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.Protocol &&
            args.Data is IProtocolActivatedEventArgs protocolArgs &&
            protocolArgs.Uri is not null)
        {
            App.HandleIncomingProtocolUri(protocolArgs.Uri.AbsoluteUri);
        }
        else
        {
            App.BringMainWindowToFront();
        }
    }
}
