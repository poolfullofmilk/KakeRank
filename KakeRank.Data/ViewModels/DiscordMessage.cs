namespace KakeRank.Data.ViewModels;

public sealed record DiscordMessage(
    ulong Id,
    ulong AuthorId,
    string AuthorName,
    bool AuthorIsBot,
    string Content,
    MessageEmbed? Embed,
    string? SlashUser,
    DateTimeOffset? EditedAt,
    ulong ChannelId = 0,
    string? AuthorDisplayName = null
)
{
    // Discord Snowflakes Count From The Start Of 2015
    public const long DiscordEpoch = 1420070400000;

    public DateTimeOffset SentAt => TimeOf(Id);

    public static DateTimeOffset TimeOf(ulong id)
    {
        // Discord Ids Carry The Moment The Message Was Sent
        return DateTimeOffset.FromUnixTimeMilliseconds((long)(id >> 22) + DiscordEpoch);
    }

    public static ulong IdAt(DateTimeOffset moment)
    {
        return (ulong)(moment.ToUnixTimeMilliseconds() - DiscordEpoch) << 22;
    }
}
