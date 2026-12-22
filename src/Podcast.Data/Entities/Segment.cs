using System.ComponentModel.DataAnnotations;

namespace Podcast.Data.Entities
{
    public class Segment
    {
        public long Id { get; set; }
        public long EpisodeId { get; set; }
        public int StartMs { get; set; }
        public int EndMs { get; set; }
        [MaxLength(1000)]
        public string Text { get; set; } = "";
        public DateTime? EditedAt { get; set; }
    }
}