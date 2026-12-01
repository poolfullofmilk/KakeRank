using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using KakeRank.Data.ViewModels;

namespace KakeRank.Data.Helpers;

public static partial class MudaeText
{
    public const ulong MudaeId = 432610292342587392;

    // Every Mudae Command That Spawns A Card
    private static readonly HashSet<string> s_rollWords =
    [
        "w",
        "h",
        "m",
        "wa",
        "ha",
        "ma",
        "wg",
        "hg",
        "mg",
        "mk",
        "waifu",
        "husbando",
        "marry",
    ];

    // Its Reply Names Nobody, So It Queues Like A Roll
    private static readonly HashSet<string> s_dailyKakeraWords = ["dk", "dailykakera"];

    static MudaeText()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static string Normalize(string? text)
    {
        // Markdown, Invisible Marks And Custom Emoji Ids Mean Nothing Here
        var plain = (text ?? "")
            .Replace("**", "")
            .Replace("__", "")
            .Replace("~~", "")
            .Replace("​", "")
            .Replace('’', '\'');
        return CustomEmoji().Replace(plain, ":${name}:").Trim();
    }

    public static (string Name, int Kakera, string? Owner)? ParseCard(MessageEmbed? embed)
    {
        // A Card Has A Picture, Name And Value, Never Pages
        if (
            embed is not { HasImage: true, AuthorName: { } name }
            || string.IsNullOrWhiteSpace(name)
            || Paging().IsMatch(Normalize(embed.FooterText))
        )
        {
            return null;
        }

        var value = KakeraValue().Match(Normalize(embed.Description));
        return value.Success
            ? (name.Trim(), NumberOf(value.Groups["value"].Value) ?? 0, OwnerOf(embed.FooterText))
            : null;
    }

    public static string? OwnerOf(string? footer)
    {
        return CardOwner().Match(Normalize(footer)) is { Success: true } owner
            ? owner.Groups["owner"].Value
            : null;
    }

