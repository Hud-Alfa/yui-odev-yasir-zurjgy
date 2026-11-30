using System.Net;
using System.Net.Sockets;

namespace PaySync.IntegrationTests;

/// <summary>
/// Forwards TCP connections to a server. Once frozen it keeps them open but passes no more
/// data, like a server that hangs.
/// </summary>
internal sealed class FreezableProxy : IDisposable
{
    private readonly CancellationTokenSource _stopped = new();
    private readonly TaskCompletionSource _stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _host;
    private readonly int _port;
    private volatile bool _frozen;

    public FreezableProxy(string host, int port)
    {
        _host = host;
        _port = port;
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Completes when the frozen proxy first holds back data.</summary>
    public Task Stalled => _stalled.Task;

    public void Freeze() => _frozen = true;

    public void Dispose()
    {
        _stopped.Cancel();
        _listener.Dispose();
        _stopped.Dispose();
    }

    private async Task AcceptAsync()
    {
        var ct = _stopped.Token;
        while (!ct.IsCancellationRequested)
        {
            _ = ForwardAsync(await _listener.AcceptTcpClientAsync(ct), ct);
        }
    }

    private async Task ForwardAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        using (var server = new TcpClient())
        {
            await server.ConnectAsync(_host, _port, ct);
            await Task.WhenAny(
                PumpAsync(client.GetStream(), server.GetStream(), ct),
                PumpAsync(server.GetStream(), client.GetStream(), ct));
        }
    }

    private async Task PumpAsync(NetworkStream from, NetworkStream to, CancellationToken ct)
    {
        var buffer = new byte[8192];
        int read;
        while ((read = await from.ReadAsync(buffer, ct)) > 0)
        {
            if (_frozen)
            {
                _stalled.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            await to.WriteAsync(buffer.AsMemory(0, read), ct);
        }
    }
}
