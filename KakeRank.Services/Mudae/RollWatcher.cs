using System.Threading.Channels;
using KakeRank.Data;
using KakeRank.Data.Helpers;
using KakeRank.Data.Models;
using KakeRank.Data.ViewModels;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace KakeRank.Services.Mudae;

public sealed class RollWatcher(
    IDbContextFactory<KakeRankContext> contextFactory,
    ILogger logger,
    TimeProvider time,
    Func<ulong, string, Task> reply,
    ulong rollChannelId = 0,
    ulong guildId = 0
)
{
    public const int BigMissKakera = 500;

    // Tries Up To 3 s After The Claim Still Raced
    public const int SnipeSlack = 3000;

    // Mudae Gives 45 s To Claim, Replays Get Extra
    private static readonly TimeSpan s_claimWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_replayGrace = TimeSpan.FromSeconds(5);

    // Prefix Rolls Are Answered In Order, Older Ones Dropped
    private static readonly TimeSpan s_commandAge = TimeSpan.FromSeconds(15);

    // Mudae Answers Within Seconds, An Older Command Was Ignored
    private static readonly TimeSpan s_staleCommand = TimeSpan.FromSeconds(2);

    // Waiting For The Writer Checks This Often
    private static readonly TimeSpan s_savedPoll = TimeSpan.FromMilliseconds(200);

    // One Shoutout Per Batch, Its Biggest Miss, Then A Rest
    private static readonly TimeSpan s_roastQuiet = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_roastCooldown = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_roastAge = TimeSpan.FromMinutes(2);

    // History Restarts A Little Before The Last Saved Message
    private static readonly TimeSpan s_resumeContext = TimeSpan.FromMinutes(2);
    private const int BatchSize = 200;

    // A Failed Row Waits And Tries Again, For 10 Minutes
    private static readonly TimeSpan s_retryPause = TimeSpan.FromSeconds(30);
    private const int SaveTries = 20;
    private const int ProgressEvery = 10_000;

    private static readonly string[] s_roasts =
    [
        "💀 **{0}** ({1}) walked away unclaimed",
        "🫠 Nobody wanted **{0}** ({1})",
        "😴 Everyone slept on **{0}** ({1})",
        "📉 **{0}** ({1}) left unclaimed, tragic",
    ];

    // The Owner's Locked Account Counts As Their New One
    public const string LockedAccount = "038tu";
    private const string NewAccount = "o38tu";

    // Every Row Belongs To The Server It Was Read In
    private readonly long _guild = (long)guildId;
    private readonly Lock _gate = new();
    private readonly List<(string Player, DateTimeOffset SentAt)> _rollCommands = [];
    private readonly Dictionary<
        ulong,
        List<(string Player, DateTimeOffset SentAt)>
    > _dailyCommands = [];
    private readonly Dictionary<ulong, Roll> _openRolls = [];
    private readonly Dictionary<
        ulong,
        (DateTimeOffset RolledAt, Dictionary<ulong, Attempt> Tries)
    > _watched = [];
    private readonly Dictionary<ulong, (string Username, string DisplayName)> _players = [];
    private readonly HashSet<ulong> _imported = [];
    private readonly Dictionary<object, int> _failures = [];
    private readonly Channel<object> _rows = Channel.CreateUnbounded<object>(
        new UnboundedChannelOptions { SingleReader = true }
    );
    private List<(DiscordMessage Message, bool IsEdit)>? _held;
    private int _unsaved;
    private Roll? _worstMiss;
    private int _missVersion;
    private DateTimeOffset _lastRoastAt = DateTimeOffset.MinValue;

    public void HoldLive()
    {
        // Live Messages Wait While History Is Read
        lock (_gate)
        {
            _held ??= [];
        }
    }

    public void OnMessage(DiscordMessage message, CancellationToken cancellationToken)
    {
        if (!Held(message, isEdit: false) && RollOf(message) is { } roll)
        {
            Open(roll, cancellationToken);
        }
    }

    public void OnEdit(DiscordMessage message)
    {
        if (!Held(message, isEdit: true))
        {
            Edit(message);
        }
    }

    public void OnPlayer(ulong userId, string username, string displayName)
    {
        NotePlayer(userId, username, displayName, live: true);
    }

    public void OnReaction(ulong messageId, ulong userId, string player)
    {
        // Each Player's First Reaction On An Open Card Counts
        lock (_gate)
        {
            if (
                !_watched.TryGetValue(messageId, out var card)
                || time.GetUtcNow() - card.RolledAt > s_claimWindow
                || card.Tries.ContainsKey(userId)
            )
            {
                return;
            }

            // Saved When The Window Ends, Unless Mudae Refuses It
            card.Tries[userId] = new Attempt
            {
                RollId = (long)messageId,
                Player = PlayerOf(player),
                Milliseconds = (int)
                    Math.Round((time.GetUtcNow() - card.RolledAt).TotalMilliseconds),
            };
        }
    }

    public async Task<ulong> ResumeFromAsync(ulong channelId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var lastRoll = await context
            .Rolls.Where(roll => roll.GuildId == _guild)
            .MaxAsync(roll => (long?)roll.Id, cancellationToken);
        var lastGain = await context
            .Gains.Where(gain => gain.GuildId == _guild)
            .MaxAsync(gain => (long?)gain.MessageId, cancellationToken);
        var last = (ulong)Math.Max(lastRoll ?? 0, lastGain ?? 0);

        // Nothing Saved In This Server Yet Reads From The Start
        return last == 0
            ? channelId
            : Math.Max(
                channelId,
                DiscordMessage.IdAt(DiscordMessage.TimeOf(last) - s_resumeContext)
            );
    }

    public async Task<int> ImportAsync(
        IAsyncEnumerable<DiscordMessage> history,
        CancellationToken cancellationToken
    )
    {
        var count = 0;
        try
        {
            await foreach (var message in history.WithCancellation(cancellationToken))
            {
                _imported.Add(message.Id);
                Import(message, cancellationToken);
                if (++count % ProgressEvery == 0 && logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation(
                        "Read {Count} Messages Of History",
                        Formatter.FormatNumber(count)
                    );
                }
            }
        }
        finally
        {
            Release(cancellationToken);
        }

        return count;
    }

    public async Task WriteAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _rows.Reader.WaitToReadAsync(cancellationToken))
            {
                await SaveWaitingAsync();
            }
        }
        catch (OperationCanceledException) { }

        // Rows Still Waiting Are Saved Before Shutdown
        await SaveWaitingAsync();
    }

    public async Task SavedAsync(CancellationToken cancellationToken)
    {
        // Every Row Handed Over So Far Has Reached The Database
        while (Volatile.Read(ref _unsaved) > 0)
        {
            await Task.Delay(s_savedPoll, cancellationToken);
        }
    }

    private void Save(object row)
    {
        Interlocked.Increment(ref _unsaved);
        _rows.Writer.TryWrite(row);
    }

    private bool Held(DiscordMessage message, bool isEdit)
    {
        lock (_gate)
        {
            _held?.Add((message, isEdit));
            return _held is not null;
        }
    }

    private void Release(CancellationToken cancellationToken)
    {
        // Held Messages Run In Order, Those Already Read Skipped
        while (true)
        {
            List<(DiscordMessage Message, bool IsEdit)> waiting;
            lock (_gate)
            {
                if (_held is not { Count: > 0 })
                {
                    _held = null;
                    _imported.Clear();
                    return;
                }

                waiting = _held;
                _held = [];
            }

            foreach (var (message, isEdit) in waiting)
            {
                if (isEdit)
                {
                    Edit(message);
                }
                else if (!_imported.Contains(message.Id) && RollOf(message) is { } roll)
                {
                    Open(roll, cancellationToken);
                }
            }
        }
    }

    private void Import(DiscordMessage message, CancellationToken cancellationToken)
    {
        // History Adds Players, Only Live Messages Rename Them
        if (!message.AuthorIsBot)
        {
            NotePlayer(
                message.AuthorId,
                message.AuthorName,
                message.AuthorDisplayName ?? message.AuthorName,
                live: false
            );
        }

        // A Claimed Card Reads As Rolled, Then Claimed
        var owner =
            message.EditedAt is not null && MudaeText.WasClaimable(message.Content, message.Embed)
                ? MudaeText.OwnerOf(message.Embed?.FooterText)
                : null;
        var rolled =
            owner is null || message.Embed is null
                ? message
                : message with
                {
                    Embed = message.Embed with { FooterText = null },
                };
        if (RollOf(rolled) is not { } roll)
        {
            return;
        }

        if (owner is not null)
        {
            Settle(roll, owner, message.EditedAt);
        }
        else if (time.GetUtcNow() - roll.RolledAt > s_claimWindow)
        {
            Save(roll);
        }
        else
        {
            Open(roll, cancellationToken);
        }
    }

    private Roll? RollOf(DiscordMessage message)
    {
        if (message.AuthorId != MudaeText.MudaeId)
        {
            if (!message.AuthorIsBot)
            {
                Queue(message);
            }

            return null;
        }

        // Kakera Counts Everywhere, Cards Only Where Rolls Happen
        CountGains(message, isNew: true);
        if (message.ChannelId != rollChannelId)
        {
            return null;
        }

        if (MudaeText.RollLimitOwner(message.Content) is { } limited)
        {
            DropCommandOf(limited, message.SentAt);
            return null;
        }

        // A Player Without A Claim Left Raced Nobody
        if (MudaeText.NoClaimUser(message.Content) is { } refused)
        {
            DropTries(refused);
            return null;
        }

        if (MudaeText.ParseCard(message.Embed) is not { } card)
        {
            return null;
        }

        // Skip Cards Nobody Rolled, Owned Ones Count As Rolls
        var roller = message.SlashUser ?? TakeCommand(_rollCommands, message.SentAt);
        return roller is null
            ? null
            : new Roll
            {
                GuildId = _guild,
                Id = (long)message.Id,
                Name = Cut(card.Name, KakeRankContext.NameLength),
                Kakera = card.Kakera,
                RolledBy = PlayerOf(roller),
                RolledAt = message.SentAt,
                OwnedBy = card.Owner is null ? null : PlayerOf(card.Owner),
            };
    }

    private void Open(Roll roll, CancellationToken cancellationToken)
    {
        // An Owned Card Can Never Be Claimed
        if (roll.OwnedBy is not null)
        {
            Save(roll);
            return;
        }

        lock (_gate)
        {
            if (!_openRolls.TryAdd((ulong)roll.Id, roll))
            {
                return;
            }

            // Claim Tries Count Until The Window Ends, Late Losers Included
            _watched[(ulong)roll.Id] = (roll.RolledAt, []);
        }

        _ = ResolveLaterAsync(roll, cancellationToken);
    }

    private void DropTries(ulong userId)
    {
        lock (_gate)
        {
            foreach (var (_, tries) in _watched.Values)
            {
                tries.Remove(userId);
            }
        }
    }

    private void Edit(DiscordMessage message)
    {
        if (message.AuthorId == MudaeText.MudaeId)
        {
            CountGains(message, isNew: false);
        }

        // Mudae Names The Owner In The Footer Once Claimed
        if (MudaeText.OwnerOf(message.Embed?.FooterText) is not { } owner)
        {
            return;
        }

        Roll? roll;
        lock (_gate)
        {
            if (!_openRolls.Remove(message.Id, out roll))
            {
                return;
            }
        }

        Settle(roll, owner, message.EditedAt);
        _ = ShoutClaimAsync(roll);
    }

    private void Settle(Roll roll, string owner, DateTimeOffset? editedAt)
    {
        roll.ClaimedBy = PlayerOf(owner);
        var edited = Math.Round(((editedAt ?? time.GetUtcNow()) - roll.RolledAt).TotalMilliseconds);

        // The Winner's Own Reaction Times The Claim, Else Mudae's Edit
        int? reacted;
        lock (_gate)
        {
            reacted = _watched.TryGetValue((ulong)roll.Id, out var card)
                ? card
                    .Tries.Values.Where(attempt => attempt.Player == roll.ClaimedBy)
                    .Min(attempt => (int?)attempt.Milliseconds)
                : null;
        }

        var milliseconds = reacted is { } reaction && reaction <= edited ? reaction : edited;

        // An Edit Long After The Card Has No Claim Time
        roll.ClaimMilliseconds =
            milliseconds >= 0 && milliseconds <= s_claimWindow.TotalMilliseconds
                ? (int)milliseconds
                : null;
        Save(roll);
    }

    private async Task ShoutClaimAsync(Roll claim)
    {
        // Fire And Forget, So Every Failure Is Caught Here
        try
        {
            // Just The Speed Under The Card, The Owner's Ask
            if (
                claim.ClaimMilliseconds is { } milliseconds
                && time.GetUtcNow() - claim.RolledAt <= s_roastAge
            )
            {
                await reply((ulong)claim.Id, $"Claimed in {Formatter.FormatSeconds(milliseconds)}");
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning("Failed To Post A Claim With {Type}", exception.GetType().Name);
        }
    }

    private async Task ResolveLaterAsync(Roll roll, CancellationToken cancellationToken)
    {
        // Fire And Forget, So Every Failure Is Caught Here
        try
        {
            var left = s_claimWindow - (time.GetUtcNow() - roll.RolledAt);
            await Task.Delay(left > s_replayGrace ? left : s_replayGrace, time, cancellationToken);
            bool unclaimed;
            List<Attempt> tries;
            lock (_gate)
            {
                unclaimed = _openRolls.Remove((ulong)roll.Id);
                tries = _watched.Remove((ulong)roll.Id, out var card) ? [.. card.Tries.Values] : [];
            }

            // The Window Is Over, So Every Try Is Known
            foreach (var attempt in tries)
            {
                Save(attempt);
            }

            if (!unclaimed)
            {
                return;
            }

            Save(roll);
            if (roll.Kakera >= BigMissKakera && time.GetUtcNow() - roll.RolledAt <= s_roastAge)
            {
                await RoastAsync(roll, cancellationToken);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            logger.LogWarning("Failed To Post A Big Miss With {Type}", exception.GetType().Name);
        }
    }

    private async Task RoastAsync(Roll miss, CancellationToken cancellationToken)
    {
        int version;
        lock (_gate)
        {
            if (time.GetUtcNow() - _lastRoastAt < s_roastCooldown)
            {
                return;
            }

            if (_worstMiss is null || miss.Kakera > _worstMiss.Kakera)
            {
                _worstMiss = miss;
            }

            version = ++_missVersion;
        }

        // A Later Miss In The Batch Restarts The Wait
        await Task.Delay(s_roastQuiet, time, cancellationToken);
        Roll worst;
        lock (_gate)
        {
            if (version != _missVersion || _worstMiss is null)
            {
                return;
            }

            worst = _worstMiss;
            _worstMiss = null;
            _lastRoastAt = time.GetUtcNow();
        }

        var roast = s_roasts[Random.Shared.Next(s_roasts.Length)];
        await reply(
            (ulong)worst.Id,
            string.Format(
                Formatter.Culture,
                roast,
                Formatter.FormatName(worst.Name),
                Formatter.FormatKakera(worst.Kakera)
            )
        );
    }

    private void NotePlayer(ulong userId, string username, string displayName, bool live)
    {
        // Saved Once, Again When A Live Name Changes
        lock (_gate)
        {
            if (
                _players.TryGetValue(userId, out var known)
                && (!live || known == (username, displayName))
            )
            {
                return;
            }

            _players[userId] = (username, displayName);
        }

        Save(
            new PlayerSeen(
                new Player
                {
                    Id = (long)userId,
                    Username = Cut(username, KakeRankContext.PlayerLength),
                    DisplayName = Cut(displayName, KakeRankContext.PlayerLength),
                },
                live
            )
        );
    }

    private void Queue(DiscordMessage message)
    {
        lock (_gate)
        {
            if (message.ChannelId == rollChannelId && MudaeText.IsRollCommand(message.Content))
            {
                _rollCommands.Add((message.AuthorName, message.SentAt));
            }
            else if (MudaeText.IsDailyKakeraCommand(message.Content))
            {
                // Each Channel Answers Its Own Daily Kakera
                if (!_dailyCommands.TryGetValue(message.ChannelId, out var commands))
                {
                    commands = [];
                    _dailyCommands[message.ChannelId] = commands;
                }

                commands.Add((message.AuthorName, message.SentAt));
            }
        }
    }

    private string? TakeCommand(
        List<(string Player, DateTimeOffset SentAt)> commands,
        DateTimeOffset answeredAt
    )
    {
        lock (_gate)
        {
            // Commands Mudae Never Answered Expire
            commands.RemoveAll(command => answeredAt - command.SentAt > s_commandAge);
            while (
                commands.FindIndex(command => command.SentAt <= answeredAt) is var index and >= 0
            )
            {
                var (player, sentAt) = commands[index];
                commands.RemoveAt(index);

                // An Old Unanswered Command Never Takes Another Player's Answer
                if (
                    answeredAt - sentAt <= s_staleCommand
                    || !commands.Exists(command =>
                        command.SentAt <= answeredAt && command.Player != player
                    )
                )
                {
                    return player;
                }
            }

            return null;
        }
    }

    private string? DailyOwner(DiscordMessage message)
    {
        lock (_gate)
        {
            return _dailyCommands.TryGetValue(message.ChannelId, out var commands)
                ? TakeCommand(commands, message.SentAt)
                : null;
        }
    }

    private void DropCommandOf(string player, DateTimeOffset repliedAt)
    {
        lock (_gate)
        {
            var index = _rollCommands.FindIndex(command =>
                command.SentAt <= repliedAt
                && command.Player.Equals(player, StringComparison.OrdinalIgnoreCase)
            );
            if (index >= 0)
            {
                _rollCommands.RemoveAt(index);
            }
        }
    }

    private void CountGains(DiscordMessage message, bool isNew)
    {
        // Button Clicks, Divorces And Daily Kakera, Each Line Once
        List<(string Player, int Amount, GainSource Source)> gains =
        [
            .. MudaeText
                .KakeraGains(message.Content)
                .Select(gain => (gain.Player, gain.Amount, GainSource.Click)),
        ];
        if (MudaeText.Divorce(message.Content) is { } divorce)
        {
            gains.Add((divorce.Player, divorce.Amount, GainSource.Divorce));
        }

        // Only A New Answer Takes A Waiting Command
        if (
            isNew
            && MudaeText.DailyKakera(message.Content) is { } daily
            && DailyOwner(message) is { } owner
        )
        {
            gains.Add((owner, daily, GainSource.Daily));
        }

        for (var line = 0; line < gains.Count; line++)
        {
            Save(
                new Gain
                {
                    GuildId = _guild,
                    MessageId = (long)message.Id,
                    Line = line,
                    Player = PlayerOf(gains[line].Player),
                    Amount = gains[line].Amount,
                    Source = gains[line].Source,
                    GainedAt = message.SentAt,
                }
            );
        }
    }

    private async Task SaveWaitingAsync()
    {
        while (true)
        {
            var batch = new List<object>();
            while (batch.Count < BatchSize && _rows.Reader.TryRead(out var row))
            {
                batch.Add(row);
            }

            if (batch.Count == 0)
            {
                return;
            }

            if (await SaveAsync(batch) is null)
            {
                Interlocked.Add(ref _unsaved, -batch.Count);
                continue;
            }

            // A Failed Batch Is Saved Row By Row, Duplicates Skipped
            foreach (var row in batch)
            {
                if (await SaveAsync([row]) is { } failure && !IsDuplicate(failure))
                {
                    // An Outage Passes, So The Row Waits Instead Of Vanishing
                    var tries = _failures.GetValueOrDefault(row) + 1;
                    if (tries < SaveTries)
                    {
                        _failures[row] = tries;
                        _ = RetryLaterAsync(row);
                        continue;
                    }

                    logger.LogWarning(
                        "Failed To Save A {Row} With {Type}",
                        row.GetType().Name,
                        failure.GetType().Name
                    );
                }

                _failures.Remove(row);
                Interlocked.Decrement(ref _unsaved);
            }
        }
    }

    private async Task RetryLaterAsync(object row)
    {
        // Still Counted As Unsaved, So Recaps Wait For It
        await Task.Delay(s_retryPause, time);
        _rows.Writer.TryWrite(row);
    }

    private async Task<Exception?> SaveAsync(IReadOnlyList<object> rows)
    {
        // The Writer Never Dies, A Failure Is Handed Back
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync();
            await SavePlayersAsync(context, rows);
            context.AddRange(await UnsavedAsync(context, rows));
            await context.SaveChangesAsync();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static async Task<List<object>> UnsavedAsync(
        KakeRankContext context,
        IReadOnlyList<object> rows
    )
    {
        // Rows Saved Before Are Left Out, So Inserts Never Clash
        var rollIds = rows.OfType<Roll>().Select(roll => roll.Id).ToList();
        var gainIds = rows.OfType<Gain>().Select(gain => gain.MessageId).Distinct().ToList();
        var savedRolls =
            rollIds.Count == 0
                ? []
                : (
                    await context
                        .Rolls.Where(roll => rollIds.Contains(roll.Id))
                        .Select(roll => roll.Id)
                        .ToListAsync()
                ).ToHashSet();
        var savedGains =
            gainIds.Count == 0
                ? []
                : (
                    await context
                        .Gains.Where(gain => gainIds.Contains(gain.MessageId))
                        .Select(gain => new { gain.MessageId, gain.Line })
                        .ToListAsync()
                )
                    .Select(gain => (gain.MessageId, gain.Line))
                    .ToHashSet();
        var unsaved = new List<object>();
        var keys = new HashSet<(long Id, int Line)>();
        foreach (var row in rows)
        {
            if (row is PlayerSeen)
            {
                continue;
            }

            // Claim Tries Are Live Only, Never Replayed
            if (row is Attempt)
            {
                unsaved.Add(row);
                continue;
            }

            (long Id, int Line) key = row is Gain gain
                ? (gain.MessageId, gain.Line)
                : (((Roll)row).Id, -1);
            var saved = key.Line < 0 ? savedRolls.Contains(key.Id) : savedGains.Contains(key);
            if (!saved && keys.Add(key))
            {
                unsaved.Add(row);
            }
        }

        return unsaved;
    }

    private static async Task SavePlayersAsync(KakeRankContext context, IReadOnlyList<object> rows)
    {
        // History Adds, Live Names Update, Renames Take Their Rows
        foreach (var (player, live) in rows.OfType<PlayerSeen>())
        {
            var saved = await context.Players.FindAsync(player.Id);
            if (saved is null)
            {
                context.Players.Add(player);
                continue;
            }

            if (!live)
            {
                continue;
            }

            if (saved.Username != player.Username)
            {
                await RenameAsync(context, saved.Username, player.Username);
            }

            saved.Username = player.Username;
            saved.DisplayName = player.DisplayName;
        }
    }

    private static async Task RenameAsync(KakeRankContext context, string from, string to)
    {
        // Rows Hold Mudae's Username, So They Follow The New One
        await context
            .Rolls.Where(roll => roll.RolledBy == from)
            .ExecuteUpdateAsync(setters => setters.SetProperty(roll => roll.RolledBy, to));
        await context
            .Rolls.Where(roll => roll.ClaimedBy == from)
            .ExecuteUpdateAsync(setters => setters.SetProperty(roll => roll.ClaimedBy, to));
        await context
            .Rolls.Where(roll => roll.OwnedBy == from)
            .ExecuteUpdateAsync(setters => setters.SetProperty(roll => roll.OwnedBy, to));
        await context
            .Gains.Where(gain => gain.Player == from)
            .ExecuteUpdateAsync(setters => setters.SetProperty(gain => gain.Player, to));
        await context
            .Attempts.Where(attempt => attempt.Player == from)
            .ExecuteUpdateAsync(setters => setters.SetProperty(attempt => attempt.Player, to));
    }

    private static bool IsDuplicate(Exception exception)
    {
        return exception
            is DbUpdateException { InnerException: SqlException { Number: 2627 or 2601 } };
    }

    private static string Cut(string text, int length)
    {
        return text.Length <= length ? text : text[..length];
    }

    private sealed record PlayerSeen(Player Player, bool Live);

    public static string PlayerOf(string name)
    {
        return name.Equals(LockedAccount, StringComparison.OrdinalIgnoreCase)
            ? NewAccount
            : Cut(name, KakeRankContext.PlayerLength);
    }
}
