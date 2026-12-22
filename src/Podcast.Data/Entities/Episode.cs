using System.ComponentModel.DataAnnotations;
using Podcast.Data.Enums;
using Podcast.Data.Interfaces;

namespace Podcast.Data.Entities
{
    public class Episode : IHasTimestamps
    {
        public long Id { get; set; }
        [MaxLength(16)]
        public string YoutubeId { get; set; } = "";
        [MaxLength(50)]
        public string? SoundonGuid { get; set; }
        [MaxLength(500)]
        public string Title { get; set; } = "";
        public int? EpisodeNumber { get; set; }
        public Source TranscriptSource { get; set; }
        public int SubtitleAttempts { get; set; }
        [MaxLength(1000)]
        public string? SubtitleError { get; set; }
        [MaxLength(50)]
        public string? TranscriptModel { get; set; }
        [MaxLength(1000)]
        public string? AudioUrl { get; set; }
        public SubtitleStatus SubtitleStatus { get; set; }
        public DateTime PubDate { get; set; }
        public DateTime? SubtitleUpdatedAt { get; set; }
        public int OffsetMs { get; set; }
        public int? DurationSec { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}