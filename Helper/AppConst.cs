namespace All_in_One_Messenger.Helper;

public static class AppConst
{
    // ── Theme ────────────────────────────────────────────────────────────────
    public const string ThemeKey = "AppTheme";
    public const string ThemeDark = "Dark";
    public const string ThemeLight = "Light";
    public const string ThemeSystem = "System";

    // ── Startup ──────────────────────────────────────────────────────────────
    public const string LastTabKey = "LastTab";

    // ── Notifications ────────────────────────────────────────────────────────
    public const string NotificationNoticeKey = "NotificationNoticeShown";

    // ── App IDs ──────────────────────────────────────────────────────────────
    public const string AppIdZalo = "Zalo";
    public const string AppIdTeams = "Teams";
    public const string AppIdMessenger = "Messenger";
    public const string AppIdClaude = "Claude";

    // ── Tab tags (must match NavigationViewItem.Tag in XAML) ─────────────────
    public const string TabZalo = "ZaloPage";
    public const string TabTeams = "TeamsPage";
    public const string TabMessenger = "MessengerPage";
    public const string TabClaude = "ClaudePage";
    public const string TabSettings = "SettingPage";

    // ── Assets ───────────────────────────────────────────────────────────────
    public const string AssetMessengerLight = "ms-appx:///Assets/messenger_light.png";
    public const string AssetMessengerDark = "ms-appx:///Assets/messenger_dark.png";
    public const string AssetZaloLight = "ms-appx:///Assets/zalo_light.png";
    public const string AssetZaloDark = "ms-appx:///Assets/zalo_dark.png";
    public const string AssetTeamsLight = "ms-appx:///Assets/teams_light.png";
    public const string AssetTeamsDark = "ms-appx:///Assets/teams_dark.png";
    public const string ClaudeHost = "ai-chat.example"; // only exists inside the app
    public const string ClaudeUrl = $"https://{ClaudeHost}/index.html";
    public const string DefaultClaudeIcon = "builtin:claude"; // see ServerIcon
}
