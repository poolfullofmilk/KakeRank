using System.Linq.Expressions;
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
    public const char Prefix = '!';

    private const int Places = 5;
    private const int TopRows = 10;

    // Fastest Claims And Got Sniped Sit In The Description
    private const int LeadLists = 2;
    private const int SeenOthers = 3;

    // Tries Up To 3 s After The Claim Still Raced
    private const int SnipeSlack = 3000;

    // Discord's Embed Limits
    private const int EmbedFieldLength = 1024;
    private const int EmbedTextLength = 4096;
    private const int EmbedTotalLength = 6000;
    private const string FieldGap = "\n​";

    private static readonly char[] s_wordBreaks = [' ', '(', ')', '-', '.', '/'];

    // Every Command, Answered, Listed By Help And The Bot's Profile
    public static readonly (string Name, string Usage, string Description)[] Commands =
    [
        ("board", "!board", "Today's fastest claims, snipes, steals and kakera"),
        ("top", "!top", "Today's best cards and who got them"),
        ("seen", "!seen <character>", "When a character was last rolled"),
        ("alltime", "!alltime", "Records since KakeRank joined"),
        ("snipe", "!snipe", "Deleted messages of the last hour and who wrote them"),
        ("help", "!help", "What KakeRank does"),
    ];

    // The Owner's Accent Blue
    private static readonly Color s_accent = new(0xB1, 0xD1, 0xFE);

    private static readonly TimeZoneInfo s_brussels = TimeZoneInfo.FindSystemTimeZoneById(
        "Europe/Brussels"
    );

    // Deletes Live In Memory, Only The Last Hour
    private static readonly TimeSpan s_deleteWindow = TimeSpan.FromHours(1);
    private const int SnipeMessages = 3;
    private readonly Lock _deletesGate = new();
    private readonly Queue<Deleted> _deletes = [];

    // The Bot's About Me, Like Mudae's
    public static string About { get; } =
        "Mudae stats, leaderboards and recaps\n\nCommands\n"
        + string.Join('\n', Commands.Select(command => $"{command.Usage} · {command.Description}"));

    public static string RecapTitle(bool weekly)
    {
        return weekly ? "Weekly Recap" : "Daily Recap";
    }

    public static DateTimeOffset StartOfToday(DateTimeOffset now)
    {
        // A Day Starts At Brussels Midnight, Whatever Its Offset
        return InBrussels(TimeZoneInfo.ConvertTime(now, s_brussels).Date);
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

    public static bool IsWeekly(DateTimeOffset recapAt)
    {
        return TimeZoneInfo.ConvertTime(recapAt, s_brussels).DayOfWeek == DayOfWeek.Sunday;
    }

    public static (string Name, string Argument)? CommandOf(string content)
    {
        // Like Mudae, The Prefix Touches The Command, Any Case
        var text = content.Trim();
        if (text.Length < 2 || text[0] != Prefix || char.IsWhiteSpace(text[1]))
        {
            return null;
        }

        var parts = text[1..].Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        var name = parts[0].ToLowerInvariant();
        return Commands.Any(command => command.Name == name)
            ? (name, parts.Length > 1 ? parts[1].Trim() : "")
            : null;
    }

    public static ApplicationCommandProperties HelpCommand()
    {
        // Only Help Shows As A Slash Command
        return new SlashCommandBuilder()
            .WithName("help")
            .WithDescription(Commands.Single(command => command.Name == "help").Description)
            .Build();
    }

    public static Embed Help(ulong recapChannelId)
    {
        return Card(AppInfo.DisplayName)
            .WithDescription(
                string.Join(
                    '\n',
                    Commands.Select(command => $"`{command.Usage}` {command.Description}")
                )
                    + "\n\n😤 Got Sniped lists the quickest reactions on cards someone else claimed first"
                    + $"\n\nEvery day at {RecapHour}:00 a recap of the last 24 hours lands in <#{recapChannelId}>, "
                    + "every Sunday one of the whole week too, "
                    + "and the biggest unclaimed card of a roll batch worth "
                    + $"{Formatter.FormatKakera(RollWatcher.BigMissKakera)} or more gets a shoutout under it"
                    + "\n\n🗑️ Snipe shows the messages deleted in every channel, by who wrote them, "
                    + $"the newest {SnipeMessages} each, for messages sent while KakeRank was online"
            )
            .WithFooter(AppInfo.VersionText)
            .Build();
    }

    public async Task<Embed> AnswerAsync(
        string command,
        string argument,
        ulong recapChannelId,
        CancellationToken cancellationToken
    )
    {
        return command switch
        {
            "board" => await BoardAsync(cancellationToken),
            "top" => await TopAsync(cancellationToken),
            "seen" => await SeenAsync(argument, cancellationToken),
            "alltime" => await AllTimeAsync(cancellationToken),
            "snipe" => Snipe(),
            _ => Help(recapChannelId),
        };
    }

    public void OnDelete(string player, ulong channelId, string text)
    {
        // The Owner Clears Their Locked Account, Never Shown
        if (player.Equals(RollWatcher.LockedAccount, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        lock (_deletesGate)
        {
            ForgetOldDeletes();
            _deletes.Enqueue(new Deleted(time.GetUtcNow(), player, channelId, text));
        }
    }

    public Embed Snipe()
    {
        // Each Player's Count, Then Their Newest Deleted Messages
        List<string> rows;
        lock (_deletesGate)
        {
            ForgetOldDeletes();
            rows =
            [
                .. _deletes
                    .GroupBy(delete => delete.Player, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(group => group.Count())
                    .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(group =>
                        $"{Formatter.FormatCount(group.Count(), "Message")} {Formatter.FormatPlayer(group.Key)}"
                        + string.Concat(group.Reverse().Take(SnipeMessages).Select(DeletedRow))
                    ),
            ];
        }

        return Card("Deleted Messages")
            .WithFooter("The Last Hour")
            .WithDescription(Ranked(rows, EmbedTextLength))
            .Build();
    }

    public async Task<Embed> BoardAsync(CancellationToken cancellationToken)
    {
        var start = StartOfToday(time.GetUtcNow());
        var end = DateTimeOffset.MaxValue;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var rolls = RolledBetween(context, start, end);
        return Board(
            "Board of Today",
            "Since Midnight",
            ("⚡ Fastest Claims", ClaimRows(await FastestAsync(rolls, TopRows, cancellationToken))),
            (
                "😤 Got Sniped",
                SnipedRows(await SnipedAsync(context, rolls, TopRows, cancellationToken))
            ),
            (
                "🥷 Most Steals",
                CountRows(
                    await CountsAsync(
                        Steals(rolls),
                        roll => roll.ClaimedBy!,
                        Places,
                        cancellationToken
                    ),
                    "Steal"
                )
            ),
            (
                "💎 Most Kakera",
                KakeraRows(await KakeraAsync(context, start, end, cancellationToken))
            )
        );
    }

    public async Task<Embed> AllTimeAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var rolls = context.Rolls.AsNoTracking();
        var first = await rolls.MinAsync(roll => (DateTimeOffset?)roll.RolledAt, cancellationToken);
        return Board(
            "Board of All Time",
            first is { } since
                ? $"Since {TimeZoneInfo.ConvertTime(since, s_brussels):yyyy-MM-dd}"
                : "Since KakeRank Joined",
            ("⚡ Fastest Claims", ClaimRows(await FastestAsync(rolls, TopRows, cancellationToken))),
            (
                "😤 Got Sniped",
                SnipedRows(await SnipedAsync(context, rolls, TopRows, cancellationToken))
            ),
            (
                "🥷 Most Steals",
                CountRows(
                    await CountsAsync(
                        Steals(rolls),
                        roll => roll.ClaimedBy!,
                        Places,
                        cancellationToken
                    ),
                    "Steal"
                )
            ),
            (
                "😭 Most Robbed",
                CountRows(
                    await CountsAsync(
                        Steals(rolls),
                        roll => roll.RolledBy,
                        Places,
                        cancellationToken
                    ),
                    "Card"
                )
            ),
            (
                "💎 Most Kakera",
                KakeraRows(
                    await KakeraAsync(
                        context,
                        DateTimeOffset.MinValue,
                        DateTimeOffset.MaxValue,
                        cancellationToken
                    )
                )
            ),
            (
                "🎲 Most Rolls",
                CountRows(
                    await CountsAsync(rolls, roll => roll.RolledBy, Places, cancellationToken),
                    "Roll"
                )
            ),
            (
                "💍 Most Claims",
                CountRows(
                    await CountsAsync(
                        rolls.Where(roll => roll.ClaimedBy != null),
                        roll => roll.ClaimedBy!,
                        Places,
                        cancellationToken
                    ),
                    "Claim"
                )
            ),
            (
                "🏆 Best Claims",
                CardRows(
                    await Best(rolls.Where(roll => roll.ClaimedBy != null))
                        .Take(Places)
                        .ToListAsync(cancellationToken)
                )
            ),
            (
                "💀 Biggest Misses",
                CardRows(
                    await Best(rolls.Where(roll => roll.ClaimedBy == null))
                        .Take(Places)
                        .ToListAsync(cancellationToken)
                )
            )
        );
    }

    public async Task<Embed> TopAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var cards = await Best(
                RolledBetween(context, StartOfToday(time.GetUtcNow()), DateTimeOffset.MaxValue)
            )
            .Take(TopRows)
            .ToListAsync(cancellationToken);
        return Card("Top Cards of Today")
            .WithFooter("Since Midnight")
            .WithDescription(Ranked(CardRows(cards), EmbedTextLength))
            .Build();
    }

    public async Task<Embed> SeenAsync(string name, CancellationToken cancellationToken)
    {
        var wanted = Wanted(name);
        if (wanted.Length == 0)
        {
            return Card("Seen")
                .WithDescription("Type a character's name, like `!seen Rem`")
                .Build();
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
            : $"{Formatter.FormatPlayer(last.ClaimedBy)} got it";

        // Other Characters The Text Fits, So A Wrong Pick Shows
        var others =
            names.Count > 1
                ? $"\nAlso found: {string.Join(", ", names.Skip(1).Select(Formatter.FormatName))}"
                : "";
        return Card(last.Name)
            .WithUrl(RollLink(last))
            .WithDescription(
                $"Last rolled {Formatter.FormatAgo(last.RolledAt)} by {Formatter.FormatPlayer(last.RolledBy)}, {outcome}\n"
                    + $"{Formatter.FormatKakera(last.Kakera)} · Rolled {Formatter.FormatCount(times, "Time")}"
                    + others
            )
            .Build();
    }

    public async Task<Embed?> RecapAsync(bool weekly, CancellationToken cancellationToken)
    {
        // The Day Or Week Before The Last Recap Time
        var end = LastRecapAt(time.GetUtcNow());
        var start = InBrussels(
            TimeZoneInfo.ConvertTime(end, s_brussels).DateTime.AddDays(weekly ? -7 : -1)
        );
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var rolls = RolledBetween(context, start, end);
        var count = await rolls.CountAsync(cancellationToken);
        if (count == 0)
        {
            return null;
        }

        var claimed = await rolls.CountAsync(roll => roll.ClaimedBy != null, cancellationToken);
        var best = await Best(rolls.Where(roll => roll.ClaimedBy != null))
            .FirstOrDefaultAsync(cancellationToken);
        var miss = await Best(rolls.Where(roll => roll.ClaimedBy == null))
            .FirstOrDefaultAsync(cancellationToken);
        var fastest = await FastestAsync(rolls, 1, cancellationToken);
        var sniped = await SnipedAsync(context, rolls, 1, cancellationToken);
        var stealer = await CountsAsync(
            Steals(rolls),
            roll => roll.ClaimedBy!,
            1,
            cancellationToken
        );
        var king = await KakeraAsync(context, start, end, cancellationToken);

        // Only What Happened Gets A Line
        List<string?> lines =
        [
            $"🎲 {Formatter.FormatCount(count, "Roll")} · {Formatter.FormatValue($"{Formatter.FormatNumber(claimed)} Claimed")} · {Formatter.FormatValue($"{Formatter.FormatNumber(count - claimed)} Unclaimed")}",
            best is null ? null : $"🏆 Best Claim {CardRow(best)}",
            fastest.Count == 0 ? null : $"⚡ Fastest Claim {ClaimRows(fastest).First()}",
            sniped.Count == 0 ? null : $"😤 Got Sniped {SnipedRows(sniped).First()}",
            stealer.Count == 0 ? null : $"🥷 Top Stealer {CountRows(stealer, "Steal").First()}",
            king.Count == 0 ? null : $"💎 Kakera King {KakeraRows(king).First()}",
            miss is null ? null : $"💀 Biggest Miss {CardRow(miss)}",
        ];
        return Card(RecapTitle(weekly))
            .WithDescription(string.Join('\n', lines.OfType<string>()))
            .WithFooter(
                weekly
                    ? $"The 7 Days Before Sunday {RecapHour}:00"
                    : $"The 24 Hours Before {RecapHour}:00"
            )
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

    private static IQueryable<Roll> Steals(IQueryable<Roll> rolls)
    {
        // A Steal Claims Someone Else's Roll
        return rolls.Where(roll => roll.ClaimedBy != null && roll.ClaimedBy != roll.RolledBy);
    }

    private static IQueryable<Roll> Best(IQueryable<Roll> rolls)
    {
        return rolls.OrderByDescending(roll => roll.Kakera).ThenBy(roll => roll.RolledAt);
    }

    private static Task<List<Roll>> FastestAsync(
        IQueryable<Roll> rolls,
        int places,
        CancellationToken cancellationToken
    )
    {
        // The Quickest Claims, A Player Can Show Twice
        return rolls
            .Where(roll => roll.ClaimMilliseconds != null)
            .OrderBy(roll => roll.ClaimMilliseconds)
            .ThenBy(roll => roll.RolledAt)
            .Take(places)
            .ToListAsync(cancellationToken);
    }

    private static async Task<List<(Attempt Attempt, Roll Roll)>> SnipedAsync(
        KakeRankContext context,
        IQueryable<Roll> rolls,
        int places,
        CancellationToken cancellationToken
    )
    {
        // The Quickest Tries On Cards Someone Else Claimed
        var tries = await context
            .Attempts.AsNoTracking()
            .Join(
                rolls.Where(roll => roll.ClaimedBy != null && roll.ClaimMilliseconds != null),
                attempt => attempt.RollId,
                roll => roll.Id,
                (attempt, roll) => new { Attempt = attempt, Roll = roll }
            )
            .Where(pair =>
                pair.Attempt.Player != pair.Roll.ClaimedBy
                && pair.Attempt.Milliseconds <= pair.Roll.ClaimMilliseconds + SnipeSlack
            )
            .OrderBy(pair => pair.Attempt.Milliseconds)
            .ThenBy(pair => pair.Roll.RolledAt)
            .ThenBy(pair => pair.Attempt.Player)
            .Take(places)
            .ToListAsync(cancellationToken);
        return [.. tries.Select(pair => (pair.Attempt, pair.Roll))];
    }

    private static Task<List<Ranking>> CountsAsync(
        IQueryable<Roll> rolls,
        Expression<Func<Roll, string>> player,
        int places,
        CancellationToken cancellationToken
    )
    {
        return rolls
            .GroupBy(player)
            .Select(group => new Ranking { Player = group.Key, Value = group.Count() })
            .OrderByDescending(row => row.Value)
            .ThenBy(row => row.Player)
            .Take(places)
            .ToListAsync(cancellationToken);
    }

    private static Task<List<Ranking>> KakeraAsync(
        KakeRankContext context,
        DateTimeOffset start,
        DateTimeOffset end,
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
            })
            .OrderByDescending(row => row.Value)
            .ThenBy(row => row.Player)
            .Take(Places)
            .ToListAsync(cancellationToken);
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
    #endregion

    #region Rows
    private IEnumerable<string> ClaimRows(IEnumerable<Roll> claims)
    {
        return claims.Select(claim =>
            $"{Formatter.FormatSeconds(claim.ClaimMilliseconds ?? 0)} {Formatter.FormatPlayer(claim.ClaimedBy ?? "")} on {CardLink(claim)}"
        );
    }

    private IEnumerable<string> SnipedRows(IEnumerable<(Attempt Attempt, Roll Roll)> tries)
    {
        return tries.Select(pair =>
            $"{Formatter.FormatSeconds(pair.Attempt.Milliseconds)} {Formatter.FormatPlayer(pair.Attempt.Player)} on {CardLink(pair.Roll)}"
            + $" · Lost to {Formatter.FormatPlayer(pair.Roll.ClaimedBy ?? "")} in {Formatter.FormatSeconds(pair.Roll.ClaimMilliseconds ?? 0)}"
        );
    }

    private static IEnumerable<string> CountRows(IEnumerable<Ranking> rows, string thing)
    {
        return rows.Select(row =>
            $"{Formatter.FormatCount((int)row.Value, thing)} {Formatter.FormatPlayer(row.Player)}"
        );
    }

    private static IEnumerable<string> KakeraRows(IEnumerable<Ranking> rows)
    {
        return rows.Select(row =>
            $"{Formatter.FormatKakera(row.Value)} {Formatter.FormatPlayer(row.Player)}"
        );
    }

    private IEnumerable<string> CardRows(IEnumerable<Roll> cards)
    {
        return cards.Select(CardRow);
    }

    private string CardRow(Roll card)
    {
        return $"{Formatter.FormatKakera(card.Kakera)} {CardLink(card)} · "
            + (
                card.ClaimedBy is null ? "Unclaimed"
                : card.ClaimMilliseconds is { } milliseconds
                    ? $"{Formatter.FormatPlayer(card.ClaimedBy)} in {Formatter.FormatSeconds(milliseconds)}"
                : Formatter.FormatPlayer(card.ClaimedBy)
            );
    }
    #endregion

    private static string DeletedRow(Deleted delete)
    {
        // Text Last, So It Never Starts A Heading Or List
        var text = delete.Text.ReplaceLineEndings(" ").Trim();
        return $"\n> <#{delete.ChannelId}> {Formatter.FormatAgo(delete.At)} · "
            + (text.Length == 0 ? "📎 No text" : Formatter.FormatName(text));
    }

    private void ForgetOldDeletes()
    {
        while (_deletes.TryPeek(out var delete) && time.GetUtcNow() - delete.At > s_deleteWindow)
        {
            _deletes.Dequeue();
        }
    }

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

    private static EmbedBuilder Card(string title)
    {
        return new EmbedBuilder().WithColor(s_accent).WithTitle(title);
    }

    private static Embed Board(
        string title,
        string footer,
        params (string Name, IEnumerable<string> Rows)[] fields
    )
    {
        // Ten Linked Rows Overflow A Field, So Those Lead
        var fieldsLength = fields[LeadLists..]
            .Sum(field =>
                field.Name.Length + Ranked(field.Rows, EmbedFieldLength).Length + FieldGap.Length
            );

        // Lead Lists Share What Fields Leave, A Quarter At Least
        var budget = Math.Clamp(
            EmbedTotalLength - title.Length - footer.Length - fieldsLength,
            EmbedTotalLength / 4,
            EmbedTextLength
        );
        var lead = "";
        for (var index = 0; index < LeadLists; index++)
        {
            var (name, rows) = fields[index];
            var heading = $"{(lead.Length == 0 ? "" : "\n")}**{name}**\n";

            // An Even Share, Room Left Unused Passes On
            var room = (budget - lead.Length) / (LeadLists - index);
            lead += heading + Ranked(rows, room - heading.Length - FieldGap.Length) + FieldGap;
        }

        var card = Card(title).WithFooter(footer).WithDescription(lead);

        // Fields Share Discord's Total, Gaps Under All But The Last
        var left = EmbedTotalLength - title.Length - footer.Length - lead.Length;
        for (var index = LeadLists; index < fields.Length; index++)
        {
            var (name, rows) = fields[index];
            var gap = index < fields.Length - 1 ? FieldGap : "";
            var limit = Math.Min(EmbedFieldLength, left - name.Length) - gap.Length;
            var value = Ranked(rows, limit) + gap;
            left -= name.Length + value.Length;
            card.AddField(name, value);
        }

        return card.Build();
    }

    private static string Ranked(IEnumerable<string> rows, int limit)
    {
        // Rows That Would Pass Discord's Limit Are Left Off
        var text = "";
        var place = 0;
        foreach (var row in rows)
        {
            // An Escaped Dot Is No Markdown List, Which Swallowed Gaps
            var line = $"{++place}\\. {row}";
            if (text.Length + line.Length + 1 > limit)
            {
                break;
            }

            text = text.Length == 0 ? line : $"{text}\n{line}";
        }

        return text.Length == 0 ? "Nothing Yet" : text;
    }

    private sealed record Deleted(DateTimeOffset At, string Player, ulong ChannelId, string Text);

    private sealed class Ranking
    {
        public required string Player { get; init; }

        public long Value { get; init; }
    }
}
