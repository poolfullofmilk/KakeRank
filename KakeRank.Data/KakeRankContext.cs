using KakeRank.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace KakeRank.Data;

public sealed class KakeRankContext(DbContextOptions<KakeRankContext> options) : DbContext(options)
{
    public DbSet<Roll> Rolls => Set<Roll>();

    public DbSet<Gain> Gains => Set<Gain>();

    public DbSet<Attempt> Attempts => Set<Attempt>();

    // Its Own Schema, So It Can Share LetsWatch's Database
    public const string Schema = "kakerank";

    // Discord Usernames Stop At 32, Card Names Well Under 200
    public const int NameLength = 200;
    public const int PlayerLength = 64;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        // Every Board Reads A Time Range, Seen Reads A Name
        modelBuilder.Entity<Roll>().HasIndex(roll => roll.RolledAt);
        modelBuilder.Entity<Roll>().HasIndex(roll => roll.Name);
        modelBuilder.Entity<Roll>().Property(roll => roll.Name).HasMaxLength(NameLength);
        modelBuilder.Entity<Roll>().Property(roll => roll.RolledBy).HasMaxLength(PlayerLength);
        modelBuilder.Entity<Roll>().Property(roll => roll.ClaimedBy).HasMaxLength(PlayerLength);
        modelBuilder.Entity<Gain>().HasIndex(gain => gain.GainedAt);

        // Each Payout Line Is Saved Once, Replays And Edits Included
        modelBuilder.Entity<Gain>().HasIndex(gain => new { gain.MessageId, gain.Line }).IsUnique();
        modelBuilder.Entity<Gain>().Property(gain => gain.Player).HasMaxLength(PlayerLength);

        // One Claim Try Per Player And Card
        modelBuilder
            .Entity<Attempt>()
            .HasIndex(attempt => new { attempt.RollId, attempt.Player })
            .IsUnique();
        modelBuilder
            .Entity<Attempt>()
            .Property(attempt => attempt.Player)
            .HasMaxLength(PlayerLength);
    }
}
