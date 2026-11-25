using KakeRank.Data;
using KakeRank.Services.Discord;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContextFactory<KakeRankContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        sqlServer => sqlServer.EnableRetryOnFailure()
    )
);
builder.Services.AddHostedService<KakeRankBot>();

var app = builder.Build();

// Migrations Only Add, So Every Start Runs Them
await using (
    var context = await app
        .Services.GetRequiredService<IDbContextFactory<KakeRankContext>>()
        .CreateDbContextAsync()
)
{
    await context.Database.MigrateAsync();
}

// App Service Pings This To Keep The Bot Awake
app.MapGet("/", () => "KakeRank Is Running");
await app.RunAsync();
