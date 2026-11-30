var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
builder.Services.AddHealthChecks();

var app = builder.Build();

// No registered checks run here: liveness must not touch the database.
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });

app.Run();
