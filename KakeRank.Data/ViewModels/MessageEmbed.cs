namespace KakeRank.Data.ViewModels;

public sealed record MessageEmbed(
    string? AuthorName,
    string? Description,
    string? FooterText,
    bool HasImage
);
