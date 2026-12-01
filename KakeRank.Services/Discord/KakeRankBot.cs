using System.Runtime.CompilerServices;
using Discord;
using Discord.WebSocket;
using KakeRank.Data;
using KakeRank.Data.Helpers;
using KakeRank.Data.ViewModels;
using KakeRank.Services.Mudae;
using KakeRank.Services.Stats;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KakeRank.Services.Discord;

public sealed class KakeRankBot(
    IDbContextFactory<KakeRankContext> contextFactory,
    IConfiguration configuration,
    ILogger<KakeRankBot> logger
) : BackgroundService
{
    // Two Copies Online Would Post Everything Twice
    private static readonly TimeSpan s_azureHandover = TimeSpan.FromMinutes(1);

    private const int HistoryPage = 100;

    // Three, Two, One, Two Dots, Until The Answer Comes
    private static readonly string[] s_loading =
    [
        "Loading ...",
        "Loading ..",
        "Loading .",
        "Loading ..",
    ];
    private static readonly TimeSpan s_loadingPace = TimeSpan.FromMilliseconds(300);
    private const string FailedText = "Could not read the stats, try again in a moment";
    private const string BusyText = "Still reading this server's history, try again in a minute";

    // A Thousand Messages After The Recap Time Are Searched
    private const int RecapPages = 10;

    // ponytail: deletes older than the cache have no author
    private const int MessageCache = 1000;

    private bool _profileChecked;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var token = configuration["Discord:Token"];
        var servers = configuration.GetSection("Discord:Servers").Get<ServerSettings[]>() ?? [];
        if (string.IsNullOrWhiteSpace(token) || servers.Length == 0)
        {
            logger.LogWarning("Skipped Discord, No Token Or Server Set");
            return;
        }

        // App Service Keeps The Old Copy Running Briefly
        if (Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is { Length: > 0 })
        {
            await Task.Delay(s_azureHandover, stoppingToken);
        }

        using var client = new DiscordSocketClient(
            new DiscordSocketConfig
            {
                GatewayIntents =
                    GatewayIntents.Guilds
                    | GatewayIntents.GuildMessages
                    | GatewayIntents.GuildMessageReactions
                    | GatewayIntents.MessageContent,
                MessageCacheSize = MessageCache,
            }
        );

        // Each Server Its Own Watcher And Board, Only Players Shared
        var guilds = servers.ToDictionary(
            server => server.GuildId,
            server => new Guild(
                server,
                new RollWatcher(
                    contextFactory,
                    logger,
                    TimeProvider.System,
                    (messageId, text) => ReplyAsync(client, server.RollChannelId, messageId, text),
                    server.RollChannelId,
                    server.GuildId
                ),
                new Leaderboard(
                    contextFactory,
                    TimeProvider.System,
                    $"https://discord.com/channels/{server.GuildId}/{server.RollChannelId}/",
                    server.GuildId
                )
            )
        );
        var watched = guilds
            .Values.SelectMany(guild =>
                new[] { guild.Server.RollChannelId, guild.Server.HaremChannelId }
                    .Where(channelId => channelId != 0)
                    .Select(channelId => (channelId, guild))
            )
            .ToDictionary(pair => pair.channelId, pair => pair.guild);
        client.Log += message =>
        {
            if (message.Severity <= LogSeverity.Warning)
            {
                logger.LogWarning(
                    "Warned By Discord {Source} {Message} {Type}",
                    message.Source,
                    message.Message,
                    message.Exception?.GetType().Name
                );
            }

            return Task.CompletedTask;
        };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Ready += () =>
        {
            foreach (var server in servers)
            {
                if (
                    client.GetChannel(server.RollChannelId) is null
                    || client.GetChannel(server.RecapChannel) is null
                )
                {
                    logger.LogWarning(
                        "Found No Roll Or Recap Channel In Server {Guild}",
                        server.GuildId
                    );
                }
            }

            ready.TrySetResult();
            return Task.CompletedTask;
        };

        // Live Messages Wait Until The Missed History Is Read
        foreach (var guild in guilds.Values)
        {
            guild.Watcher.HoldLive();
        }

        client.GuildAvailable += guild =>
            guilds.ContainsKey(guild.Id) ? RegisterAsync(client, guild) : Task.CompletedTask;
        client.MessageReceived += message =>
            Handle(() =>
            {
                // Servers Without Settings Are Ignored
                if (
                    message.Channel is not IGuildChannel channel
                    || !guilds.TryGetValue(channel.GuildId, out var guild)
                )
                {
                    return;
                }

                // Everyone Seen Live Keeps Their Display Name Current
                if (!message.Author.IsBot)
                {
                    guild.Watcher.OnPlayer(
                        message.Author.Id,
                        message.Author.Username,
                        DisplayNameOf(message.Author)
                    );
                }

                if (watched.ContainsKey(message.Channel.Id))
                {
                    guild.Watcher.OnMessage(MessageOf(message), stoppingToken);
                }

                // Answers Run Apart, A Slow Database Never Holds The Gateway
                if (
                    !message.Author.IsBot
                    && message is IUserMessage command
                    && Leaderboard.CommandOf(message.Content ?? "") is var (name, argument)
                )
                {
                    // A Tagged Player Reads As Their Username
                    var named = message.MentionedUsers.Aggregate(
                        argument,
                        (text, user) =>
                            text.Replace(
                                MentionUtils.MentionUser(user.Id),
                                user.Username,
                                StringComparison.Ordinal
                            )
                    );
                    _ = AnswerAsync(guild, command, name, named, stoppingToken);
                }
            });
        client.ReactionAdded += (message, channel, reaction) =>
            Handle(() =>
            {
                if (
                    watched.TryGetValue(channel.Id, out var guild)
                    && channel.Id == guild.Server.RollChannelId
                    && reaction.User is { IsSpecified: true, Value.IsBot: false }
                )
                {
                    var user = reaction.User.Value;
                    guild.Watcher.OnPlayer(user.Id, user.Username, DisplayNameOf(user));
                    guild.Watcher.OnReaction(message.Id, user.Id, user.Username);
                }
            });
        client.MessageUpdated += (_, message, channel) =>
            Handle(() =>
            {
                if (
                    watched.TryGetValue(channel.Id, out var guild)
                    && channel.Id == guild.Server.RollChannelId
                )
                {
                    guild.Watcher.OnEdit(MessageOf(message));
                }
            });

        client.MessageDeleted += (message, _) => Handle(() => OnDeleted(guilds, message));
        client.MessagesBulkDeleted += (messages, _) =>
            Handle(() =>
            {
                foreach (var message in messages)
                {
                    OnDeleted(guilds, message);
                }
            });

        client.SlashCommandExecuted += command =>
            Guarded(() => command.RespondAsync(embed: Leaderboard.Help()));

        // A Refused Token Must Never Take The Site Down
        try
        {
            await client.LoginAsync(TokenType.Bot, token);
            await client.StartAsync();
        }
        catch (Exception exception)
        {
            logger.LogError("Failed To Sign In To Discord With {Type}", exception.GetType().Name);
            return;
        }

        logger.LogInformation("Signed In To Discord");
        await Task.WhenAll(
            guilds.Values.Select(async guild =>
            {
                var imported = ImportHistoryAsync(client, guild, ready.Task, stoppingToken);
                await Task.WhenAll(
                    guild.Watcher.WriteAsync(stoppingToken),
                    imported,
                    PostRecapsAsync(client, guild, imported, stoppingToken)
                );
            })
        );
        await client.StopAsync();
    }

    private async Task ImportHistoryAsync(
        DiscordSocketClient client,
        Guild guild,
        Task ready,
        CancellationToken stoppingToken
    )
    {
        // Everything Since The Last Saved Message, One Channel After Another
        try
        {
            var history = new[] { guild.Server.RollChannelId, guild.Server.HaremChannelId }
                .Where(channelId => channelId != 0)
                .Select(channelId =>
                    HistoryAsync(client, guild.Watcher, channelId, ready, stoppingToken)
                )
                .Aggregate(AsyncEnumerable.Concat);
            var count = await guild.Watcher.ImportAsync(history, stoppingToken);
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation(
                    "Imported {Count} Messages Of History In Server {Guild}",
                    Formatter.FormatNumber(count),
                    guild.Server.GuildId
                );
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            logger.LogWarning(
                "Failed To Import History In Server {Guild} With {Type}",
                guild.Server.GuildId,
                exception.GetType().Name
            );
        }
    }

    private static async IAsyncEnumerable<DiscordMessage> HistoryAsync(
        DiscordSocketClient client,
        RollWatcher watcher,
        ulong channelId,
        Task ready,
        [EnumeratorCancellation] CancellationToken stoppingToken
    )
    {
        await ready.WaitAsync(stoppingToken);

        // Cached Live Messages Would Skip The Gap, So REST
        if (await client.Rest.GetChannelAsync(channelId) is not IMessageChannel channel)
        {
            yield break;
        }

        // Discord Serves A Hundred At A Time, Oldest First
        var after = await watcher.ResumeFromAsync(channelId, stoppingToken);
        while (true)
        {
            var page = (
                await channel
                    .GetMessagesAsync(
                        after,
                        Direction.After,
                        HistoryPage,
                        options: new RequestOptions { CancelToken = stoppingToken }
                    )
                    .FlattenAsync()
            )
                .OrderBy(message => message.Id)
                .ToList();
            foreach (var message in page)
            {
                yield return MessageOf(message);
            }

            if (page.Count < HistoryPage)
            {
                yield break;
            }

            after = page[^1].Id;
        }
    }

    private async Task PostRecapsAsync(
        DiscordSocketClient client,
        Guild guild,
        Task imported,
        CancellationToken stoppingToken
    )
    {
        try
        {
            // The First Recap Waits Until History Is Saved
            await imported;
            await guild.Watcher.SavedAsync(stoppingToken);
            guild.Ready.TrySetResult();
            while (true)
            {
                // A Recap Missed While Offline Or Importing Comes Now
                var recapAt = Leaderboard.LastRecapAt(DateTimeOffset.UtcNow);
                await Guarded(() =>
                    PostRecapAsync(client, guild, recapAt, weekly: false, stoppingToken)
                );

                // Sunday's Recap Time Also Brings The Week's
                if (Leaderboard.IsWeekly(recapAt))
                {
                    await Guarded(() =>
                        PostRecapAsync(client, guild, recapAt, weekly: true, stoppingToken)
                    );
                }

                await Task.Delay(Leaderboard.UntilRecap(DateTimeOffset.UtcNow), stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task PostRecapAsync(
        DiscordSocketClient client,
        Guild guild,
        DateTimeOffset recapAt,
        bool weekly,
        CancellationToken stoppingToken
    )
    {
        var title = Leaderboard.RecapTitle(weekly);
        if (
            await client.Rest.GetChannelAsync(guild.Server.RecapChannel)
            is not IMessageChannel channel
        )
        {
            logger.LogWarning(
                "Skipped The Recap In Server {Guild}, Recap Channel Not Found",
                guild.Server.GuildId
            );
            return;
        }

        // Posted Already, By This Copy Or The One Before
        var after = DiscordMessage.IdAt(recapAt);
        for (var page = 0; page < RecapPages; page++)
        {
            var messages = (
                await channel
                    .GetMessagesAsync(
                        after,
                        Direction.After,
                        HistoryPage,
                        options: new RequestOptions { CancelToken = stoppingToken }
                    )
                    .FlattenAsync()
            ).ToList();
            if (
                messages.Any(message =>
                    message.Author.Id == client.CurrentUser.Id
                    && message.Embeds.Any(embed => embed.Title == title)
                )
            )
            {
                return;
            }

            if (messages.Count < HistoryPage)
            {
                break;
            }

            after = messages.Max(message => message.Id);
        }

        if (await guild.Board.RecapAsync(weekly, stoppingToken) is { } recap)
        {
            await channel.SendMessageAsync(embed: recap);
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation(
                    "Posted The {Title} In Server {Guild}",
                    title,
                    guild.Server.GuildId
                );
            }
        }
    }

    private async Task RegisterAsync(DiscordSocketClient client, SocketGuild guild)
    {
        // Server Commands Show At Once, Global Ones Take An Hour
        await Guarded(async () =>
        {
            await guild.BulkOverwriteApplicationCommandAsync([Leaderboard.HelpCommand()]);
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Registered The Help Command In Server {Guild}", guild.Id);
            }

            // The Profile Lists The Commands, Like Mudae's, Checked Once
            if (_profileChecked)
            {
                return;
            }

            _profileChecked = true;
            var application = await client.GetApplicationInfoAsync();
            if (application.Description != Leaderboard.About)
            {
                await client.Rest.ModifyCurrentBotApplicationAsync(properties =>
                    properties.Description = Leaderboard.About
                );
                logger.LogInformation("Updated The Bot's Description");
            }
        });
    }

    private async Task AnswerAsync(
        Guild guild,
        IUserMessage message,
        string command,
        string argument,
        CancellationToken stoppingToken
    )
    {
        // Fire And Forget, So Every Failure Is Caught Here
        var reply = new MessageReference(message.Id, failIfNotExists: false);
        IUserMessage? answer = null;
        try
        {
            // Half Read History Would Show Wrong Numbers, So Say So
            if (Leaderboard.ReadsHistory(command) && !guild.Ready.Task.IsCompleted)
            {
                await message.Channel.SendMessageAsync(
                    BusyText,
                    allowedMentions: AllowedMentions.None,
                    messageReference: reply
                );
                return;
            }

            // The Loading Reply Shows At Once, The Answer Replaces It
            answer = await message.Channel.SendMessageAsync(
                s_loading[0],
                allowedMentions: AllowedMentions.None,
                messageReference: reply
            );
            using var loaded = new CancellationTokenSource();
            var dots = AnimateAsync(answer, loaded.Token);
            Embed embed;
            try
            {
                embed = await guild.Board.AnswerAsync(
                    command,
                    argument,
                    message.Author.Username,
                    stoppingToken
                );
            }
            finally
            {
                // The Last Dot Lands Before The Answer, Never After
                await loaded.CancelAsync();
                await dots;
            }

            await answer.ModifyAsync(properties =>
            {
                properties.Content = "";
                properties.Embed = embed;
            });
        }
        catch (Exception exception)
        {
            logger.LogWarning("Failed To Answer A Command With {Type}", exception.GetType().Name);
            await Guarded(async () =>
            {
                if (answer is null)
                {
                    await message.Channel.SendMessageAsync(
                        FailedText,
                        allowedMentions: AllowedMentions.None,
                        messageReference: reply
                    );
                }
                else
                {
                    await answer.ModifyAsync(properties => properties.Content = FailedText);
                }
            });
        }
    }

    private static async Task AnimateAsync(
        IUserMessage loading,
        CancellationToken cancellationToken
    )
    {
        // A Missed Dot Is Harmless, The Answer Replaces Them All
        try
        {
            // Discord Allows 5 Edits A Second, Three Leave Room
            for (var step = 1; ; step++)
            {
                await Task.Delay(s_loadingPace, cancellationToken);
                var text = s_loading[step % s_loading.Length];
                await loading.ModifyAsync(properties => properties.Content = text);
            }
        }
        catch (Exception) { }
    }

    private static async Task ReplyAsync(
        DiscordSocketClient client,
        ulong channelId,
        ulong messageId,
        string text
    )
    {
        if (client.GetChannel(channelId) is IMessageChannel channel)
        {
            await channel.SendMessageAsync(
                text,
                allowedMentions: AllowedMentions.None,
                messageReference: new MessageReference(messageId, failIfNotExists: false)
            );
        }
    }

    private static void OnDeleted(
        Dictionary<ulong, Guild> guilds,
        Cacheable<IMessage, ulong> message
    )
    {
        // Discord Names No Author, Only A Cached Message Has One
        if (
            message is { HasValue: true, Value.Author.IsBot: false }
            && message.Value.Channel is IGuildChannel channel
            && guilds.TryGetValue(channel.GuildId, out var guild)
        )
        {
            guild.Board.OnDelete(
                message.Value.Author.Username,
                DisplayNameOf(message.Value.Author),
                message.Value.Channel.Id,
                message.Value.Content ?? ""
            );
        }
    }

    private static DiscordMessage MessageOf(IMessage message)
    {
        var embed = message.Embeds.FirstOrDefault();
        return new DiscordMessage(
            message.Id,
            message.Author.Id,
            message.Author.Username,
            message.Author.IsBot,
            message.Content ?? "",
            embed is null
                ? null
                : new MessageEmbed(
                    embed.Author?.Name,
                    embed.Description,
                    embed.Footer?.Text,
                    embed.Image is not null
                ),
            (message as IUserMessage)?.InteractionMetadata?.User?.Username,
            message.EditedTimestamp,
            message.Channel.Id,
            DisplayNameOf(message.Author)
        );
    }

    private static string DisplayNameOf(IUser user)
    {
        // The Server Nickname, Then The Global Name, Then The Username
        return (user as IGuildUser)?.DisplayName ?? user.GlobalName ?? user.Username;
    }

    private Task Handle(Action work)
    {
        // One Bad Message Never Stops The Bot
        try
        {
            work();
        }
        catch (Exception exception)
        {
            logger.LogWarning("Failed To Read A Message With {Type}", exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    private async Task Guarded(Func<Task> work)
    {
        // A Failed Post Or Reply Never Stops The Bot
        try
        {
            await work();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            logger.LogWarning("Failed To Reach Discord With {Type}", exception.GetType().Name);
        }
    }

    private sealed record Guild(ServerSettings Server, RollWatcher Watcher, Leaderboard Board)
    {
        // Set Once History Is Read And Saved
        public TaskCompletionSource Ready { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
