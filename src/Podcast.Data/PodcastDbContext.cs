using Microsoft.EntityFrameworkCore;
using Podcast.Data.Entities;

namespace Podcast.Data
{
    public class PodcastDbContext(DbContextOptions<PodcastDbContext> options) : DbContext(options)
    {
        public DbSet<Episode> Episodes => Set<Episode>();
        public DbSet<Segment> Segments => Set<Segment>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            _ = modelBuilder.Entity<Episode>(static e =>
            {
                _ = e.HasIndex(static x => x.SoundonGuid).IsUnique();
                _ = e.HasIndex(static x => x.PubDate);
                _ = e.HasIndex(static x => x.YoutubeId).IsUnique();

                _ = e.Property(static x => x.SubtitleStatus)
                    .HasConversion<string>()
                    .HasMaxLength(20);

                _ = e.Property(static x => x.TranscriptSource)
                    .HasConversion<string>()
                    .HasMaxLength(20);
            });

            _ = modelBuilder.Entity<Segment>(static s =>
            {
                _ = s.HasOne<Episode>()
                    .WithMany()
                    .HasForeignKey(static x => x.EpisodeId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}