    public static bool WasClaimable(string? content, MessageEmbed? embed)
    {
        // Free Rolls Invite A Reaction, Wished Ones Have A Button
        return Normalize(embed?.Description)
                .Contains("react with any emoji to claim", StringComparison.OrdinalIgnoreCase)
            || Normalize(content).Contains("wished by", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsRollCommand(string? content)
    {
        // Anyone's Prefix Roll, So Mudae's Card Matches Its Sender
        return IsCommand(content, s_rollWords);
    }

    public static bool IsDailyKakeraCommand(string? content)
    {
        return IsCommand(content, s_dailyKakeraWords);
    }

    public static int? DailyKakera(string? content)
    {
        return DailyKakeraGain().Match(Normalize(content)) is { Success: true } gain
            ? NumberOf(gain.Groups["amount"].Value)
            : null;
    }

    public static (string Player, int Amount)? Divorce(string? content)
    {
        // The Last Name Before The Divorce Line Is The Player
        return
            DivorceGain().Match(Normalize(content)) is { Success: true } divorce
            && NumberOf(divorce.Groups["amount"].Value) is { } amount
            ? (divorce.Groups["player"].Value, amount)
            : null;
    }

    private static bool IsCommand(string? content, HashSet<string> words)
    {
        var text = (content ?? "").Trim();
        return text.StartsWith('$')
            && text.Length > 1
            && !char.IsWhiteSpace(text[1])
            && text[1..].Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)
                is [{ } word, ..]
            && words.Contains(word.ToLowerInvariant());
    }

    public static string? RollLimitOwner(string? content)
    {
        // A Roll Answered With The Limit Instead Of A Card
        return RollLimit().Match(Normalize(content)) is { Success: true } limit
            ? limit.Groups["owner"].Value.Trim().TrimStart('@')
            : null;
    }

    public static ulong? NoClaimUser(string? content)
    {
        // A Reaction From Someone Without A Claim Left
        return
            NoClaim().Match(Normalize(content)) is { Success: true } reply
            && ulong.TryParse(
                reply.Groups["user"].Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var user
            )
            ? user
            : null;
    }

    public static IReadOnlyList<(string Player, int Amount)> KakeraGains(string? content)
    {
        return
        [
            .. KakeraGain()
                .Matches(Normalize(content))
                .Select(match =>
                    (match.Groups["player"].Value, NumberOf(match.Groups["amount"].Value) ?? 0)
                ),
        ];
    }

    private static int? NumberOf(string text)
    {
        return int.TryParse(
            text.Replace(",", "").Replace(".", ""),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var number
        )
            ? number
            : null;
    }

    [GeneratedRegex(@"<a?:(?<name>\w+):\d+>")]
    private static partial Regex CustomEmoji();

    // The Value Starts A Line Or Follows A Dot
    [GeneratedRegex(@"(?:^|·)[ \t]*\+?(?<value>\d[\d,.]*)[ \t]*:kakera:", RegexOptions.Multiline)]
    private static partial Regex KakeraValue();

    // Paged Footers End In 98 / 106, Rolls Never Do
    [GeneratedRegex(@"\d+\s*/\s*\d+\s*$")]
    private static partial Regex Paging();

    [GeneratedRegex(@"belongs to (?<owner>[^\s~]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CardOwner();

    [GeneratedRegex(@"^(?<owner>[^,\n]{1,64}), the roulette is limited", RegexOptions.IgnoreCase)]
    private static partial Regex RollLimit();

    [GeneratedRegex(
        @"^<@!?(?<user>\d+)>, for this server, you can claim once per interval",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex NoClaim();

    [GeneratedRegex(@"(?<player>[\w.]+)\s*\+(?<amount>\d[\d,.]*)\s*\(\$k\)")]
    private static partial Regex KakeraGain();

    [GeneratedRegex(@"^\+(?<amount>\d[\d,.]*)\s*:kakera:\s*added to your kakera collection")]
    private static partial Regex DailyKakeraGain();

    [GeneratedRegex(
        @"(?<player>[\w.]+) are now divorced\..*?\(\+(?<amount>\d[\d,.]*)\s*:kakera:\)"
    )]
    private static partial Regex DivorceGain();

    private static bool SelfTestPasses()
    {
        // Real Mudae Replies From A.T.F.P.A.
        var free = ParseCard(
            new MessageEmbed(
                "Yukari Takeba",
                "Persona 3\nClaims: #643\nLikes: #1,199\n**168**<:kakera:469835869059153940>\nReact with any emoji to claim!",
                "Yukari Takeba / Persona 3 - 168 ka",
                HasImage: true
            )
        );
        var owned = ParseCard(
            new MessageEmbed(
                "Orihime Inoue",
                "BLEACH\nClaims: #123\nLikes: #201\n**461**<:kakera:469835869059153940>",
                "Belongs to onizukaaa99",
                HasImage: true
            )
        );
        var warned = ParseCard(
            new MessageEmbed(
                "Yukari Takeba",
                "Persona 3\n**1,168**<:kakera:469835869059153940>",
                "⚠️ 2 ROLLS LEFT ⚠️  · Yukari Takeba / Persona 3 - 1,168 ka",
                HasImage: true
            )
        );
        var paged = ParseCard(
            new MessageEmbed(
                "Yukari Takeba",
                "Persona 3\n**168**<:kakera:469835869059153940>",
                "Belongs to skinhair ~~ 98 / 106",
                HasImage: true
            )
        );
        var onePage = ParseCard(
            new MessageEmbed("Rem", "Re:Zero\n**900**:kakera:", "1 / 1", HasImage: true)
        );

        // Another Server's Layout, A Harem Line And Broken Embeds
        var dotted = ParseCard(
            new MessageEmbed(
                "Mai Sakurajima",
                "Seishun Buta Yarou <:female:452463537508450304>\nAnimanga roulette · **1,494**<:kakera:469835869059153940>",
                null,
                HasImage: true
            )
        );
        var harem = ParseCard(
            new MessageEmbed(
                "038tu's harem",
                "Megumin 1,042:kakera:\nGuts 607:kakera:",
                null,
                HasImage: true
            )
        );
        var gains = KakeraGains(
            "<:kakeraL:1>breaks down into <:kakeraY:2> + <:kakeraB:3> => **onizukaaa99 +1,628** ($k)\n"
                + "<:kakeraB:3>(Free) **onizukaaa99 +207** ($k)"
        );
        return free is ("Yukari Takeba", 168, null)
            && owned is ("Orihime Inoue", 461, "onizukaaa99")
            && warned is ("Yukari Takeba", 1168, null)
            && paged is null
            && onePage is null
            && dotted is ("Mai Sakurajima", 1494, null)
            && harem is null
            && ParseCard(new MessageEmbed("Someone", "No value here", null, HasImage: true)) is null
            && ParseCard(new MessageEmbed("Rem", "**900**:kakera:", null, HasImage: false)) is null
            && ParseCard(new MessageEmbed("  ", "**900**:kakera:", null, HasImage: true)) is null
            && ParseCard(null) is null
            && OwnerOf("Belongs to shikayo.") == "shikayo."
            && WasClaimable(
                "",
                new MessageEmbed(
                    "Ellie",
                    "Last of Us\n**260**:kakera:\nReact with any emoji to claim!",
                    "Belongs to vendiqueen",
                    HasImage: true
                )
            )
            && WasClaimable(
                "Wished by @Vendi, @zinjo",
                new MessageEmbed(
                    "Nezuko Kamado",
                    "Kimetsu no Yaiba\n**897**:kakera:",
                    "Belongs to skinhair",
                    HasImage: true
                )
            )
            && !WasClaimable(
                "",
                new MessageEmbed(
                    "Sheele",
                    "Akame ga Kill!\n**181**:kakera:",
                    "Belongs to vinsmokefigo",
                    HasImage: true
                )
            )
            && OwnerOf("Yukari Takeba / Persona 3 - 168 ka") is null
            && gains is [("onizukaaa99", 1628), ("onizukaaa99", 207)]
            && KakeraGains("<:kakeraG:4>**038tu +354** ($k)") is [("038tu", 354)]
            && KakeraGains("**038tu +1.628** ($k)") is [("038tu", 1628)]
            && ParseCard(
                new MessageEmbed("Rem", "Re:Zero\n**1.042**:kakera:", null, HasImage: true)
            )
                is ("Rem", 1042, null)
            && KakeraGains("<:kakeraP:5>(Free)**038tu +135** ($k)") is [("038tu", 135)]
            && KakeraGains("**+221**<:kakera:5>added to your kakera collection! (**1,096** total).")
                is []
            && KakeraGains("038tu, You can't react to kakera for 2h 01 min. ($ku)") is []
            && RollLimitOwner("**yeldosh**, the roulette is limited to 16 uses per hour.")
                == "yeldosh"
            && RollLimitOwner("yeldosh, you can claim right now!") is null
            && NoClaimUser(
                "<@424242>, For this server, you can claim once per interval of 3h. The next interval begins in **34** min."
            ) == 424242
            && NoClaimUser("**vinsmokefigo**, you can't claim for another **35** min.") is null
            && NoClaimUser("yeldosh, you can claim right now!") is null
            && IsRollCommand("$wa")
            && IsRollCommand("$MK extra")
            && IsRollCommand("  $wa\nplease")
            && !IsRollCommand("$tu")
            && !IsRollCommand("$wax")
            && !IsRollCommand("$")
            && !IsRollCommand("$ wa")
            && !IsRollCommand("wa")
            && !IsRollCommand(null)
            && IsDailyKakeraCommand("$dk")
            && IsDailyKakeraCommand("$DailyKakera")
            && !IsDailyKakeraCommand("$dku")
            && !IsDailyKakeraCommand("$wa")
            && !IsRollCommand("$dk")
            && DailyKakera(
                "**+193**<:kakera:469835869059153940>added to your kakera collection! (**11,504** total)."
            ) == 193
            && DailyKakera(
                "**+1,210**<:kakera:469835869059153940>added to your kakera collection! (**9,298** total). **1** $dk left."
            ) == 1210
            && DailyKakera("**038tu**, next $dk in 7h 27 min.") is null
            && Divorce(
                "💔 **Makoto Niijima** and **optiefennou** are now divorced. 💔 (+**382**<:kakera:469835869059153940>)"
            )
                is ("optiefennou", 382)
            && Divorce(
                "💔 **Beta**, **Mai**, **Neji Hyuuga**, **Schwi Dola** and **vinsmokefigo** are now divorced. 💔 (+**831**<:kakera:469835869059153940>)"
            )
                is ("vinsmokefigo", 831)
            && Divorce(
                "💔 **Invisible Woman (Susan Storm)** and **shikayo.** are now divorced. 💔 (+**106**<:kakera:469835869059153940>)"
            )
                is ("shikayo.", 106)
            && Divorce("**Makoto Niijima**: Do you confirm the divorce? (y/n/yes/no)") is null
            && KakeraGains(
                "💔 **Makoto Niijima** and **optiefennou** are now divorced. 💔 (+**382**<:kakera:469835869059153940>)"
            )
                is [];
    }
}
