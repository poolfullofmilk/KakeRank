using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace KakeRank.Data.Helpers;

public static class Formatter
{
    // Everyone Reads The Same Numbers, Like Mudae
    public static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    // Long Names Are Cut, So Every Embed Fits Discord's Limits
    private const int ShownNameLength = 80;

    static Formatter()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static string FormatKakera(long amount)
    {
        return FormatValue(amount.ToString("N0", Culture) + "ka");
    }

    public static string FormatSeconds(double milliseconds)
    {
        return FormatValue((milliseconds / 1000).ToString("0.00", Culture) + "s");
    }

    public static string FormatNumber(int number)
    {
        return number.ToString("N0", Culture);
    }

    public static string FormatCount(int count, string thing)
    {
        return FormatValue($"{FormatNumber(count)} {thing}" + (count == 1 ? "" : "s"));
    }

    public static string FormatValue(string value)
    {
        // Every Shown Value Sits On Discord's Darker Code Background
        return $"`{value}`";
    }

    public static string FormatPlayer(string player)
    {
        return $"**{FormatName(player)}**";
    }

    public static string FormatAgo(DateTimeOffset moment)
    {
        // Discord Draws It In Each Viewer's Own Time
        return $"<t:{moment.ToUnixTimeSeconds()}:R>";
    }

    public static string FormatName(string name)
    {
        // A Name Shows As Written, Never As Markdown
        var shown = name.Length <= ShownNameLength ? name : name[..(ShownNameLength - 1)] + "…";
        var escaped = new StringBuilder(shown.Length);
        foreach (var character in shown)
        {
            if (character is '\\' or '*' or '_' or '~' or '`' or '|')
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }

    public static string FormatLink(string name, string url)
    {
        // Brackets Would End The Link Text Early
        return $"[{FormatName(name).Replace("[", "\\[").Replace("]", "\\]")}]({url})";
    }

    private static bool SelfTestPasses()
    {
        return FormatKakera(1628) == "`1,628ka`"
            && FormatKakera(0) == "`0ka`"
            && FormatKakera(3_000_000_000) == "`3,000,000,000ka`"
            && FormatSeconds(1320) == "`1.32s`"
            && FormatSeconds(6100) == "`6.10s`"
            && FormatCount(1, "Claim") == "`1 Claim`"
            && FormatCount(0, "Steal") == "`0 Steals`"
            && FormatCount(12, "Roll") == "`12 Rolls`"
            && FormatCount(2010, "Roll") == "`2,010 Rolls`"
            && FormatPlayer("cute_beagle") == "**cute\\_beagle**"
            && FormatNumber(1964) == "1,964"
            && FormatAgo(DateTimeOffset.FromUnixTimeSeconds(1795629998)) == "<t:1795629998:R>"
            && FormatName("shikayo.") == "shikayo."
            && FormatName("cute_beagle_91130") == "cute\\_beagle\\_91130"
            && FormatName("*Re_Zero* `x` a|b \\") == "\\*Re\\_Zero\\* \\`x\\` a\\|b \\\\"
            && FormatName(new string('a', 200)).Length == ShownNameLength
            && FormatName(new string('a', 200)).EndsWith('…')
            && FormatLink("Rem", "https://x/1") == "[Rem](https://x/1)"
            && FormatLink("A [B]_c", "u") == "[A \\[B\\]\\_c](u)";
    }
}
