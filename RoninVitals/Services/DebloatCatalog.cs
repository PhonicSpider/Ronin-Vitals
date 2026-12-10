using RoninVitals.Models;

namespace RoninVitals.Services;

/// <summary>
/// Everything the debloat screen offers. Compiled into the app on purpose: the app runs as administrator,
/// so a list file anyone could edit would let them choose what it changes.
/// Add only things that can be turned back on or reinstalled.
/// </summary>
public static class DebloatCatalog
{
    private const string CurrentVersion = @"Software\Microsoft\Windows\CurrentVersion";
    private const string MachineCurrentVersion = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
    private const string Policies = @"SOFTWARE\Policies\Microsoft";
    private const string ContentDelivery = CurrentVersion + @"\ContentDeliveryManager";
    private const string ExplorerAdvanced = CurrentVersion + @"\Explorer\Advanced";
    private const int Windows11Version24H2 = 26100;

    public static IReadOnlyList<DebloatItem> Items { get; } =
    [
        // Apps and games
        App("app.xbox", "Xbox app", "Microsoft's store and launcher for PC games and Game Pass.",
            "Game Pass games can't be installed or started from it until you add it back.", "Microsoft.GamingApp")
            with { NeedsCare = true, StoreSearchTerm = "Xbox" },
        App("app.solitaire", "Solitaire & Casual Games", "The card game collection that comes with Windows. It shows ads and sells a paid version.",
            "Solitaire, and any progress not saved to a Microsoft account.", "Microsoft.MicrosoftSolitaireCollection"),
        App("app.king-games", "Candy Crush and other King games", "Phone-style games Windows adds on its own, with in-game purchases.",
            "The games, and any progress not saved online.", "king.com.*")
            with { StoreSearchTerm = "Candy Crush" },
        App("app.clipchamp", "Clipchamp", "Microsoft's video editor.",
            "The editor. Your video files stay.", "Clipchamp.Clipchamp"),
        App("app.news", "Microsoft News", "A news feed app.",
            "The app. News websites still work.", "Microsoft.BingNews"),
        App("app.weather", "Weather", "Microsoft's weather app.",
            "The app. Weather websites still work.", "Microsoft.BingWeather")
            with { StoreSearchTerm = "MSN Weather" },
        App("app.teams", "Microsoft Teams", "Microsoft's chat and video call app.",
            "Calls and meetings that use it. Keep it if work or school needs it.", "MicrosoftTeams", "MSTeams")
            with { NeedsCare = true },
        App("app.office-hub", "Microsoft 365 hub", "A front page that promotes Microsoft 365. It is not Word or Excel.",
            "The hub only. Installed Office programs stay.", "Microsoft.MicrosoftOfficeHub")
            with { StoreSearchTerm = "Microsoft 365 Copilot" },
        App("app.feedback-hub", "Feedback Hub", "Where Windows collects problem reports and suggestions to send to Microsoft.",
            "Sending feedback to Microsoft from this PC.", "Microsoft.WindowsFeedbackHub"),
        App("app.power-automate", "Power Automate", "A tool for automating repeated tasks, mostly used by businesses.",
            "Any automations you built with it stop running.", "Microsoft.PowerAutomateDesktop"),
        App("app.linkedin", "LinkedIn", "An app version of the LinkedIn website.",
            "The app. The website still works.", "7EE7776C.LinkedInforWindows"),
        App("app.bing-search", "Bing Search app", "Adds Bing web answers to Windows search.",
            "Bing answers in search. Finding your files and apps still works.", "Microsoft.BingSearch")
            with { StoreSearchTerm = "Web Search from Microsoft Bing" },

        // AI
        App("ai.copilot", "Copilot", "Microsoft's AI chat assistant.",
            "The Copilot app. The website still works.", "Microsoft.Copilot")
            with { Group = DebloatGroup.ArtificialIntelligence },
        Setting("ai.recall", DebloatGroup.ArtificialIntelligence, "Recall",
            "Saves regular pictures of your screen so you can search what you did. Only some newer PCs have it.",
            "Searching back through your past screen activity.",
            Machine(Policies + @"\Windows\WindowsAI", "DisableAIDataAnalysis", off: 1))
            with { OnLabel = "Allowed", OffLabel = "Blocked", MinimumBuild = Windows11Version24H2 },
        Setting("ai.click-to-do", DebloatGroup.ArtificialIntelligence, "Click to Do",
            "AI shortcuts that act on whatever is on your screen. Only some newer PCs have it.",
            "Those shortcuts.",
            Machine(Policies + @"\Windows\WindowsAI", "DisableClickToDo", off: 1))
            with { OnLabel = "Allowed", OffLabel = "Blocked", MinimumBuild = Windows11Version24H2 },

        // Privacy and data
        Setting("privacy.advertising-id", DebloatGroup.Privacy, "Advertising ID",
            "A number apps use to show you ads based on what you do.",
            "Nothing. You still see ads, only less targeted ones.",
            User(CurrentVersion + @"\AdvertisingInfo", "Enabled", off: 0, windowsDefault: 1)),
        Setting("privacy.tailored-experiences", DebloatGroup.Privacy, "Tailored experiences",
            "Lets Microsoft use data about your PC to choose tips and ads for you.",
            "Personalised tips.",
            User(CurrentVersion + @"\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", off: 0, windowsDefault: 1)),
        Setting("privacy.diagnostic-data", DebloatGroup.Privacy, "Optional diagnostic data",
            "Extra detail about how you use the PC, sent to Microsoft. The required basics are still sent.",
            "Nothing most people notice. Windows Insider preview builds need it.",
            Machine(Policies + @"\Windows\DataCollection", "AllowTelemetry", off: 1) with
            {
                AlsoOffValues = [0],
                UserChoiceKeyPath = MachineCurrentVersion + @"\Policies\DataCollection",
            })
            with { OnLabel = "Sending", OffLabel = "Required only" },
        Setting("privacy.activity-history", DebloatGroup.Privacy, "Activity history",
            "A record of the apps and files you open, which can be sent to Microsoft.",
            "Picking up recent activity on another device.",
            Machine(Policies + @"\Windows\System", "PublishUserActivities", off: 0),
            Machine(Policies + @"\Windows\System", "UploadUserActivities", off: 0)),
        Setting("privacy.feedback-prompts", DebloatGroup.Privacy, "Feedback requests",
            "Windows pop-ups asking what you think of it.",
            "Nothing.",
            User(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", off: 0)),
        Setting("privacy.typing", DebloatGroup.Privacy, "Typing and handwriting data",
            "Builds a personal dictionary from what you type and write.",
            "Suggestions based on your own words get weaker.",
            User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", off: 1, windowsDefault: 0),
            User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", off: 1, windowsDefault: 0),
            User(@"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", off: 0)),
        Setting("privacy.online-speech", DebloatGroup.Privacy, "Online speech recognition",
            "Sends your voice to Microsoft to turn it into text.",
            "Voice typing (Windows key + H) stops working.",
            User(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", off: 0, windowsDefault: 1)
                with { MissingMeansOff = true })
            with { NeedsCare = true },
        Setting("privacy.web-search", DebloatGroup.Privacy, "Web results in Start search",
            "Sends what you type in the Start menu to Bing to show web results.",
            "Web results in Start. Your files and apps still show up.",
            User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", off: 1),
            User(CurrentVersion + @"\Search", "BingSearchEnabled", off: 0)),

        // Ads and suggestions
        Setting("ads.promoted-apps", DebloatGroup.AdsAndSuggestions, "Apps Windows installs by itself",
            "Lets Windows add promoted apps and games without asking.",
            "Nothing.",
            Suggestion(ContentDelivery, "SilentInstalledAppsEnabled"))
            with { OnLabel = "Allowed", OffLabel = "Blocked" },
        Setting("ads.start-menu", DebloatGroup.AdsAndSuggestions, "Suggestions in the Start menu",
            "Promoted apps and recommendations in Start.",
            "The recommendations.",
            Suggestion(ContentDelivery, "SystemPaneSuggestionsEnabled"),
            Suggestion(ContentDelivery, "SubscribedContent-338388Enabled"),
            Suggestion(ExplorerAdvanced, "Start_IrisRecommendations")),
        Setting("ads.settings-app", DebloatGroup.AdsAndSuggestions, "Suggestions in Settings",
            "Promotions shown inside the Settings app.",
            "Nothing.",
            Suggestion(ContentDelivery, "SubscribedContent-338393Enabled"),
            Suggestion(ContentDelivery, "SubscribedContent-353694Enabled"),
            Suggestion(ContentDelivery, "SubscribedContent-353696Enabled")),
        Setting("ads.tips", DebloatGroup.AdsAndSuggestions, "Windows tips and suggestions",
            "Pop-up tips while you use the PC.",
            "The tips.",
            Suggestion(ContentDelivery, "SubscribedContent-338389Enabled"),
            Suggestion(ContentDelivery, "SoftLandingEnabled")),
        Setting("ads.lock-screen", DebloatGroup.AdsAndSuggestions, "Tips and ads on the lock screen",
            "Facts and promotions written over the lock screen picture.",
            "Those captions. The picture stays.",
            Suggestion(ContentDelivery, "RotatingLockScreenOverlayEnabled"),
            Suggestion(ContentDelivery, "SubscribedContent-338387Enabled")),
        Setting("ads.setup-reminders", DebloatGroup.AdsAndSuggestions, "\"Finish setting up\" screens",
            "Full-screen reminders to use Microsoft services, often after updates.",
            "The reminders.",
            Suggestion(CurrentVersion + @"\UserProfileEngagement", "ScoobeSystemSettingEnabled")),
        Setting("ads.file-explorer", DebloatGroup.AdsAndSuggestions, "Ads in File Explorer",
            "Offers, mostly for OneDrive, shown inside your folders.",
            "Those messages. OneDrive still syncs.",
            Suggestion(ExplorerAdvanced, "ShowSyncProviderNotifications")),

        // Location
        Setting("location.services", DebloatGroup.LocationAndSensors, "Location services",
            "Lets Windows and apps work out where you are.",
            "Maps, weather and Find my device can't tell where you are.",
            new RegistrySetting(RegistryRoot.LocalMachine, MachineCurrentVersion + @"\CapabilityAccessManager\ConsentStore\location",
                "Value", "Deny", "Allow"))
            with { NeedsCare = true },

        // Speed and background
        Setting("speed.widgets", DebloatGroup.SpeedAndBackground, "Widgets and news on the taskbar",
            "The news and weather panel, which keeps running in the background.",
            "The Widgets button and panel.",
            Machine(Policies + @"\Dsh", "AllowNewsAndInterests", off: 0),
            Machine(Policies + @"\Windows\Windows Feeds", "EnableFeeds", off: 0)),
        Setting("speed.edge-background", DebloatGroup.SpeedAndBackground, "Edge running in the background",
            "Keeps parts of Microsoft Edge loaded when you haven't opened it.",
            "Edge may take a moment longer to open.",
            Machine(Policies + @"\Edge", "StartupBoostEnabled", off: 0),
            Machine(Policies + @"\Edge", "BackgroundModeEnabled", off: 0)),
        Setting("speed.game-recording", DebloatGroup.SpeedAndBackground, "Background game recording",
            "Lets Game Bar record your games, which can cost performance.",
            "Recording clips with Game Bar.",
            User(@"System\GameConfigStore", "GameDVR_Enabled", off: 0, windowsDefault: 1),
            User(CurrentVersion + @"\GameDVR", "AppCaptureEnabled", off: 0, windowsDefault: 1)),
        Setting("speed.update-sharing", DebloatGroup.SpeedAndBackground, "Sharing updates with other PCs",
            "Uses your connection to pass Windows updates to other computers.",
            "Nothing for a single PC. Updates still come from Microsoft.",
            Machine(Policies + @"\Windows\DeliveryOptimization", "DODownloadMode", off: 0)),
    ];

    private static DebloatItem App(string id, string name, string description, string whatYouLose, params string[] packageNames) => new()
    {
        Id = id, Group = DebloatGroup.AppsAndGames, Name = name,
        Description = description, WhatYouLose = whatYouLose, PackageNames = packageNames,
    };

    private static DebloatItem Setting(string id, DebloatGroup group, string name, string description, string whatYouLose,
        params RegistrySetting[] settings) => new()
    {
        Id = id, Group = group, Name = name,
        Description = description, WhatYouLose = whatYouLose, Settings = settings,
    };

    private static RegistrySetting User(string keyPath, string valueName, int off, int? windowsDefault = null) =>
        new(RegistryRoot.CurrentUser, keyPath, valueName, off, windowsDefault);

    /// <summary>A machine-wide policy value, which Windows normally doesn't have at all.</summary>
    private static RegistrySetting Machine(string keyPath, string valueName, int off) =>
        new(RegistryRoot.LocalMachine, keyPath, valueName, off, WindowsDefault: null);

    /// <summary>One of the many per-person "show me suggestions" switches: 1 is on, 0 is off.</summary>
    private static RegistrySetting Suggestion(string keyPath, string valueName) => User(keyPath, valueName, off: 0, windowsDefault: 1);
}
