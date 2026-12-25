using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Podcast.Data
{
    public static class DependencyInjection
    {
        private static readonly MySqlServerVersion ServerVersion = new(new Version(8, 4, 0));

        /// <summary>
        /// 註冊 PodcastDbContext（以 IDbContextFactory 形式，同時也可直接注入 scoped 的 PodcastDbContext）。
        /// Api、Worker、dotnet ef 共用同一份設定，避免各專案設定不一致。
        /// </summary>
        public static IServiceCollection AddPodcastData(this IServiceCollection services, string connectionString)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

            // TryAdd：呼叫端（例如測試）已經註冊過自己的 TimeProvider 時，不覆蓋
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<TimestampInterceptor>();

            _ = services.AddDbContextFactory<PodcastDbContext>((sp, options) =>
            {
                _ = options.UseMySql(connectionString, ServerVersion);
                _ = options.UseSnakeCaseNamingConvention();
                _ = options.AddInterceptors(sp.GetRequiredService<TimestampInterceptor>());
            });

            return services;
        }
    }
}
