using PaySync.Api;
using PaySync.Api.Auth;

var builder = WebApplication.CreateBuilder(args);
builder.AddApi();

var app = builder.Build();
if (args is [CreateAdminCommand.Name])
{
    return await CreateAdminCommand.RunAsync(app.Services);
}

app.UseApi();
app.Run();
return 0;
