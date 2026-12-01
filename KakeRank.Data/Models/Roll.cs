using System.ComponentModel.DataAnnotations.Schema;

namespace KakeRank.Data.Models;

public sealed class Roll
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public long Id { get; set; }

    // The Discord Server The Roll Happened In
    public long GuildId { get; set; }

    public required string Name { get; set; }

    public int Kakera { get; set; }

    public required string RolledBy { get; set; }

    public DateTimeOffset RolledAt { get; set; }

    public string? ClaimedBy { get; set; }

    public int? ClaimMilliseconds { get; set; }

    // A Character Someone Already Had, Rolled Again
    public string? OwnedBy { get; set; }
}
