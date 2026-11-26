# KakeRank

A small Discord bot for the owner's server A.T.F.P.A. that watches Mudae in #waifus and turns it into fun stats. It is a real bot account (Developer Portal), never a user token: it only reads the roll channel and posts its own answers, it never clicks, claims or rolls. Asked for on 25 November 2026 after SniperSuf (a selfbot) got the owner's account `038tu` locked: "very very simple, minimal commands, easy to understand", Discord only, no website. Its rules follow `LetsClip` (the most polished of the owner's apps) and `SniperSuf` (the Mudae knowledge, `SniperSuf/Docs/Mudae.md`), both in `C:\Users\yusuf\source\repos\poolfullofmilk`.

| Project | Holds |
|---|---|
| `KakeRank.Data` (`net11.0`) | `KakeRankContext` (schema `kakerank`, the name and player lengths), `Models` (`Roll`, `Gain`), `ViewModels` (`DiscordMessage` and `MessageEmbed`, what the bot reads of a Discord message, so the logic never touches Discord.Net), `Helpers` (`MudaeText` the Mudae parser and `Formatter` every shown number and name, each with a Debug self test; `AppInfo` the name and version), `Migrations` |
| `KakeRank.Services` (`net11.0`) | `Discord/KakeRankBot` (the hosted service: the Azure handover wait, sign in, reading the channel's history, the mapping of Discord.Net messages, slash command answers, the 21:00 recap loop), `Mudae/RollWatcher` (rolls, rollers, claims, kakera payouts, big miss shoutouts, the history import with live messages held meanwhile, and the one writer that saves rows in batches), `Stats/Leaderboard` (the command list and its slash commands, every answer's embed, the shared ranking queries, Brussels days and recap times) |
| `KakeRank.Bot` (`net11.0`, web SDK) | `Program` (EF with retries, migrations at start, the bot, `/` answering `KakeRank Is Running` so App Service keeps it awake) |

Packages: Discord.Net 3.20.2, EF Core SqlServer 11.0.0, `Microsoft.Data.SqlClient.Extensions.Azure` 7.1.1 (managed identity sign in), EF Core Design 11.0.0 for Debug only. .NET 11 like LetsClip and SniperSuf. No Serilog: the console log is all App Service shows and all a bot this size needs.

The repository is private on GitHub (`poolfullofmilk/KakeRank`, since 25 November 2026), with the README in LetsClip's form (title, tagline, Features, Quick start, Important, Technical details, sentence case) and GPL-3.0 from AFK-Assist. It has no picture yet: a screenshot of the embeds would show the friends' Discord names.

## Every Round, Start To Release

Every step, in order, every round, without being reminded:

1. `git pull` once the repository is on GitHub.
2. Read every file the change touches and its callers before editing. A remark about one place is a pattern: search the whole bot for the same wording, embed or behaviour and fix every place in the same round.
3. Build with `dotnet build KakeRank.slnx`: zero errors and zero warnings.
4. Every check: `dotnet format analyzers` and `dotnet format style` with `--verify-no-changes --severity info` on each of the three projects, `csharpier format . --include-generated` then `csharpier check . --include-generated`, every text file CRLF (Git Bash: `perl -pi -e 's/\r?\n/\r\n/'`, never `sed -i` or PowerShell), no comment over ten words.
5. A ponytail ultra audit over what the round touched. Apply what it finds and say what was cut.
6. Run the scratch harness (see Verify) and, once live, try every touched command in Discord.
7. Update this file for everything that changed.
8. Publish only when the owner says so: commit as one short Title Case line, no body, no attribution, push to `master`, deploy (see Hosting), check the start in the log.
9. Report in a few lines what changed and anything left for the owner.

## What It Does

The owner's picks of 25 November 2026:

- `/board [Today|Week]`: Fastest Claims (each player's quickest claim with its card, `**1.73 s** skinhair on [Darkness](…)`, own rolls included), Most Steals (claims on a roll someone else made) and Most Kakera (kakera from button clicks), top 5 each, ties by name, with an empty line under the first two fields (a zero width space line, `Spaced`, the owner's ask of 26 November 2026: the next title hugged the rows). Until 25 November 2026 late evening Fastest was the average of each player's steals: every number was right, but one slow uncontested claim made a fast player look slow (skinhair's 1.73 s Darkness read `4.75 s Average`) and `2 Claims` counted steals only, which the owner read as wrong; the quickest claim with its card can be checked in Discord at a glance.
- `/top [Today|Week]`: the 10 most valuable cards rolled, who claimed each and how fast, or Unclaimed.
- `/seen <character>`: when the character was last rolled, by whom, who got it, and how often, plus up to three other characters the text fits (`Also found: ...`). Matches rank the exact name in any case first, then names starting with the text, then a word starting with it, then the text anywhere, shorter names and newer rolls first in each (`MatchesAsync`); until 25 November 2026 late evening it took the newest card holding the text, so `Naruto` gave Haku (Naruto) instead of Naruto Uzumaki. The option has Discord autocomplete (`SuggestAsync`, `AutocompleteExecuted`): 25 names ranked the same way, the newest rolls while nothing is typed, names over 100 characters left out as Discord refuses them.
- `/help`: the commands with their descriptions (one list feeds both, `Leaderboard.Commands`), what happens by itself with a link to the recap's channel, and the version.
- One row form everywhere, the owner's ask of 26 November 2026 ("cleaner, with a clickable link that takes you to that message"): a medal or keycap for the place (🥇🥈🥉 then 4️⃣ to 🔟, never `1.`: Discord on phones folds a markdown list's following empty line into its last item, so the gap under Fastest Claims vanished there), the number in bold, then the player, then the card, and every card name a link to its roll in #waifus (`Formatter.FormatLink`, `Leaderboard.CardLink`, from `Discord:GuildId` and `Discord:ChannelId`): board rows (`**11 Steals** skinhair`, `**56,736 ka** vinsmokefigo`), `/top` (`**282 ka** [Elaina](…) · yeldosh in 12.52 s`), every recap line (`🏆 Best Claim **692 ka** [Darkness](…) by skinhair`) and `/seen`'s value, whose title links to the last roll. Board and `/top` say their period in the footer (`Since Midnight`, `Today and the 6 Days Before`), the recap `The 24 Hours Before 21:00`. Discord embeds cannot right align or draw columns that hold on a phone (inline fields stack there, code blocks drop links), so the bold number leading each row is the column. Payouts and steal counts have no one message, so they carry no link; the shoutout is a reply to its card already.
- Lists stop before Discord's limits (1,024 characters a board field, 4,096 for `/top`), leaving rows off rather than failing (`Ranked`).
- A Daily Recap in #lounge (`Discord:RecapChannelId` `1571861034837352480`, the owner's ask of 25 November 2026 evening; #waifus when unset) at 21:00 Brussels covering the 24 hours since the last one (each roll in exactly one recap): rolls, claims, best claim, fastest, top stealer, kakera king, biggest miss, each line only when it happened, skipped on a day without rolls. The first recap after a start waits until history is imported and saved (`RollWatcher.SavedAsync`): on 25 November 2026 the 21:00 recap fell mid import and found no rows, so it posted nothing. Before posting, the bot looks through the recap channel after the recap time (up to 1,000 messages) for its own Daily Recap: found means posted (by this copy or the one before), missing means it posts now, so a recap missed while offline or importing comes as soon as the bot is back, and a timer waking early never posts twice.
- A Big Miss shoutout: a card worth 500 ka or more nobody claimed gets one random light roast as a reply to the card in #waifus, where it happened, at most one per roll batch (the biggest miss, posted once the batch has been quiet for 10 s) and then nothing for 10 minutes.
- "Today" starts at Brussels midnight, "Week" is today and the 6 days before, both right across daylight saving.

