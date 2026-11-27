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

    // A Thousand Messages After The Recap Time Are Searched
    private const int RecapPages = 10;

    // ponytail: deletes older than the cache have no author
    private const int MessageCache = 1000;

    // Cards Link To Their Roll In The Channel
    private readonly Leaderboard _leaderboard = new(
        contextFactory,
        TimeProvider.System,
        $"https://discord.com/channels/{configuration["Discord:GuildId"]}/{configuration["Discord:ChannelId"]}/"
    );
    private bool _registered;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var token = configuration["Discord:Token"];
        var channelId = configuration.GetValue<ulong>("Discord:ChannelId");

        // The Recap Goes To Chat, Shoutouts Stay With The Card
        var recapChannelId = configuration.GetValue("Discord:RecapChannelId", channelId);

        // Divorces And Daily Kakera Moved To The Harem Channel
        var haremChannelId = configuration.GetValue<ulong>("Discord:HaremChannelId");
        if (string.IsNullOrWhiteSpace(token) || channelId == 0)
        {
            logger.LogWarning("Skipped Discord, No Token Or Channel Set");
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
        var watcher = new RollWatcher(
            contextFactory,
            logger,
            TimeProvider.System,
            (messageId, text) => ReplyAsync(client, channelId, messageId, text),
            channelId
        );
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
            if (client.GetChannel(channelId) is null || client.GetChannel(recapChannelId) is null)
            {
                logger.LogWarning("Found No Roll Or Recap Channel, Check The Server");
            }

            ready.TrySetResult();
            return Task.CompletedTask;
        };

        // Live Messages Wait Until The Missed History Is Read
        watcher.HoldLive();
        client.GuildAvailable += guild => RegisterAsync(client, guild, channelId);
        client.MessageReceived += message =>
            Handle(() =>
            {
                if (message.Channel.Id == channelId || message.Channel.Id == haremChannelId)
                {
                    watcher.OnMessage(MessageOf(message), stoppingToken);
                }

                // Answers Run Apart, A Slow Database Never Holds The Gateway
                if (
                    !message.Author.IsBot
                    && message is IUserMessage command
                    && Leaderboard.CommandOf(message.Content ?? "") is var (name, argument)
                )
                {
                    _ = AnswerAsync(command, name, argument, recapChannelId, stoppingToken);
                }
            });
        client.ReactionAdded += (message, channel, reaction) =>
            Handle(() =>
            {
                if (
                    channel.Id == channelId
                    && reaction.User is { IsSpecified: true, Value.IsBot: false }
                )
                {
                    watcher.OnReaction(message.Id, reaction.User.Value.Username);
                }
            });
        client.MessageUpdated += (_, message, channel) =>
            Handle(() =>
            {
                if (channel.Id == channelId)
                {
                    watcher.OnEdit(MessageOf(message));
                }
            });

        client.MessageDeleted += (message, _) => Handle(() => OnDeleted(message));
        client.MessagesBulkDeleted += (messages, _) =>
            Handle(() =>
            {
                foreach (var message in messages)
                {
                    OnDeleted(message);
                }
            });

        client.SlashCommandExecuted += command =>
            Guarded(() => command.RespondAsync(embed: Leaderboard.Help(recapChannelId)));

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
        var imported = ImportHistoryAsync(
            client,
            watcher,
            [channelId, haremChannelId],
            ready.Task,
            stoppingToken
        );
        await Task.WhenAll(
            watcher.WriteAsync(stoppingToken),
            imported,
            PostRecapsAsync(client, watcher, recapChannelId, imported, stoppingToken)
        );
        await client.StopAsync();
    }

    private async Task ImportHistoryAsync(
        DiscordSocketClient client,
        RollWatcher watcher,
        ulong[] channelIds,
        Task ready,
        CancellationToken stoppingToken
    )
    {
        // Everything Since The Last Saved Message, One Channel After Another
        try
        {
            var history = channelIds
                .Where(channelId => channelId != 0)
                .Select(channelId => HistoryAsync(client, watcher, channelId, ready, stoppingToken))
                .Aggregate(AsyncEnumerable.Concat);
            var count = await watcher.ImportAsync(history, stoppingToken);
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation(
                    "Imported {Count} Messages Of History",
                    Formatter.FormatNumber(count)
                );
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            logger.LogWarning("Failed To Import History With {Type}", exception.GetType().Name);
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
        RollWatcher watcher,
        ulong channelId,
        Task imported,
        CancellationToken stoppingToken
    )
    {
        try
        {
            // The First Recap Waits Until History Is Saved
            await imported;
            await watcher.SavedAsync(stoppingToken);
            while (true)
            {
                // A Recap Missed While Offline Or Importing Comes Now
                var recapAt = Leaderboard.LastRecapAt(DateTimeOffset.UtcNow);
                await Guarded(() =>
                    PostRecapAsync(client, channelId, recapAt, weekly: false, stoppingToken)
                );

                // Sunday's Recap Time Also Brings The Week's
                if (Leaderboard.IsWeekly(recapAt))
                {
                    await Guarded(() =>
                        PostRecapAsync(client, channelId, recapAt, weekly: true, stoppingToken)
                    );
                }

                await Task.Delay(Leaderboard.UntilRecap(DateTimeOffset.UtcNow), stoppingToken);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task PostRecapAsync(
        DiscordSocketClient client,
        ulong channelId,
        DateTimeOffset recapAt,
        bool weekly,
        CancellationToken stoppingToken
    )
    {
        var title = Leaderboard.RecapTitle(weekly);
        if (await client.Rest.GetChannelAsync(channelId) is not IMessageChannel channel)
        {
            logger.LogWarning("Skipped The Recap, Recap Channel Not Found");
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

        if (await _leaderboard.RecapAsync(weekly, stoppingToken) is { } recap)
        {
            await channel.SendMessageAsync(embed: recap);
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Posted The {Title}", title);
            }
        }
    }

    private async Task RegisterAsync(DiscordSocketClient client, SocketGuild guild, ulong channelId)
    {
        if (_registered || guild.GetChannel(channelId) is null)
        {
            return;
        }

        // Server Commands Show At Once, Global Ones Take An Hour
        await Guarded(async () =>
        {
            await guild.BulkOverwriteApplicationCommandAsync([Leaderboard.HelpCommand()]);
            _registered = true;
            logger.LogInformation("Registered The Help Command");

            // The Profile Lists The Commands, Like Mudae's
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
        IUserMessage message,
        string command,
        string argument,
        ulong recapChannelId,
        CancellationToken stoppingToken
    )
    {
        // Fire And Forget, So Every Failure Is Caught Here
        var reply = new MessageReference(message.Id, failIfNotExists: false);
        try
        {
            var embed = await _leaderboard.AnswerAsync(
                command,
                argument,
                recapChannelId,
                stoppingToken
            );
            await message.Channel.SendMessageAsync(
                embed: embed,
                allowedMentions: AllowedMentions.None,
                messageReference: reply
            );
        }
        catch (Exception exception)
        {
            logger.LogWarning("Failed To Answer A Command With {Type}", exception.GetType().Name);
            await Guarded(() =>
                message.Channel.SendMessageAsync(
                    "Could not read the stats, try again in a moment",
                    allowedMentions: AllowedMentions.None,
                    messageReference: reply
                )
            );
        }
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

    private void OnDeleted(Cacheable<IMessage, ulong> message)
    {
        // Discord Names No Author, Only A Cached Message Has One
        if (message is { HasValue: true, Value.Author.IsBot: false })
        {
            _leaderboard.OnDelete(
                message.Value.Author.Username,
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
            message.Channel.Id
        );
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
}
