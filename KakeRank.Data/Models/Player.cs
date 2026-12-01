using System.ComponentModel.DataAnnotations.Schema;

namespace KakeRank.Data.Models;

public sealed class Player
{
    // The Discord User Id, Which Never Changes
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public long Id { get; set; }

    public required string Username { get; set; }

    public required string DisplayName { get; set; }
}
