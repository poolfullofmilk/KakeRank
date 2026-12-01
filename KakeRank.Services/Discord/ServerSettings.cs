namespace KakeRank.Services.Discord;

public sealed class ServerSettings
{
    public ulong GuildId { get; init; }

    public ulong RollChannelId { get; init; }

    // The Recap Goes To Chat, Else To The Roll Channel
    public ulong RecapChannelId { get; init; }

    // Divorces And Daily Kakera, Where A Server Moved Them
    public ulong HaremChannelId { get; init; }

    public ulong RecapChannel => RecapChannelId == 0 ? RollChannelId : RecapChannelId;
}
