using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PaySync.IntegrationTests;

/// <summary>Just enough of an SMTP server to accept an email. It listens on loopback only.</summary>
internal sealed class SmtpCatcher : IDisposable
{
    private readonly CancellationTokenSource _stopped = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<CaughtEmail> _emails = [];

    public SmtpCatcher()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Waits for the oldest email to this address that was not taken yet.</summary>
    public async Task<CaughtEmail> TakeAsync(string address)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            lock (_emails)
            {
                if (_emails.Find(e => e.Recipients.Contains($"<{address}>")) is { } email)
                {
                    _emails.Remove(email);
                    return email;
                }
            }

            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), "No email arrived.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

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
            _ = ReceiveAsync(await _listener.AcceptTcpClientAsync(ct), ct);
        }
    }

    private async Task ReceiveAsync(TcpClient client, CancellationToken ct)
    {
        using var connection = client;
        using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
        var recipients = new List<string>();
        await ReplyAsync("220 test");
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
            {
                recipients.Add(line[8..].Split(' ')[0]);
            }
            else if (line == "DATA")
            {
                await ReplyAsync("354 go on");
                var data = new StringBuilder();
                while (await reader.ReadLineAsync(ct) is { } part && part != ".")
                {
                    data.Append(part).Append('\n');
                }

                lock (_emails)
                {
                    _emails.Add(new CaughtEmail([.. recipients], data.ToString()));
                }
            }

            await ReplyAsync(line == "QUIT" ? "221 bye" : "250 ok");
        }

        ValueTask ReplyAsync(string reply) => client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(reply + "\r\n"), ct);
    }
}

internal sealed record CaughtEmail(string[] Recipients, string Data)
{
    public string Headers => Data[..Data.IndexOf("\n\n", StringComparison.Ordinal)];

    public string Code => Regex.Match(Data[Headers.Length..], "[0-9]{6}").Value;
}
