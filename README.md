# KakeRank

A Discord bot that turns your server's Mudae rolls into leaderboards, daily and weekly recaps and a little friendly roasting.

## Features
- `!board` shows today's fastest claims, who got sniped, most steals and most kakera
- `!top` lists today's most valuable cards and who claimed them how fast
- `!seen <character>` tells when a character was last rolled, by whom and who got it
- `!alltime` shows the records: fastest claims, snipes, steals, most robbed, kakera, rolls, claims, best claims and biggest misses
- `!snipe` lists everyone who deleted a message in any channel in the last hour, how many, and their newest deleted messages
- `!help` or `/help` lists everything, and the bot's profile lists the commands like Mudae's
- A recap of the last 24 hours lands in your chat channel every evening at 21:00, and one of the whole week every Sunday
- A short roast under the biggest unclaimed card of a roll batch worth 500ka or more
- Reads the whole channel history on its first start and fills any gap after a restart by itself

## Quick start
1. Create an application on the [Discord Developer Portal](https://discord.com/developers/applications), copy its bot token and turn on Message Content Intent
2. Invite it with the scopes `bot` and `applications.commands` and the permissions View Channels, Send Messages, Embed Links and Read Message History
3. Put your roll and recap channel ids in `appsettings.json`, deploy it and set the token as `Discord__Token`

## ⚠️ Important
- It only reads and posts, it never rolls, claims, reacts or clicks anything for anyone
- Made for one server with one Mudae channel, with days and the recaps in Brussels time
- Stats come from Mudae's own messages, so they cover everything the bot can read in the channel
- Got Sniped comes from claim reactions seen live, so it starts empty and never sees button claims on wished cards
- `!snipe` only knows messages it saw sent while online and keeps an hour in memory, so a restart starts it empty

## Technical details
- .NET 11 with Discord.Net and EF Core on Azure SQL, hosted on Azure App Service
- Rolls, rollers, claims and kakera are read from Mudae's cards, their edits and its replies
- MIT, see [LICENSE.txt](LICENSE.txt)
