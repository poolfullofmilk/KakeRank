using Discord;
using KakeRank.Data;
using KakeRank.Data.Helpers;
using KakeRank.Data.Models;
using KakeRank.Services.Mudae;
using Microsoft.EntityFrameworkCore;

namespace KakeRank.Services.Stats;

public sealed class Leaderboard(
    IDbContextFactory<KakeRankContext> contextFactory,
    TimeProvider time,
    string rollLinks
)
{
    public const int RecapHour = 21;
    public const string RecapTitle = "Daily Recap";

    private const int Places = 5;
    private const int TopCards = 10;

    // Seen Names Three Other Fits, Autocomplete Offers What Discord Allows
    private const int SeenOthers = 3;
    private const int Suggestions = 25;
    private const int SuggestionLength = 100;
    private const int EmbedFieldLength = 1024;
    private const int EmbedTextLength = 4096;
    private const string FieldGap = "\n\u200B";

    // Medals And Keycaps, Markdown Lists Swallow Gaps On Phones
    private static readonly string[] s_places =
    [
        "🥇",
        "🥈",
        "🥉",
        "4️⃣",
        "5️⃣",
        "6️⃣",
        "7️⃣",
        "8️⃣",
        "9️⃣",
        "🔟",
    ];
    private static readonly char[] s_wordBreaks = [' ', '(', ')', '-', '.', '/'];

    // Every Slash Command, Registered And Listed By Help
    public static readonly (string Name, string Description)[] Commands =
    [
        ("board", "Fastest claims, most steals and most kakera"),
        ("top", "Best cards rolled and who got them"),
        ("seen", "When a character was last rolled"),
        ("help", "What KakeRank does"),
    ];

    // The Owner's Accent Blue
    private static readonly Color s_accent = new(0xB1, 0xD1, 0xFE);

    private static readonly TimeZoneInfo s_brussels = TimeZoneInfo.FindSystemTimeZoneById(
        "Europe/Brussels"
    );

    public static DateTimeOffset StartOf(DateTimeOffset now, bool week)
    {
        // A Day Starts At Brussels Midnight, Whatever Its Offset
        var today = TimeZoneInfo.ConvertTime(now, s_brussels).Date;
        return InBrussels(week ? today.AddDays(-6) : today);
    }

    public static DateTimeOffset LastRecapAt(DateTimeOffset now)
    {
        // The Newest Recap Time At Or Before Now
        var today = TimeZoneInfo.ConvertTime(now, s_brussels).Date.AddHours(RecapHour);
        var recap = InBrussels(today);
        return recap <= now ? recap : InBrussels(today.AddDays(-1));
    }

    public static TimeSpan UntilRecap(DateTimeOffset now)
    {
        var today = TimeZoneInfo.ConvertTime(now, s_brussels).Date.AddHours(RecapHour);
        var recap = InBrussels(today);
        return (recap > now ? recap : InBrussels(today.AddDays(1))) - now;
    }

    public static ApplicationCommandProperties[] SlashCommands()
    {
        var period = new SlashCommandOptionBuilder()
            .WithName("period")
            .WithDescription("Today or this week")
            .WithType(ApplicationCommandOptionType.String)
            .AddChoice("Today", "today")
            .AddChoice("Week", "week");
        return
        [
            .. Commands.Select(command =>
            {
                var builder = new SlashCommandBuilder()
                    .WithName(command.Name)
                    .WithDescription(command.Description);
                return command.Name switch
                {
                    "board" or "top" => builder.AddOption(period).Build(),
                    "seen" => builder
                        .AddOption(
                            new SlashCommandOptionBuilder()
                                .WithName("character")
                                .WithDescription("The character's name")
                                .WithType(ApplicationCommandOptionType.String)
                                .WithRequired(true)
                                .WithAutocomplete(true)
                                .WithMaxLength(KakeRankContext.NameLength)
                        )
                        .Build(),
                    _ => builder.Build(),
                };
            }),
        ];
    }

    public static Embed Help(ulong recapChannelId)
    {
        return Card(AppInfo.DisplayName)
            .WithDescription(
                string.Join(
                    '\n',
                    Commands.Select(command => $"`/{command.Name}` {command.Description}")
                )
                    + $"\n\nEvery day at {RecapHour}:00 a recap of the last 24 hours lands in <#{recapChannelId}>, "
                    + "and the biggest unclaimed card of a roll batch worth "
                    + $"{Formatter.FormatKakera(RollWatcher.BigMissKakera)} or more gets a shoutout under it"
            )
            .WithFooter(AppInfo.VersionText)
            .Build();
    }

    public async Task<Embed> BoardAsync(bool week, CancellationToken cancellationToken)
    {
        var start = StartOf(time.GetUtcNow(), week);
        var end = DateTimeOffset.MaxValue;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var fastest = await FastestAsync(context, start, end, Places, cancellationToken);
        var steals = await StealsAsync(context, start, end, Places, cancellationToken);
        var kakera = await KakeraAsync(context, start, end, Places, cancellationToken);
        return Card(week ? "Board of the Week" : "Board of Today")
            .WithFooter(PeriodOf(week))
            .AddField(
                "⚡ Fastest Claims",
                Spaced(
                    fastest.Select(claim =>
                        $"**{Formatter.FormatSeconds(claim.ClaimMilliseconds ?? 0)}** {Formatter.FormatName(claim.ClaimedBy ?? "")} on {CardLink(claim)}"
                    )
                )
            )
            .AddField(
                "🥷 Most Steals",
                Spaced(
                    steals.Select(row =>
                        $"**{Formatter.FormatCount(row.Count, "Steal")}** {Formatter.FormatName(row.Player)}"
                    )
                )
            )
            .AddField(
                "💎 Most Kakera",
                Ranked(
                    kakera.Select(row =>
                        $"**{Formatter.FormatKakera((long)row.Value)}** {Formatter.FormatName(row.Player)}"
                    )
                )
            )
            .Build();
    }

    public async Task<Embed> TopAsync(bool week, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var cards = await RolledBetween(
                context,
                StartOf(time.GetUtcNow(), week),
                DateTimeOffset.MaxValue
            )
            .OrderByDescending(roll => roll.Kakera)
            .ThenBy(roll => roll.RolledAt)
            .Take(TopCards)
            .ToListAsync(cancellationToken);
        return Card(week ? "Top Cards of the Week" : "Top Cards of Today")
            .WithFooter(PeriodOf(week))
            .WithDescription(
                Ranked(
                    cards.Select(card =>
                        $"**{Formatter.FormatKakera(card.Kakera)}** {CardLink(card)} · "
                        + (
                            card.ClaimedBy is null ? "Unclaimed"
                            : card.ClaimMilliseconds is { } milliseconds
                                ? $"{Formatter.FormatName(card.ClaimedBy)} in {Formatter.FormatSeconds(milliseconds)}"
                            : Formatter.FormatName(card.ClaimedBy)
                        )
                    ),
                    EmbedTextLength
                )
            )
            .Build();
    }

    public async Task<Embed> SeenAsync(string name, CancellationToken cancellationToken)
    {
        var wanted = Wanted(name);
        if (wanted.Length == 0)
        {
            return Card("Seen").WithDescription("Type a character's name").Build();
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var names = await MatchesAsync(context, wanted, SeenOthers + 1, cancellationToken);
        if (names.Count == 0)
        {
            return Card(wanted).WithDescription("Not rolled since KakeRank joined").Build();
        }

        var rolls = context.Rolls.AsNoTracking().Where(roll => roll.Name == names[0]);
        var last = await rolls
            .OrderByDescending(roll => roll.RolledAt)
            .FirstAsync(cancellationToken);
        var times = await rolls.CountAsync(cancellationToken);
        var outcome = last.ClaimedBy is null
            ? "nobody claimed it"
            : $"{Formatter.FormatName(last.ClaimedBy)} got it";

        // Other Characters The Text Fits, So A Wrong Pick Shows
        var others =
            names.Count > 1
                ? $"\nAlso found: {string.Join(", ", names.Skip(1).Select(Formatter.FormatName))}"
                : "";
        return Card(last.Name)
            .WithUrl(RollLink(last))
            .WithDescription(
                $"Last rolled {Formatter.FormatAgo(last.RolledAt)} by {Formatter.FormatName(last.RolledBy)}, {outcome}\n"
                    + $"**{Formatter.FormatKakera(last.Kakera)}** · Rolled {Formatter.FormatCount(times, "Time")}"
                    + others
            )
            .Build();
    }

    public async Task<IReadOnlyList<string>> SuggestAsync(
        string typed,
        CancellationToken cancellationToken
    )
    {
        // Nothing Typed Yet Offers The Newest Rolls
        var wanted = Wanted(typed);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var names =
            wanted.Length > 0
                ? await MatchesAsync(context, wanted, Suggestions, cancellationToken)
                : await context
                    .Rolls.AsNoTracking()
                    .GroupBy(roll => roll.Name)
                    .Select(group => new
                    {
                        Name = group.Key,
                        Last = group.Max(roll => roll.RolledAt),
                    })
                    .OrderByDescending(match => match.Last)
                    .Take(Suggestions)
                    .Select(match => match.Name)
                    .ToListAsync(cancellationToken);
        return [.. names.Where(name => name.Length <= SuggestionLength)];
    }

    public async Task<Embed?> RecapAsync(CancellationToken cancellationToken)
    {
        // The 24 Hours Before The Last Recap Time
        var end = LastRecapAt(time.GetUtcNow());
        var start = InBrussels(TimeZoneInfo.ConvertTime(end, s_brussels).DateTime.AddDays(-1));
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var rolls = RolledBetween(context, start, end);
        var count = await rolls.CountAsync(cancellationToken);
        if (count == 0)
        {
            return null;
        }

        var claimed = await rolls.CountAsync(roll => roll.ClaimedBy != null, cancellationToken);
        var best = await rolls
            .Where(roll => roll.ClaimedBy != null)
            .OrderByDescending(roll => roll.Kakera)
            .ThenBy(roll => roll.RolledAt)
            .FirstOrDefaultAsync(cancellationToken);
        var miss = await rolls
            .Where(roll => roll.ClaimedBy == null)
            .OrderByDescending(roll => roll.Kakera)
            .ThenBy(roll => roll.RolledAt)
            .FirstOrDefaultAsync(cancellationToken);
        var fastest = (
            await FastestAsync(context, start, end, 1, cancellationToken)
        ).FirstOrDefault();
        var stealer = (
            await StealsAsync(context, start, end, 1, cancellationToken)
        ).FirstOrDefault();
        var king = (await KakeraAsync(context, start, end, 1, cancellationToken)).FirstOrDefault();

        // Only What Happened Gets A Line
        List<string?> lines =
        [
            $"🎲 **{Formatter.FormatCount(count, "Roll")}** · {Formatter.FormatNumber(claimed)} Claimed · {Formatter.FormatNumber(count - claimed)} Unclaimed",
            best is null
                ? null
                : $"🏆 Best Claim **{Formatter.FormatKakera(best.Kakera)}** {CardLink(best)} by {Formatter.FormatName(best.ClaimedBy ?? "")}",
            fastest is null
                ? null
                : $"⚡ Fastest Claim **{Formatter.FormatSeconds(fastest.ClaimMilliseconds ?? 0)}** {CardLink(fastest)} by {Formatter.FormatName(fastest.ClaimedBy ?? "")}",
            stealer is null
                ? null
                : $"🥷 Top Stealer **{Formatter.FormatCount(stealer.Count, "Steal")}** {Formatter.FormatName(stealer.Player)}",
            king is null
                ? null
                : $"💎 Kakera King **{Formatter.FormatKakera((long)king.Value)}** {Formatter.FormatName(king.Player)}",
            miss is null
                ? null
                : $"💀 Biggest Miss **{Formatter.FormatKakera(miss.Kakera)}** {CardLink(miss)}",
        ];
        return Card(RecapTitle)
            .WithDescription(string.Join('\n', lines.OfType<string>()))
            .WithFooter($"The 24 Hours Before {RecapHour}:00")
            .Build();
    }

    #region Rankings
    private static IQueryable<Roll> RolledBetween(
        KakeRankContext context,
        DateTimeOffset start,
        DateTimeOffset end
    )
    {
        return context
            .Rolls.AsNoTracking()
            .Where(roll => roll.RolledAt >= start && roll.RolledAt < end);
    }

    private static async Task<List<Roll>> FastestAsync(
        KakeRankContext context,
        DateTimeOffset start,
        DateTimeOffset end,
        int places,
        CancellationToken cancellationToken
    )
    {
        // Each Player's Quickest Claim, Its Card Named
        var claims = await RolledBetween(context, start, end)
            .Where(roll => roll.ClaimMilliseconds != null)
            .ToListAsync(cancellationToken);
        return
        [
            .. claims
                .GroupBy(roll => roll.ClaimedBy!, StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                    group
                        .OrderBy(roll => roll.ClaimMilliseconds)
                        .ThenBy(roll => roll.RolledAt)
                        .First()
                )
                .OrderBy(roll => roll.ClaimMilliseconds)
                .ThenBy(roll => roll.ClaimedBy, StringComparer.OrdinalIgnoreCase)
                .Take(places),
        ];
    }

    private static async Task<List<string>> MatchesAsync(
        KakeRankContext context,
        string wanted,
        int places,
        CancellationToken cancellationToken
    )
    {
        // The Exact Name, Then Starting With It, A Word, Anywhere
        var found = await context
            .Rolls.AsNoTracking()
            .Where(roll => roll.Name.Contains(wanted))
            .GroupBy(roll => roll.Name)
            .Select(group => new { Name = group.Key, Last = group.Max(roll => roll.RolledAt) })
            .ToListAsync(cancellationToken);
        return
        [
            .. found
                .OrderBy(match => MatchRank(match.Name, wanted))
                .ThenBy(match => match.Name.Length)
                .ThenByDescending(match => match.Last)
                .Take(places)
                .Select(match => match.Name),
        ];
    }

    private static int MatchRank(string name, string wanted)
    {
        return name.Equals(wanted, StringComparison.OrdinalIgnoreCase) ? 0
            : name.StartsWith(wanted, StringComparison.OrdinalIgnoreCase) ? 1
            : name.Split(s_wordBreaks, StringSplitOptions.RemoveEmptyEntries)
                .Any(word => word.StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
                ? 2
            : 3;
    }

    private static string Wanted(string text)
    {
        var wanted = text.Trim();
        return wanted.Length <= KakeRankContext.NameLength
            ? wanted
            : wanted[..KakeRankContext.NameLength];
    }

    private static Task<List<Ranking>> StealsAsync(
        KakeRankContext context,
        DateTimeOffset start,
        DateTimeOffset end,
        int places,
        CancellationToken cancellationToken
    )
    {
        // A Steal Claims Someone Else's Roll
        return RolledBetween(context, start, end)
            .Where(roll => roll.ClaimedBy != null && roll.ClaimedBy != roll.RolledBy)
            .GroupBy(roll => roll.ClaimedBy!)
            .Select(group => new Ranking
            {
                Player = group.Key,
                Value = group.Count(),
                Count = group.Count(),
            })
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Player)
            .Take(places)
            .ToListAsync(cancellationToken);
    }

    private static Task<List<Ranking>> KakeraAsync(
        KakeRankContext context,
        DateTimeOffset start,
        DateTimeOffset end,
        int places,
        CancellationToken cancellationToken
    )
    {
        return context
            .Gains.Where(gain => gain.GainedAt >= start && gain.GainedAt < end)
            .GroupBy(gain => gain.Player)
            .Select(group => new Ranking
            {
                Player = group.Key,
                Value = group.Sum(gain => (long)gain.Amount),
                Count = group.Count(),
            })
            .OrderByDescending(row => row.Value)
            .ThenBy(row => row.Player)
            .Take(places)
            .ToListAsync(cancellationToken);
    }
    #endregion

    private static DateTimeOffset InBrussels(DateTime local)
    {
        return new DateTimeOffset(local, s_brussels.GetUtcOffset(local));
    }

    private string RollLink(Roll roll)
    {
        return $"{rollLinks}{roll.Id}";
    }

    private string CardLink(Roll roll)
    {
        return Formatter.FormatLink(roll.Name, RollLink(roll));
    }

    private static string PeriodOf(bool week)
    {
        return week ? "Today and the 6 Days Before" : "Since Midnight";
    }

    private static EmbedBuilder Card(string title)
    {
        return new EmbedBuilder().WithColor(s_accent).WithTitle(title);
    }

    private static string Ranked(IEnumerable<string> rows, int limit = EmbedFieldLength)
    {
        // Rows That Would Pass Discord's Limit Are Left Off
        var text = "";
        var place = 0;
        foreach (var row in rows)
        {
            if (place == s_places.Length)
            {
                break;
            }

            var line = $"{s_places[place++]} {row}";
            if (text.Length + line.Length + 1 > limit)
            {
                break;
            }

            text = text.Length == 0 ? line : $"{text}\n{line}";
        }

        return text.Length == 0 ? "Nothing Yet" : text;
    }

    private static string Spaced(IEnumerable<string> rows)
    {
        // An Invisible Last Line Keeps The Next Field Apart
        return $"{Ranked(rows, EmbedFieldLength - FieldGap.Length)}{FieldGap}";
    }

    private sealed class Ranking
    {
        public required string Player { get; init; }

        public double Value { get; init; }

        public int Count { get; init; }
    }
}
