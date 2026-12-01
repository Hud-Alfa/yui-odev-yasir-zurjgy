using System.Collections.Concurrent;
using System.Data.Common;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using PaySync.Api;
using PaySync.Application.Auditing;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Payments;
using PaySync.Infrastructure.Persistence;

namespace PaySync.IntegrationTests;

// Api'nin gerçek servislerini ve pipeline'ını bu süreçte barındırır; saatine ve veritabanı çağrılarına ulaşmak için.
internal sealed class PaymentApi : IAsyncDisposable
{
    private readonly WebApplication _app;

    private PaymentApi(WebApplication app) => _app = app;

    public HttpClient Http { get; } = new();

    public TestClock Clock { get; private init; } = null!;

    public DatabaseFaults Faults { get; private init; } = null!;

    public LogCatcher Log { get; private init; } = null!;

    /// <summary>İstemcisi bağlantıyı kesen ilk istekte tamamlanır.</summary>
    public TaskCompletionSource Disconnected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IServiceProvider Services => _app.Services;

    public PaymentRecovery Recovery => Services.GetRequiredService<PaymentRecovery>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Varsayılanlar uzun: yarış testlerinde zaman aşımı sonuca karışmaz, recovery yalnızca elle çalışır.
    public static async Task<PaymentApi> StartAsync(
        string connection, params (string Name, string Value)[] settings)
    {
        var clock = new TestClock();
        var faults = new DatabaseFaults();
        var log = new LogCatcher();
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { ApplicationName = typeof(ApiSetup).Assembly.GetName().Name });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PaySync"] = connection,
            ["Jwt:Issuer"] = TestJwt.Issuer,
            ["Jwt:Audience"] = TestJwt.Audience,
            ["Jwt:SigningKey"] = TestJwt.Key,
            ["CodeKeys:ActiveId"] = "k1",
            ["CodeKeys:Keys:k1"] = TestKeys.Code,
            ["PinKeys:ActiveId"] = "k1",
            ["PinKeys:Keys:k1"] = TestKeys.Pin,
            ["Smtp:Host"] = "127.0.0.1",
            ["Smtp:From"] = "no-reply@example.test",
            ["RateLimits:PerUserPerMinute"] = "1000",
            ["Payments:LockTimeoutMilliseconds"] = "30000",
            ["Payments:CommandTimeoutSeconds"] = "40",
            ["Payments:ProcessingTimeoutSeconds"] = "60",
            ["Payments:RecoveryIntervalSeconds"] = "3600",
        });
        builder.Configuration.AddInMemoryCollection(
            settings.Select(s => KeyValuePair.Create(s.Name, (string?)s.Value)));
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.AddApi();
        builder.Services.ConfigureDbContext<PaySyncDbContext>(options => options.AddInterceptors(faults));
        builder.Logging.SetMinimumLevel(LogLevel.Critical);
        builder.Logging.AddProvider(log).AddFilter<LogCatcher>(null, LogLevel.Information);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var api = new PaymentApi(app) { Clock = clock, Faults = faults, Log = log };
        app.Use((context, next) =>
        {
            context.RequestAborted.Register(() => api.Disconnected.TrySetResult());
            return next(context);
        });
        app.UseApi();
        await app.StartAsync(Ct);
        api.Http.BaseAddress = new Uri(app.Urls.Single());
        return api;
    }

    public Task<Transaction> ProcessAsync(Guid transactionId) =>
        Services.GetRequiredService<PaymentProcessor>().ProcessAsync(transactionId, new RequestOrigin("test", null));

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        // Yoksa host, arka plan servislerinin kapanışını çökme sanıp loglar.
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
    }
}

internal sealed class TestClock : TimeProvider
{
    private Channel<HeldTimer>? _held;

    public TimeSpan Offset { get; set; }

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;

    /// <summary>Bundan sonraki zamanlayıcılar yalnızca Fire ile dolar; oluşturulma sırasıyla okunur.</summary>
    public ChannelReader<HeldTimer> HoldTimers()
    {
        _held = Channel.CreateUnbounded<HeldTimer>();
        return _held.Reader;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (_held is null)
        {
            return base.CreateTimer(callback, state, dueTime, period);
        }

        var timer = new HeldTimer(callback, state, dueTime);
        _held.Writer.TryWrite(timer);
        return timer;
    }
}

internal sealed class HeldTimer(TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
{
    public TimeSpan DueTime => dueTime;

    public void Fire() => callback(state);

    public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

    public void Dispose()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// Veritabanı çağrılarını bekletir veya bozar.
internal sealed class DatabaseFaults : DbTransactionInterceptor, IDbCommandInterceptor, IDbConnectionInterceptor
{
    private const string AttemptStart = "SELECT set_config('lock_timeout'";

    private readonly ConcurrentQueue<string> _commands = new();

    public Func<string, Task>? Executing { get; set; }

    public Func<Task>? Committing { get; set; }

    /// <summary>COMMIT başarılı olduktan sonra; hata, cevabın kaybolması gibidir.</summary>
    public Func<Task>? Committed { get; set; }

    /// <summary>Veritabanı COMMIT'i reddettikten sonra, hata uygulamaya ulaşmadan önce.</summary>
    public Func<Task>? CommitFailed { get; set; }

    public Action? Opening { get; set; }

    /// <summary>Ödeme kodunun başlattığı transaction'lar, tekrarlar dahil.</summary>
    public int Attempts => _commands.Count(c => c.Contains(AttemptStart));

    public static Exception LostConnection() => new NpgsqlException("Lost.", new IOException());

    public void Reset()
    {
        (Executing, Committing, Committed, CommitFailed, Opening) = (null, null, null, null, null);
        _commands.Clear();
    }

    /// <summary>Metni içeren komutu çalıştıran count çağrı da gelene kadar hepsini bekletir.</summary>
    public void HoldUntilAllExecute(string text, int count)
    {
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = 0;
        Executing = command =>
        {
            if (!command.Contains(text))
            {
                return Task.CompletedTask;
            }

            if (Interlocked.Increment(ref waiting) == count)
            {
                all.SetResult();
            }

            return all.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };
    }

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        await (Committing?.Invoke() ?? Task.CompletedTask);
        return result;
    }

    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        Committed?.Invoke() ?? Task.CompletedTask;

    public override Task TransactionFailedAsync(
        DbTransaction transaction,
        TransactionErrorEventData eventData,
        CancellationToken cancellationToken = default) =>
        CommitFailed?.Invoke() ?? Task.CompletedTask;

    public async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await RecordAsync(command);
        return result;
    }

    public async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await RecordAsync(command);
        return result;
    }

    public ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        Opening?.Invoke();
        return ValueTask.FromResult(result);
    }

    private Task RecordAsync(DbCommand command)
    {
        _commands.Enqueue(command.CommandText);
        return Executing?.Invoke(command.CommandText) ?? Task.CompletedTask;
    }
}
