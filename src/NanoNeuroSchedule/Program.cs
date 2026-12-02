using System.IO.Pipes;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace NanoNeuroSchedule;

public static class Program
{
    private const string UriIpcPipeName = "NanoNeuroSchedule_UriIpc_v1";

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
        var incomingUri = ExtractProtocolUriFromArgs(args);
        try
        {
            var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activatedArgs.Kind == ExtendedActivationKind.Protocol &&
                activatedArgs.Data is IProtocolActivatedEventArgs protocolArgs &&
                protocolArgs.Uri is not null)
            {
                incomingUri = protocolArgs.Uri.AbsoluteUri;
            }
            else if (string.IsNullOrWhiteSpace(incomingUri) &&
                     activatedArgs.Kind == ExtendedActivationKind.Launch &&
                     activatedArgs.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launchArgs)
            {
                incomingUri = ExtractProtocolUriFromCommandLine(launchArgs.Arguments);
            }

            StartupProtocolUri = incomingUri;

            var mainInstance = AppInstance.FindOrRegisterForKey("NanoNeuroSchedule_SingleInstance");
            if (!mainInstance.IsCurrent)
            {
                if (!string.IsNullOrWhiteSpace(incomingUri) && TrySendUriToPrimaryInstance(incomingUri))
                {
                    return true;
                }

                mainInstance.RedirectActivationToAsync(activatedArgs).AsTask().GetAwaiter().GetResult();
                return true;
            }

            StartUriIpcServer();
            mainInstance.Activated += OnMainInstanceActivated;
            return false;
        }
        catch (Exception ex)
        {
            Log($"DecideRedirection fallback: {ex.Message}");
            StartupProtocolUri ??= incomingUri;
            if (!string.IsNullOrWhiteSpace(StartupProtocolUri) && TrySendUriToPrimaryInstance(StartupProtocolUri))
            {
                return true;
            }
            StartUriIpcServer();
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
        else if (args.Kind == ExtendedActivationKind.Launch &&
                 args.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launchArgs)
        {
            var uri = ExtractProtocolUriFromCommandLine(launchArgs.Arguments);
            if (!string.IsNullOrWhiteSpace(uri))
            {
                App.HandleIncomingProtocolUri(uri);
                return;
            }
            App.BringMainWindowToFront();
        }
        else
        {
            App.BringMainWindowToFront();
        }
    }

    private static string? ExtractProtocolUriFromArgs(string[] args)
    {
        foreach (var raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var candidate = raw.Trim().Trim('"', '\'');
            if (candidate.StartsWith("nanoneuro://", StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }
        return null;
    }

    private static string? ExtractProtocolUriFromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        int idx = commandLine.IndexOf("nanoneuro://", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;

        int end = idx;
        while (end < commandLine.Length &&
               !char.IsWhiteSpace(commandLine[end]) &&
               commandLine[end] is not '"' and not '\'')
        {
            end++;
        }

        var extracted = commandLine[idx..end].Trim();
        return extracted.StartsWith("nanoneuro://", StringComparison.OrdinalIgnoreCase) ? extracted : null;
    }

    private static bool TrySendUriToPrimaryInstance(string uri)
    {
        try
        {
            AllowSetForegroundWindow(unchecked((uint)-1));
            using var client = new NamedPipeClientStream(".", UriIpcPipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine(uri.Trim());
            return true;
        }
        catch (Exception ex)
        {
            Log($"TrySendUriToPrimaryInstance failed: {ex.Message}");
            return false;
        }
    }

    private static void StartUriIpcServer()
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        UriIpcPipeName,
                        PipeDirection.In,
                        4,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync();
                    using var reader = new StreamReader(server, new UTF8Encoding(false));
                    var line = await reader.ReadLineAsync();
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        App.HandleIncomingProtocolUri(line.Trim());
                    }
                    else
                    {
                        App.BringMainWindowToFront();
                    }
                }
                catch (Exception ex)
                {
                    Log($"URI IPC server error: {ex.Message}");
                    await Task.Delay(250);
                }
            }
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);
}