## History

The owner's ask of 25 November 2026 evening ("put ALL the data in it"): at every start the bot reads #waifus' history itself through Discord's normal bot API (Read Message History), from 2 minutes before the newest saved message, or from the channel's start when nothing is saved, oldest first, 100 messages a page (`KakeRankBot.HistoryAsync`, `RollWatcher.ResumeFromAsync`, `ImportAsync`). So the first start fills everything since the server began, and every later start fills the gap a deploy or restart left.

- History runs through the same reading as live: the same roller queue, payouts and limit replies. A card older than its 60 s window is settled at once, a younger one stays open for its live claim edit.
- A claim in history is a card whose footer reads `Belongs to` and that Mudae edited, while it was claimable (its description says `React with any emoji to claim!` or its message says `Wished by`). Checked on the two weeks read in the owner's browser: all 6 claimed cards matched, all 20 cards rolled already owned (kakera buttons, never edited) did not, and no free card was ever edited. The claim time is the edit time minus the card's time, and an edit over 60 s after the card leaves the claim without a time (`/top` shows the claimer alone, Fastest skips it).
- Live messages wait while history is read (`HoldLive`), then run in order, those history already read skipped, so nothing is counted twice or out of order. A failed import still lets them run.
- Every row is keyed on its Discord message: a roll on the message id, a payout on the message id and line (a unique index). Saving a row twice is skipped quietly, so importing the same history again changes nothing. Rows are saved 200 at a time, a failed batch row by row.
- The first import, 25 November 2026 at 20:54 to 21:05 Brussels, after the `kakerank` tables were dropped and made again by the fresh migration: 54,744 messages (about 10,000 every 2 minutes) gave 15,061 rolls from 16 November 13:05 UTC on, 371 claims all with a time, 76 steals and 451 payouts, rollers and claimers by username (vinsmokefigo 2,701 rolls, skinhair 2,698, yeldosh 2,560, 038tu 2,380, onizukaaa99 1,843), no warning.
- Checked that evening against Discord itself, the owner's ask ("check if the data is even correct, be thorough"): the 27 windows read in the browser (1,242 messages) matched the database row for row on message id, value and claimer (348 of 348, by a checksum computed on both sides), every browser display name mapped to one username (vFidou is vinsmokefigo, zinjo is yeldosh, Juju is jujuuuu027, Optie is optiefennou, Vendi is vendiqueen, Shikayo is shikayo., Onizuka is onizukaaa99) except three of Juju's cards credited to onizukaaa99, the leftover rule above, after which the tables were dropped and everything imported again (twice: the first fix, a same player rule, lost 33 rolls). The browser's own simulation was wrong once (Kousuke Mamizuka, really 038tu's), the same leftover cause. The final import (21:47 to 22:00 Brussels, 55,073 messages) matched the browser on all 27 windows and all 340 rollers, and over the first import's period kept the same 371 claims and 451 payouts with 15,054 rolls against 15,061: the 7 are cases where Mudae answered over 2 s late while another player rolled, the price of the leftover rule against about 1 card in 100 credited wrong before. Totals then: 15,155 rolls from 16 November 13:05 UTC, 376 claims all with a time, 78 steals, 454 payouts.
- The owner's commands of that night checked again (`/board`, `/seen`): all 47 claims of 25 November up to 23:13 matched Discord on roller, claimer and claim time to the millisecond (claim time is the `(edited)` marker's `datetime` minus the card's), the three largest payouts matched their messages (vinsmokefigo's light kakera +2,516, skinhair's red +2,034, onizukaaa99's chaos +1,305, whose `+20 sp` and `+1 roll stacked` rightly do not count), and the week's quickest claim, optiefennou's 0.98 s on Phantump, is real (edited 0.979 s after the card, Mudae's claim line 10 ms later). So the numbers were right and the fixes above are about reading them.
- The first Daily Recap posted itself in #lounge at 21:40 Brussels on 25 November 2026 (2,010 rolls, best claim Darkness by skinhair, top stealer 038tu with L and Sung Jin-Woo, biggest miss Hitagi Senjougahara 373 ka), with counts still written `2010`; every count reads `2,010` since (`Formatter.FormatNumber`). SniperSuf's own log agreed on every claim it recorded: Darkness 692 ka rolled by 038tu and claimed by skinhair in 1.73 s, L 676 ka and Sung Jin-Woo 454 ka claimed by 038tu, Tomoyo Daidouji and Mimosa Vermillion as 038tu's final hour claims, Himiko Toga 793 ka missed to skinhair, Siesta 204 ka then Sinon 643 ka, Ochako Uraraka 602 ka to shikayo., Kurisu Makise 611 ka stolen from vinsmokefigo.

## How It Reads Mudae

Checked against two weeks of real #waifus history on 25 November 2026 (1,242 messages read in the owner's browser, 368 cards): every rule below held.

- A roll is a Mudae embed with an image, a name and the value on its own line (`**43**<:kakera:…>`) or after a dot (another server's `Animanga roulette · 1,494`), and no page count in its footer. In A.T.F.P.A. a free roll's footer reads `Renzou Shima / Ao no Exorcist - 43 ka` (or `⚠️ 2 ROLLS LEFT ⚠️ · …`), its description ends `React with any emoji to claim!` except on a wished card, which carries a heart claim button instead. Values seen: median 47 ka, 95% under 262, the highest 900.
- Not rolls: a card that already reads `Belongs to` (an `$mk`, or a roll of an owned character, which shows kakera buttons), `$im` answers (`Belongs to vendiqueen ~~ 53 / 53`), harem and wishlist pages (`Page 1 / 2`), tutorial and help embeds. `$im` page turns are edits too, ignored because only cards the bot saw rolled are watched.
- The roller: nobody in A.T.F.P.A. used a slash roll in two weeks, everyone types `$wa`, `$ma`, `$ha`, `$mk` (any case, `$Ma`). Each prefix roll command waits in a queue and the next card Mudae posts goes to the oldest one at most 15 s old and sent before the card; `$mk` takes its command though its owned card is not saved. Mudae sometimes ignores a roll command (seen 24 November 22:30: Onizuka's `$Ha` sent 0.29, 0.42 and 0.69 s after the one before, while its card was still coming, got no card; 17 November 18:33: one of zinjo's `$ma` got none), and such a leftover would take the next card, another player's too. So a waiting command over 2 s old is skipped when a newer command from another player waits too (`s_staleCommand`): Mudae answers within half a second as a rule (2.4 s at most seen), so an older one was ignored. Without it Onizuka's leftovers took Juju's next three cards and zinjo's took 038tu's Kousuke Mamizuka, both found by comparing the database with the browser on 25 November 2026. A same player rule tried first (drop a player's commands within 1 s of the answered one) lost 33 real rolls, since Mudae does answer some quick pairs, and was replaced; skipping only for another player's newer command never loses a roll (360 of 360 matched in the sample, 3 s would have missed the zinjo case). Mudae's `038tu, the roulette is limited to 16 uses per hour` drops that player's oldest command. A card with no command waiting (its command came before the bot connected) is not saved. In the history, 360 of 368 cards matched their command and every other one sat at the edge of a sampled window; two players rolling in the same second kept their order. A slash roll names its user (`InteractionMetadata`). `$ wa` with a space is no roll command.
- A claim is Mudae's edit of the card's footer to `Belongs to <username>` (seen live: Ellie, rolled by zinjo, claimed by vendiqueen). Its time is the edit time minus the card's post time. A card is watched in memory for 60 s from its post (45 s to claim plus a margin), a replayed older card for 5 s more, so a resumed connection's late edits still land. The roll is saved once, when its fate is known.
- Kakera payouts are Mudae's `<player> +1,628 ($k)` lines (`(Free)` ones and broken down light kakera included). Each message's lines count once, an edit adds only new lines. `$dk` (`+187 added to your kakera collection`) and every other `+` line do not count.
- Players are Discord usernames, as Mudae writes them (`onizukaaa99`, `shikayo.`). Names show as written: markdown characters are escaped and names over 80 characters are cut, so no embed passes Discord's limits.

## Build And Run

```bash
dotnet build KakeRank.slnx
dotnet run --project KakeRank.Bot --launch-profile KakeRank
```

Locally it uses LocalDB `KakeRank` (`appsettings.Development.json`) on `http://localhost:5091` and runs without a token (it logs `Skipped Discord, No Token Or Channel Set`). To try it against Discord locally, store the token in user secrets, never in a file: `dotnet user-secrets set Discord:Token <token> --project KakeRank.Bot`. Only one copy may run with the token at a time, or every recap and shoutout posts twice: stop the Azure app first.

A migration: `dotnet ef migrations add Name --project KakeRank.Data --startup-project KakeRank.Bot --output-dir Migrations`, then no `/// <inheritdoc />` lines, and rename the class back to the migration's name: the EF 10 tools write `_20261125182902_Initial`.

## Hosting

Live since 25 November 2026, the owner's yes that day.

| What | Where |
|---|---|
| Web app | `kakerank` (https://kakerank.azurewebsites.net), resource group `LetsWatch`, subscription `Mijn Azure Abonnement`, on LetsWatch's plan `LetsWatch` (Linux B1, Belgium Central, no extra cost), runtime `dotnet|11` (the CLI takes `--runtime "dotnet:11"`; `DOTNETCORE:11.0` is refused since .NET 11's runtime name changed), Always On, HTTP/2, HTTPS only, TLS 1.2, FTPS off, console logs to the file system |
| Database | LetsWatch's Azure SQL database `letswatch` on server `letswatch`, schema `kakerank` only. The web app's system assigned identity is the contained user `kakerank` (default schema and owner of `kakerank`, `CREATE TABLE`, no roles), made through a temporary firewall rule removed right after |
| Connection string | `DefaultConnection` (SQLAzure): `Server=tcp:letswatch.database.windows.net,1433;Database=letswatch;Authentication=Active Directory Managed Identity;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;` |
| App settings | `TZ=Europe/Brussels`, and `Discord__Token`, the bot token the owner pasted in the portal on 25 November 2026 (never written down). The server (`GuildId` `1571861033012822058`, for card links), the roll channel (#waifus `1571861239859253329`) and the recap channel (#lounge `1571861034837352480`) are in `appsettings.json` |
| Discord app | `KakeRank`, Application ID `1575228681134018560`, Message Content Intent on, added to A.T.F.P.A. by `o38tu` on 25 November 2026 with View Channels, Send Messages, Embed Links and Read Message History (permissions `84992`) |

The same day SniperSuf's App Service was deleted by the owner and its `sniper` schema, tables and SQL user were dropped, so nothing of SniperSuf is left in Azure.

A deploy, from the repository root, the zip made by Windows' own `tar` from PowerShell:

```powershell
dotnet publish KakeRank.Bot -c Release -o <scratch>\publish
tar -a -c -f <scratch>\app.zip -C <scratch>\publish .
az webapp deploy -g LetsWatch -n kakerank --src-path <scratch>\app.zip --type zip --clean true
```

The first deploy of 25 November 2026 stalled halfway (Kudu stuck on `Running deployment command...`) and left a cut `Microsoft.Data.SqlClient.dll`, so the app crashed with `The module was expected to contain an assembly manifest`. Stopping the app and deploying again with `--clean true` fixed it; against a stopped app the CLI never returns although Kudu finishes, so read `https://kakerank.scm.azurewebsites.net/api/deployments/latest` (status `4`) and compare a file's size in `/api/vfs/site/wwwroot/`. Never Run From Package: it broke SniperSuf's restarts. Check the start in the newest `*_default_docker.log` under `/api/vfs/LogFiles/`: `Signed In To Discord` and `Registered The Slash Commands` once a token is set.

## Setup (Done On 25 November 2026)

1. https://discord.com/developers/applications, New Application `KakeRank`, Bot: Reset Token and copy it (it goes straight into Azure, never into a chat), turn on **Message Content Intent**.
2. Add it to the server with `https://discord.com/oauth2/authorize?client_id=1575228681134018560&scope=bot+applications.commands&permissions=84992` (a link with `APP_ID` left in answers `Invalid form body`, seen that day). It needs Manage Server, which `o38tu` has.
3. Azure portal, App Services, `kakerank`, Settings, Environment variables, Add: name `Discord__Token`, value the token, Apply. The app restarts and signs in a minute later (`Signed In To Discord`, then `Registered The Slash Commands`, seen 20:27 Brussels that day).
4. In #waifus type `/help`. A new token is set the same way and needs nothing else.

## Looks Wrong, Is Not

- On App Service the bot waits 1 minute after a start before it signs in (`s_azureHandover`, from SniperSuf): App Service starts the new copy before it stops the old, and both online would post every shoutout and recap twice.
- Every Discord event is handled in memory at once and every database write goes through one queue (`RollWatcher.WriteAsync`): the shared Basic database once took 35 s on a first read, which would have held Discord's gateway. Slash commands answer on their own task for the same reason, after `DeferAsync`.
- A refused token, missing intent or bad setting logs `Failed To Sign In To Discord` and leaves the site running instead of crash looping it.
- Relative times are Discord's own `<t:unix:R>` markup, so each viewer reads them in their own language and zone; LetsClip's `17th of November at 11:22` form is for apps that draw their own text.
- A deploy to the running app can log an `InvalidProgramException` (or a `BadImageFormatException`) with no KakeRank frame, a minute before the new copy's `Application started`: the old copy reading files the zip deploy is replacing (seen 25 November 2026 at 21:11 UTC). Harmless; the new copy's history import fills whatever the old one missed.
- A row saved twice (a replay, an edit seen again, history read again) never reaches the database: the writer looks up which roll ids and payout lines of a batch are saved already and inserts only the rest (`UnsavedAsync`). Before that, each restart's two minutes of overlap made Entity Framework log every skipped duplicate as `Failed executing DbCommand`, misleading in the log; a duplicate that still slips through is skipped quietly on its key. A database outage logs each row it could not save (`Failed To Save A Roll`) and loses only those; the next start's history import brings them back.
- The board's ranking queries project into `Ranking` with member setters, not a record constructor: SQL can only sort by members it can see. Kakera sums are `long`, a whale never overflows.
- Shoutouts are rare by design: the history from 16 to 26 November 2026 holds 15 unclaimed cards of 500 ka or more, about one every 16 hours (Ram 886 ka rolled by yeldosh on 18 November, checked in Discord: their own wish while their claim was spent, nobody else claimed it).
- The same character twice within seconds is real: Mudae rolled Black Rose Dragon twice for vinsmokefigo on 25 November 2026 at 11:23:18 and 11:23:20 UTC (three such pairs in the history).
- A player over 18 rolls in an hour is real too: `$rolls` resets and kakera chaos `+5 rolls` give vinsmokefigo, skinhair and others 36 in some hours.

## This Project's Working Agreement

The owner's standing rules, from LetsClip and SniperSuf where they apply, on top of the shared `CLAUDE.md`:

- Very very simple, the owner's words of 25 November 2026: four commands, two things it does by itself, nothing behind a setting. A feature that adds nothing is removed.
- Never a selfbot and never anything that plays for a player: KakeRank reads and posts, it never clicks, claims, rolls or reacts. Automation is what got `038tu` locked. Reading #waifus history in the owner's browser is reading only, never typing.
- Everything consistent across the bot: one command list for registration and `/help`, one `Formatter` for every number and name, one `Card` for every embed's colour and title, one set of ranking queries for the board and the recap.
- Text: titles and field names in Title Case with joining words lower case (`Board of the Week`), list rows as labels (`1.32 s Average · 2 Claims`), sentences in sentence case (command descriptions, `/seen`, the roasts, the help text), log lines with every word capitalised and a past tense verb first. Counts say `1 Claim` and `2 Claims`. Kakera reads `1,628 ka` on every machine.
- Reliability before lighter: one bad message, command or recap never stops the bot.
- A handoff says what was done, never that it works: verify, never assume.
- No branches, `master` only, no test projects, the owner decides when to publish.
- Every fix, finding or remark is checked for the same cause everywhere else before calling it done.
- Anything that costs money or creates something in Azure or Discord is asked first.

## Verify

- Build with zero warnings and every check under Every Round step 4.
- The scratch harness of 25 November 2026, a file based app with `#:project` on `KakeRank.Services`, `#:package Microsoft.Extensions.TimeProvider.Testing` and `#:property PublishAot=false`, on a LocalDB database of its own deleted after, under the Dutch culture: 209 checks, all passing. It imports the real 25 November window as Discord serves it now (the same 24 rolls and Ellie's 1.82 s steal read from Mudae's edit, twice without change and without a failed database command), claims and owned cards in history (a wished button claim, an edit long after, kakera cards), history and live messages arriving together, an import failing halfway, the real spam burst of 24 November 22:30 through history and live, zinjo's ignored `$ma` of 17 November before 038tu's card, and two quick commands Mudae both answered; it replays two real #waifus windows through `RollWatcher` (24 rolls of Juju and zinjo with vendiqueen's steal of Ellie in 1.82 s; 038tu hitting the roll limit), every parser rule on real messages, every roll and non roll command, Brussels days and recap times across daylight saving, claims and edits at the window's edges, rollers with `$mk`, `$im`, other bots, limit replies, stale and future commands, shoutout batching, the 10 minute rest, 499 and 500 ka, replays, markdown names, payouts and their edits, duplicates, cut names, a duplicate key, 400 rolls from 12 players, a database outage, shutdown, and every `Leaderboard` answer including ties, midnight, the week's edges, `%`, `_` and `[` in `/seen`, the recap window and Discord's embed limits. Time runs on a `FakeTimeProvider`, so `RollWatcher` and `Leaderboard` take a `TimeProvider`. Run `dotnet build-server shutdown` after such a check.
- Live on Azure: migrations ran through the managed identity, and with the token the bot waited its minute, then logged `Signed In To Discord` and `Registered The Slash Commands` (20:27 Brussels, 25 November 2026). Seen live since: every slash command answered in #lounge, the recap posted there, rolls, claims and payouts saved live (checked 26 November 2026 at 00:15 Brussels: yeldosh's 17 rolls and shikayo.'s Baljeet Tjinder claim in 5.54 s matched Discord). Never seen live yet: a shoutout.
- The sweep of 26 November 2026 night (15,437 rolls, 380 claims, 464 payouts): no claimer or payout name that never rolled, no name in two cases, every claim time between 0.98 s and 45.2 s, no zero kakera, every unclaimed 500 ka card and duplicate pair explained above.
