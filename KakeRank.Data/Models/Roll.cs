using System.ComponentModel.DataAnnotations.Schema;

namespace KakeRank.Data.Models;

public sealed class Roll
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public long Id { get; set; }

    public required string Name { get; set; }

    public int Kakera { get; set; }

    public required string RolledBy { get; set; }

    public DateTimeOffset RolledAt { get; set; }

    public string? ClaimedBy { get; set; }

    public int? ClaimMilliseconds { get; set; }
}
