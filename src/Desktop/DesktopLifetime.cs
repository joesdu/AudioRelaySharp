using System.Runtime.InteropServices;
using AwAUI.Platform;
using AwAUI.UI;

namespace Relay;

// A service started without a display waits without creating a window or
// renderer. A later launch on the same desktop attaches the full Studio to
// that instance. The platform event loop must run on the original main thread.
internal sealed class DesktopLifetime : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly TaskCompletionSource<bool> open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly PosixSignalRegistration? terminate;
    Action? show, close;
    readonly bool console;
    public bool Exiting => stop.IsCancellationRequested;
    public bool Background { get; }
    public CancellationToken Token => stop.Token;

    public DesktopLifetime(bool serve, bool tui)
    {
        Background = serve;
        console = serve || tui;
        if (console) Console.CancelKeyPress += Interrupt;
        if (!OperatingSystem.IsWindows())
            terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => { context.Cancel = true; Quit(); });
    }

    void Interrupt(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        Quit();
    }

    public void Mount(Window window)
    {
        var dispatcher = Application.Current?.Platform.Backend?.Dispatcher;
        if (dispatcher == null) return;
        Volatile.Write(ref show, () => dispatcher.Post(window.BringToFront));
        Volatile.Write(ref close, () => dispatcher.Post(window.Close));
        if (Exiting) close?.Invoke();
    }

    public void Show()
    {
#if LINUX_DESKTOP
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_SOCKET")))
            throw new InvalidOperationException("This service has no display. Use tui or restart it in a graphical session.");
#endif
        open.TrySetResult(true);
        Volatile.Read(ref show)?.Invoke();
    }

    public void Quit()
    {
        stop.Cancel();
        open.TrySetResult(false);
        Volatile.Read(ref close)?.Invoke();
    }

    public bool WaitForGui(string home, AudioService service, out int code)
    {
        code = 0;
        if (Background)
        {
            Console.WriteLine($"AudioRelaySharp {ReleaseUpdates.Installed} ready • {home}");
            Console.WriteLine("Use status, gui, tui or shutdown from another terminal.");
            if (service.Engine.Status.Length > 0) Console.Error.WriteLine(Terminal.Plain(service.Engine.Status));
        }
        else
        {
            var terminal = Task.Run(() => Terminal.RunAsync(home, stop.Token, service));
            if (Task.WhenAny(open.Task, terminal).GetAwaiter().GetResult() == terminal)
            {
                code = terminal.GetAwaiter().GetResult();
                return false;
            }
        }
        return open.Task.GetAwaiter().GetResult() && !Exiting;
    }

    public void Dispose()
    {
        if (console) Console.CancelKeyPress -= Interrupt;
        terminate?.Dispose();
        stop.Cancel();
        stop.Dispose();
    }
}
