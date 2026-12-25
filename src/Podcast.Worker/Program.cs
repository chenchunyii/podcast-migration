using System.Net;
using Podcast.Data;
using Podcast.Worker.Jobs;
using Podcast.Worker.Subtitles;
using Podcast.Worker.YtDlp;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

string connStr = builder.Configuration.GetConnectionString("PodcastDev")
    ?? throw new InvalidOperationException(
       "找不到連線字串 PodcastDev，請確認 DOTNET_ENVIRONMENT=Development 且 User Secrets 已設定。");

builder.Services.AddPodcastData(connStr);
builder.Services.AddHttpClient(RssSyncJob.HttpClientName, static client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("podcast-transcript-worker/1.0");
})
.ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
{
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
});

builder.Services.AddSingleton<YtDlpClient>();
builder.Services.AddSingleton<TranscriptWriter>();
builder.Services.AddHostedService<YouTubeSyncJob>();
builder.Services.AddHostedService<RssSyncJob>();
builder.Services.AddHostedService<SubtitleFetchJob>();

IHost host = builder.Build();
host.Run();
