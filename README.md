# KakeRank

A Discord bot that turns your server's Mudae rolls into leaderboards, daily and weekly recaps and a little friendly roasting.

## Features
- `!board` shows today's fastest claims, who got sniped, the best cards, most steals and most kakera earned; `!board all` shows the records of all time
- `!seen Naruto` tells when a character was last rolled, by whom and who got it
- `!stats` shows your rolls, claims, steals, fastest and best claim and kakera earned from buttons, divorces and daily kakera today, `!stats all` all time; `!stats @Player` shows theirs
- `!snipe` lists everyone who deleted a message in any channel in the last 5 minutes, how many, and their newest deleted messages
- `!help` or `/help` lists the commands, and the bot's profile lists them like Mudae's
- A recap of the last 24 hours lands in your chat channel every evening at 21:00, and one of the whole week every Sunday
- `Claimed in 1.40s` under every claim, and a short roast under the biggest unclaimed card of a roll batch worth 500ka or more
- Every command answers at once with `Loading ...`, its dots moving until the answer replaces it
- Everyone shows by their server display name, and players are kept by Discord id so a new username keeps their stats
- Rolls of characters someone already owns count as rolls, never as misses
- Serves several servers at once, each with its own channels, boards and recaps, nothing shared but the players
- Reads the whole channel history on its first start and fills any gap after a restart by itself

## Quick start
1. Create an application on the [Discord Developer Portal](https://discord.com/developers/applications), copy its bot token and turn on Message Content Intent
2. Invite it with the scopes `bot` and `applications.commands` and the permissions View Channels, Send Messages, Embed Links and Read Message History
3. List each server under `Discord:Servers` in `appsettings.json` (its id, roll channel, and optionally a recap and harem channel), deploy it and set the token as `Discord__Token`

## ⚠️ Important
- It only reads and posts, it never rolls, claims, reacts or clicks anything for anyone
- Each server has one Mudae roll channel, days and recaps run in Brussels time
- Stats come from Mudae's own messages, so they cover everything the bot can read in the channel
- Got Sniped comes from claim reactions seen live, so it starts empty and never sees button claims on wished cards
- Right after a start it reads the history it missed first; until then `!board`, `!stats` and `!seen` say it is still reading
- A row the database refuses is tried again for 10 minutes before it is given up
- `!snipe` only knows messages it saw sent while online and keeps 5 minutes in memory, so a restart starts it empty

## Technical details
- .NET 11 with Discord.Net and EF Core on Azure SQL, hosted on Azure App Service
- Rolls, rollers, claims and kakera are read from Mudae's cards, their edits and its replies
- MIT, see [LICENSE.txt](LICENSE.txt)
