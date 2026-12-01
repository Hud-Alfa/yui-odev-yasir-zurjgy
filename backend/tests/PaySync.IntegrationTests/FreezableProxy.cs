using System.Net;
using System.Net.Sockets;

namespace PaySync.IntegrationTests;

// TCP bağlantılarını bir sunucuya yönlendirir. Dondurulunca bağlantıları açık tutar ama veri geçirmez,
// takılan sunucu gibi. Commit yanıtlarını da kaybedebilir; istemci işe yarayıp yaramadığını bilemez.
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

    public Task Stalled => _stalled.Task;

    public bool LosesCommitAnswers { get; init; }

    /// <summary>COMMIT sunucuya iletilir, hemen ardından bağlantı kapanır; sunucu COMMIT'i sürdürür.</summary>
    public bool DropsAtCommit { get; init; }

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
            var (committing, dropping) = (false, false);
            await Task.WhenAny(
                PumpAsync(client.GetStream(), server.GetStream(), Request, () => dropping, ct),
                PumpAsync(server.GetStream(), client.GetStream(), _ => !committing, () => false, ct));

            bool Request(ReadOnlyMemory<byte> data)
            {
                // Metnin sonuyla: transaction'lar READ COMMITTED ile başlar.
                var isCommit = data.Span.IndexOf("COMMIT\0"u8) >= 0;
                (committing, dropping) = (LosesCommitAnswers && isCommit, DropsAtCommit && isCommit);
                return true;
            }
        }
    }

    private async Task PumpAsync(
        NetworkStream from,
        NetworkStream to,
        Func<ReadOnlyMemory<byte>, bool> isForwarded,
        Func<bool> endsAfterWrite,
        CancellationToken ct)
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

            if (!isForwarded(buffer.AsMemory(0, read)))
            {
                return;
            }

            await to.WriteAsync(buffer.AsMemory(0, read), ct);
            if (endsAfterWrite())
            {
                return;
            }
        }
    }
}
