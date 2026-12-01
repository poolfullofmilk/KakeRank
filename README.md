# KakeRank

## Features
- Ranks the fastest claims, best cards, steals and kakera, for today and all time
- Shows `!stats` for any player and `!seen` for any character
- Posts a recap in your chat channel every evening and every Sunday
- Roasts the biggest card nobody claimed, a little
- Serves several servers at once, each with its own boards and recaps

## Quick start
1. Create a bot on the [Discord Developer Portal](https://discord.com/developers/applications) with Message Content Intent on
2. Invite it with the `bot` and `applications.commands` scopes
3. List your servers in `appsettings.json`, deploy it and set the token as `Discord__Token`

## ⚠️ Important
- It only reads and posts, it never rolls or claims for anyone
- Days and recaps run in Brussels time

## Technical details
- .NET 11 with Discord.Net and EF Core on Azure SQL, hosted on Azure App Service
- MIT, see [LICENSE.txt](LICENSE.txt)
