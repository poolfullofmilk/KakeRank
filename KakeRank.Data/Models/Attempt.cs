namespace KakeRank.Data.Models;

public sealed class Attempt
{
    public int Id { get; set; }

    public long RollId { get; set; }

    public required string Player { get; set; }

    public int Milliseconds { get; set; }
}
