# KakeRank

A Discord bot that turns your server's Mudae rolls into leaderboards, a daily recap and a little friendly roasting.

## Features
- `/board` shows the fastest claims, most steals and most kakera of today or the week
- `/top` lists the most valuable cards rolled and who claimed them how fast
- `/seen` tells when a character was last rolled, by whom and who got it, with names suggested as you type
- A recap of the last 24 hours lands in your chat channel every evening at 21:00
- A short roast under the biggest unclaimed card of a roll batch worth 500 ka or more
- Reads the whole channel history on its first start and fills any gap after a restart by itself

## Quick start
1. Create an application on the [Discord Developer Portal](https://discord.com/developers/applications), copy its bot token and turn on Message Content Intent
2. Invite it with the scopes `bot` and `applications.commands` and the permissions View Channels, Send Messages, Embed Links and Read Message History
3. Put your roll and recap channel ids in `appsettings.json`, deploy it and set the token as `Discord__Token`

## ⚠️ Important
- It only reads and posts, it never rolls, claims or clicks anything for anyone
- Made for one server with one Mudae channel, with days and the recap in Brussels time
- Stats come from Mudae's own messages, so they cover everything the bot can read in the channel

## Technical details
- .NET 11 with Discord.Net and EF Core on Azure SQL, hosted on Azure App Service
- Rolls, rollers, claims and kakera are read from Mudae's cards, their edits and its replies
- GPL-3.0, see [LICENSE.txt](LICENSE.txt)
