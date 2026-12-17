namespace ClassFundTracker.ViewModels;

// Public identity used in every page <head> (Views/Shared/_SiteHead.cshtml): tab titles, favicons and the
// Open Graph / Twitter tags that Messenger, Facebook, Discord etc. read when a link is shared.
public static class SiteBranding
{
    public const string Name = "Fund-o";

    // Share previews need absolute URLs, and crawlers must always get the live site, never localhost or a LAN
    // address, so this is fixed rather than built from the request.
    public const string ProductionUrl = "https://fund-o-bthdhhduewajcrcc.japaneast-01.azurewebsites.net/";

    public const string SocialTitle = "Fund-o | Class Fund Management System";

    public const string Description =
        "Fund-o is a class fund management system: collect contributions, review payments with proof, " +
        "and keep every peso traced in a clear financial ledger.";

    // wwwroot/images/social/fund-o-social-banner.png, 1200x630 (1.91:1).
    public const string SocialImageUrl = ProductionUrl + "images/social/fund-o-social-banner.png";
    public const int SocialImageWidth = 1200;
    public const int SocialImageHeight = 630;
    public const string SocialImageAlt = "Fund-o Class Fund Management System";

    // Tab title convention: "Page | Fund-o", or just "Fund-o" when a page sets no title.
    public static string PageTitle(string? title) =>
        string.IsNullOrWhiteSpace(title) ? Name : $"{title} | {Name}";
}
