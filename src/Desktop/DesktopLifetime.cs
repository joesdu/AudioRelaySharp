using System.IO.Pipes;
using System.Runtime.InteropServices;
using AwAUI.Platform;
using AwAUI.UI;

namespace Relay;

// A stopped service must not prevent a second launch from restoring the
// settings window. The window and service have independent ownership locks.
internal sealed class DesktopLifetime : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly PosixSignalRegistration? terminate;
    readonly Task activation;
    Action? show, close;
    int requested;
    public bool Exiting => stop.IsCancellationRequested;

    public DesktopLifetime(string home)
    {
        if (!OperatingSystem.IsWindows())
            terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => { context.Cancel = true; Quit(); });
        var pipe = new NamedPipeServerStream(LocalControl.WindowEndpoint(home), PipeDirection.In, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        activation = Listen(pipe, stop.Token);
    }

    async Task Listen(NamedPipeServerStream pipe, CancellationToken token)
    {
        using (pipe)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    pipe.Disconnect();
                    Volatile.Write(ref requested, 1);
                    ShowPending();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (IOException) { }
            }
        }
    }

    public static int Activate(string home)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", LocalControl.WindowEndpoint(home), PipeDirection.Out,
                PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("This profile is already open. Check the system tray.");
            return 1;
        }
    }

    void ShowPending()
    {
        if (Volatile.Read(ref show) is { } activate && Interlocked.Exchange(ref requested, 0) != 0) activate();
    }

    public void Mount(Window window)
    {
        var dispatcher = Application.Current?.Platform.Backend?.Dispatcher;
        if (dispatcher == null) return;
        Volatile.Write(ref show, () => dispatcher.Post(window.BringToFront));
        Volatile.Write(ref close, () => dispatcher.Post(window.Close));
        if (Exiting) close?.Invoke();
        else ShowPending();
    }

    public void Quit()
    {
        stop.Cancel();
        Volatile.Read(ref close)?.Invoke();
    }

    public void Dispose()
    {
        terminate?.Dispose();
        stop.Cancel();
        activation.GetAwaiter().GetResult();
        stop.Dispose();
    }
}
