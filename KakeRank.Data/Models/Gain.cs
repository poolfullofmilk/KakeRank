namespace KakeRank.Data.Models;

public sealed class Gain
{
    public int Id { get; set; }

    public long GuildId { get; set; }

    public long MessageId { get; set; }

    public int Line { get; set; }

    public required string Player { get; set; }

    public int Amount { get; set; }

    public GainSource Source { get; set; }

    public DateTimeOffset GainedAt { get; set; }
}
