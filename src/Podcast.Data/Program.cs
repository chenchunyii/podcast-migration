using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Podcast.Data;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton<TimestampInterceptor>();

builder.Services.AddDbContext<PodcastDbContext>((sp, options) =>
{
    string connStr = builder.Configuration.GetConnectionString("PodcastDev")
        ?? throw new InvalidOperationException(
           "找不到連線字串 PodcastDev，請確認 DOTNET_ENVIRONMENT=Development 且 User Secrets 已設定。");
    _ = options.UseMySql(connStr, new MySqlServerVersion(new Version(8, 4, 0)));
    _ = options.AddInterceptors(sp.GetRequiredService<TimestampInterceptor>());
    _ = options.UseSnakeCaseNamingConvention();
});

using IHost host = builder.Build();

using IServiceScope scope = host.Services.CreateScope();
PodcastDbContext db = scope.ServiceProvider.GetRequiredService<PodcastDbContext>();
