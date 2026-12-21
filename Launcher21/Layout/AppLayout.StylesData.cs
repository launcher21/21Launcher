using Android.Graphics;
using static Launcher21.AppLayout;

namespace Launcher21;

public static class StyleData
{
    // Constants
    private const float BrightnessLightModeHigh = 0.5f;
    private const float BrightnessLightModeLow = 0.25f;
    private const float BrightnessDarkModeHigh = -0.25f;
    private const float BrightnessDarkModeLow = -0.5f;
    private const float BrightnessDefault = 0.3f;
    private const float BrightnessAdjustmentNegative = -0.2f;
    private const float BrightnessAdjustmentPositive = 0.1f;
    private const float BrightnessThreshold = 0.075f;
    private const float BrightnessCheckThreshold = 0.5f;
    private const string DefaultColorHex = "#FBFAF5";
    private const string DefaultOrangeHex = "#F28800";
    private const string HexPrefix = "#";
    private const string HexFormat = "X2";
    
    // OPTIMIZATION: Cache for Typeface to avoid repeated resource loading
    private static readonly Dictionary<string, Typeface> _typefaceCache = new();
    private static readonly object _cacheLock = new();
    
    // Static readonly dictionaries for Android compatibility (instead of Lazy<T>)
    private static readonly IReadOnlyDictionary<string, string> AccentColors = new Dictionary<string, string>
    {
        ["lime"] = "#40e93e",
        ["green"] = "#60A917",
        ["emerald"] = "#008A00",
        ["teal"] = "#00ABA9",
        ["lagoon"] = "#2aa198",
        ["aqua"] = "#00ffff",
        ["icy"] = "#82D0F6",
        ["cyan"] = "#1BA1E2",
        ["ocean"] = "#268bd2",
        ["cobalt"] = "#0050EF",
        ["lavender"] = "#6c71c4",
        ["indigo"] = "#6A00FF",
        ["violet"] = "#AA00FF",
        ["pink"] = "#F472D0",
        ["fuchsia"] = "#d33682",
        ["magenta"] = "#D80073",
        ["crimson"] = "#A20025",
        ["red"] = "#E51400",
        ["bloodstone"] = "#dc322f",
        ["rustflare"] = "#cb4b16",
        ["orange"] = "#FA6800",
        ["sunflare"] = "#F28800",
        ["amber"] = "#F0A30A",
        ["yellow"] = "#E3C800",
        ["sunroot"] = "#b58900",
        ["brown"] = "#825A2C",
        ["olive"] = "#6D8764",
        ["chartreuse"] = "#859900",
        ["steel"] = "#647687",
        ["mauve"] = "#76608A",
        ["taupe"] = "#87794E",
        ["white"] = "#ffffff",
        ["gray"] = "#494949",
        ["black"] = "#000000"
    };

    private static readonly IReadOnlyDictionary<string, bool> AccentTextIsBlack = new Dictionary<string, bool>
    {
        ["lime"] = true,
        ["green"] = true,
        ["aqua"] = true,
        ["icy"] = true,
        ["orange"] = true,
        ["sunflare"] = true,
        ["amber"] = true,
        ["yellow"] = true,
        ["chartreuse"] = true,
        ["white"] = true
    };

    private static readonly IReadOnlyDictionary<int, string> BackgroundColorNames = new Dictionary<int, string>
    {
        [1] = "white", [2] = "seasalt", [3] = "concrete", [4] = "whitegray", [5] = "lightwhite",
        [6] = "flashwhite", [7] = "platinum", [8] = "frenchlightgray", [9] = "frenchgray", [10] = "aircraftgray",
        [11] = "frostedsage", [12] = "morningfog", [13] = "floralwhite", [14] = "desertbloom", [15] = "sunbleachedsand",
        [16] = "cararra", [17] = "lightbeige", [18] = "pumice", [19] = "silver", [20] = "lightgray",
        [21] = "timberwolfgray", [22] = "platinumgreen", [23] = "mintcream", [24] = "alabaster", [25] = "beige",
        [26] = "timberwolf", [27] = "ashgray", [28] = "lightgullgray", [29] = "sky", [30] = "lightbrown",
        [31] = "jetstream", [32] = "lightgreen", [33] = "honeydew", [34] = "nyanza", [35] = "celadonlight",
        [36] = "celadon", [37] = "celadongreen", [38] = "pastelgreen", [39] = "fountainblue", [40] = "aquamarine",
        [41] = "viking", [42] = "shakespeare", [43] = "water", [44] = "anakiwa", [45] = "electricblue",
        [46] = "pacificsky", [47] = "lightskyblue", [48] = "nonphotoblue", [49] = "lightcyan", [50] = "perano",
        [51] = "powderblue", [52] = "regentstblue", [53] = "jordyblue", [54] = "lavenderblush", [55] = "champagnepink",
        [56] = "pink", [57] = "cherryblossompink", [58] = "petiteorchid", [59] = "lavender", [60] = "pinklavender",
        [61] = "mauve", [62] = "mountbattenpink", [63] = "desertsand", [64] = "sierratan", [65] = "tan",
        [66] = "cream", [67] = "atomictangerine", [68] = "peach", [69] = "sunset", [70] = "peachyellow",
        [71] = "vanilla", [72] = "lemonchiffon", [73] = "black", [74] = "realdarkgray", [75] = "blackgray",
        [76] = "instrumentblack", [77] = "eerieblack", [78] = "rusty", [79] = "onyx", [80] = "aircraftblack",
        [81] = "navyblack", [82] = "gray", [83] = "enginegray", [84] = "seagray", [85] = "outerspace",
        [86] = "shipgray", [87] = "slategray", [88] = "airdarkgray", [89] = "navylightblue", [90] = "cerulean",
        [91] = "blue", [92] = "bluesky", [93] = "morningsky", [94] = "bluegray", [95] = "middleblue",
        [96] = "cyanblue", [97] = "winsorblue", [98] = "berkeleyblue", [99] = "prussianblue", [100] = "azureblue",
        [101] = "marianblue", [102] = "brightblue", [103] = "dukeblue", [104] = "navyblue", [105] = "fibreblue",
        [106] = "obergine", [107] = "horizon", [108] = "federalblue", [109] = "midnightblue", [110] = "oxfordblue",
        [111] = "deepseablue", [112] = "darkblue", [113] = "realdarkblue", [114] = "aircraftinsigniablue", [115] = "seablue",
        [116] = "charcole", [117] = "aircraftseablue", [118] = "board", [119] = "insigniablue", [120] = "stratablue",
        [121] = "darkgreengray", [122] = "tealblue", [123] = "gunmetal", [124] = "darkgreen", [125] = "abyssalblue",
        [126] = "cyaneclipse", [127] = "darkturquoise", [128] = "darkslategray", [129] = "middleturquoise", [130] = "lightturquoise",
        [131] = "lightseagreen", [132] = "turquoise", [133] = "green", [134] = "brunswickgreen", [135] = "dartmouthgreen",
        [136] = "grassgreen", [137] = "shininggreen", [138] = "oxygengreen", [139] = "fieldgreen", [140] = "forestgreen",
        [141] = "darkolivedrab", [142] = "olive", [143] = "interiorgreen", [144] = "fogstone", [145] = "greengray",
        [146] = "mistyfjord", [147] = "hookersgreen", [148] = "cadetgray", [149] = "olivedrab", [150] = "shadebrown",
        [151] = "maroon", [152] = "fielddrab", [153] = "dullred", [154] = "insigniared", [155] = "aircraftred",
        [156] = "pantonered", [157] = "aviationorange", [158] = "orange", [159] = "aircraftyellow", [160] = "magenta",
        [161] = "purple", [162] = "eveningsky"
    };

    private static readonly IReadOnlyDictionary<int, string> BackgroundColorHex = new Dictionary<int, string>
    {
        [1] = "#fbfaf5", [2] = "#f8f9fa", [3] = "#f3f3f3", [4] = "#ecf0f3", [5] = "#f0f0f3",
        [6] = "#e9ecef", [7] = "#dee2e6", [8] = "#ced4da", [9] = "#adb5bd", [10] = "#a2a7ad",
        [11] = "#93a1a1", [12] = "#839496", [13] = "#fbfbf2", [14] = "#fdf6e3", [15] = "#eee8d5",
        [16] = "#ecede7", [17] = "#e5e6e4", [18] = "#bcbdbc", [19] = "#bbbbbb", [20] = "#b0aaad",
        [21] = "#cfd2cd", [22] = "#d8e2dc", [23] = "#f3f7f0", [24] = "#e0e2db", [25] = "#e0e2d4",
        [26] = "#d2d4c8", [27] = "#b8bdb5", [28] = "#acaca4", [29] = "#acac9a", [30] = "#9d928e",
        [31] = "#b0cece", [32] = "#b0c4b9", [33] = "#f1faee", [34] = "#d8f3dc", [35] = "#b7e4c7",
        [36] = "#95d5b2", [37] = "#b9fbc0", [38] = "#84ee95", [39] = "#53b9ac", [40] = "#98f5e1",
        [41] = "#5fcde0", [42] = "#5f9fb5", [43] = "#21c5ff", [44] = "#79e4fe", [45] = "#8eecf5",
        [46] = "#90e0ef", [47] = "#ade8f4", [48] = "#90dbf4", [49] = "#caf0f8", [50] = "#a3d4f2",
        [51] = "#99C1DE", [52] = "#94c4e1", [53] = "#a3c4f3", [54] = "#fff0f3", [55] = "#ffe5d9",
        [56] = "#ffccd5", [57] = "#ffb3c1", [58] = "#e18891", [59] = "#f1c0e8", [60] = "#ffceff",
        [61] = "#cfbaf0", [62] = "#9d8189", [63] = "#b19083", [64] = "#987563", [65] = "#a98652",
        [66] = "#f0c282", [67] = "#ffb18a", [68] = "#ffbd8e", [69] = "#ffd597", [70] = "#ffe19c",
        [71] = "#ffeda0", [72] = "#fcf3c4", [73] = "#0a0a0a", [74] = "#0b0b0d", [75] = "#191919",
        [76] = "#1c1d22", [77] = "#212529", [78] = "#222222", [79] = "#343a40", [80] = "#383839",
        [81] = "#343236", [82] = "#434343", [83] = "#47484a", [84] = "#4b4c50", [85] = "#495057",
        [86] = "#5b5e6a", [87] = "#6c757d", [88] = "#7e7e87", [89] = "#646e83", [90] = "#457b9d",
        [91] = "#3f91cb", [92] = "#048abd", [93] = "#136cab", [94] = "#185488", [95] = "#01579B",
        [96] = "#004e92", [97] = "#024a94", [98] = "#1d3557", [99] = "#00295d", [100] = "#09568d",
        [101] = "#023e8a", [102] = "#1e5aff", [103] = "#0d00a4", [104] = "#22007c", [105] = "#00095b",
        [106] = "#2b1e53", [107] = "#202a72", [108] = "#140152", [109] = "#000433", [110] = "#04052e",
        [111] = "#000428", [112] = "#00021b", [113] = "#02010a", [114] = "#363848", [115] = "#373a42",
        [116] = "#2F3E46", [117] = "#262f39", [118] = "#1e2c37", [119] = "#172035", [120] = "#122b3e",
        [121] = "#172a3a", [122] = "#002d30", [123] = "#092327", [124] = "#081c15", [125] = "#002b36",
        [126] = "#073642", [127] = "#004346", [128] = "#0b5351", [129] = "#006064", [130] = "#006d77",
        [131] = "#00a9a5", [132] = "#028090", [133] = "#008000", [134] = "#1b4332", [135] = "#2d6a4f",
        [136] = "#567d46", [137] = "#84c011", [138] = "#457725", [139] = "#575c45", [140] = "#46554f",
        [141] = "#4d4c30", [142] = "#375d45", [143] = "#6d6d51", [144] = "#586e75", [145] = "#607D8B",
        [146] = "#657b83", [147] = "#5f7470", [148] = "#889696", [149] = "#686b69", [150] = "#312113",
        [151] = "#421814", [152] = "#705a43", [153] = "#874840", [154] = "#901E1D", [155] = "#a0333a",
        [156] = "#E63946", [157] = "#ce3500", [158] = "#E65100", [159] = "#f8a300", [160] = "#A90076",
        [161] = "#4c1a57", [162] = "#290135"
    };

    private static readonly IReadOnlyDictionary<string, string> FontColors = new Dictionary<string, string>
    {
        ["black100"] = "#121212",
        ["black90"] = "#222222",
        ["black80"] = "#323232",
        ["black70"] = "#424242",
        ["black60"] = "#525252",
        ["black50"] = "#626262",
        ["black40"] = "#727272",
        ["black30"] = "#828282",
        ["white100"] = "#f7f7f7",
        ["white90"] = "#f2f2f2",
        ["white80"] = "#ededed",
        ["white70"] = "#e8e8e8",
        ["white60"] = "#e3e3e3",
        ["white50"] = "#dedede",
        ["white40"] = "#d9d9d9",
        ["white30"] = "#d4d4d4"
    };

    private static readonly IReadOnlyDictionary<string, int> FontResources = new Dictionary<string, int>
    {
        ["robotoregular"] = Resource.Font.family_robotoregular,
        ["robotolight"] = Resource.Font.family_robotolight,
        ["robotothin"] = Resource.Font.family_robotothin,
        ["akayakanadaka"] = Resource.Font.family_akayakanadaka,
        ["aldrich"] = Resource.Font.family_aldrich,
        ["andika"] = Resource.Font.family_andika,
        ["anuphan"] = Resource.Font.family_anuphan,
        ["bonbon"] = Resource.Font.family_bonbon,
        ["brawler"] = Resource.Font.family_brawler,
        ["carme"] = Resource.Font.family_carme,
        ["caveat"] = Resource.Font.family_caveat,
        ["cutivemono"] = Resource.Font.family_cutivemono,
        ["dekko"] = Resource.Font.family_dekko,
        ["didactgothic"] = Resource.Font.family_didactgothic,
        ["frankruhllibre"] = Resource.Font.family_frankruhllibre,
        ["griffy"] = Resource.Font.family_griffy,
        ["gruppo"] = Resource.Font.family_gruppo,
        ["inconsolata"] = Resource.Font.family_inconsolata,
        ["indieflower"] = Resource.Font.family_indieflower,
        ["kumbhsans"] = Resource.Font.family_kumbhsans,
        ["lexendexa"] = Resource.Font.family_lexendexa,
        ["lora"] = Resource.Font.family_lora,
        ["merriweather"] = Resource.Font.family_merriweather,
        ["montserrat"] = Resource.Font.family_montserrat,
        ["montserratalternates"] = Resource.Font.family_montserratalternates,
        ["nanumgothic"] = Resource.Font.family_nanumgothic,
        ["nanumpenscript"] = Resource.Font.family_nanumpenscript,
        ["pavanam"] = Resource.Font.family_pavanam,
        ["playfairdisplay"] = Resource.Font.family_playfairdisplay,
        ["poiretone"] = Resource.Font.family_poiretone,
        ["quicksand"] = Resource.Font.family_quicksand,
        ["rugeboogie"] = Resource.Font.family_rugeboogie,
        ["snippet"] = Resource.Font.family_snippet,
        ["sofiasanscondensed"] = Resource.Font.family_sofiasanscondensed,
        ["specialelite"] = Resource.Font.family_specialelite,
        ["worksans"] = Resource.Font.family_worksans
    };

    private static readonly IReadOnlyDictionary<string, int> FontStyleResources = new Dictionary<string, int>
    {
        ["robotoregular"] = Resource.Style.FontRobotoRegular,
        ["robotolight"] = Resource.Style.FontRobotoLight,
        ["robotothin"] = Resource.Style.FontRobotoThin,
        ["akayakanadaka"] = Resource.Style.FontAkayaKanadaka,
        ["aldrich"] = Resource.Style.FontAldrich,
        ["andika"] = Resource.Style.FontAndika,
        ["anuphan"] = Resource.Style.FontAnuphan,
        ["bonbon"] = Resource.Style.FontBonbon,
        ["brawler"] = Resource.Style.FontBrawler,
        ["carme"] = Resource.Style.FontCarme,
        ["caveat"] = Resource.Style.FontCaveat,
        ["cutivemono"] = Resource.Style.FontCutiveMono,
        ["dekko"] = Resource.Style.FontDekko,
        ["didactgothic"] = Resource.Style.FontDidactGothic,
        ["frankruhllibre"] = Resource.Style.FontFrankRuhlLibre,
        ["griffy"] = Resource.Style.FontGriffy,
        ["gruppo"] = Resource.Style.FontGruppo,
        ["inconsolata"] = Resource.Style.FontInconsolata,
        ["indieflower"] = Resource.Style.FontIndieFlower,
        ["kumbhsans"] = Resource.Style.FontKumbhSans,
        ["lexendexa"] = Resource.Style.FontLexendexa,
        ["lora"] = Resource.Style.FontLora,
        ["merriweather"] = Resource.Style.FontMerriweather,
        ["montserrat"] = Resource.Style.FontMontserrat,
        ["montserratalternates"] = Resource.Style.FontMontserratAlternates,
        ["nanumgothic"] = Resource.Style.FontNanumGothic,
        ["nanumpenscript"] = Resource.Style.FontNanumpenScript,
        ["pavanam"] = Resource.Style.FontPavanam,
        ["playfairdisplay"] = Resource.Style.FontPlayfairDisplay,
        ["poiretone"] = Resource.Style.FontPoiretone,
        ["quicksand"] = Resource.Style.FontQuicksand,
        ["rugeboogie"] = Resource.Style.FontRugeboogie,
        ["snippet"] = Resource.Style.FontSnippet,
        ["sofiasanscondensed"] = Resource.Style.FontSofiaSansCondensed,
        ["specialelite"] = Resource.Style.FontSpecialelite,
        ["worksans"] = Resource.Style.FontWorkSans
    };

    public static Color GetGradientColor(AppModeValue appMode, AppBackgroundStyle backgroundStyle, Color backgroundColor)
    {
        try
        {
            float brightness = backgroundStyle switch
            {
                AppBackgroundStyle.linearcenterlight or
                AppBackgroundStyle.linearcenteroutlight or
                AppBackgroundStyle.lineartopbottomlight or
                AppBackgroundStyle.linearbottomtoplight or
                AppBackgroundStyle.radialcenterlight or
                AppBackgroundStyle.radialcenteroutlight or
                AppBackgroundStyle.radialtopbottomlight or
                AppBackgroundStyle.radialbottomtoplight or
                AppBackgroundStyle.radialtopleftlight =>
                    appMode == AppModeValue.light ? BrightnessLightModeHigh : BrightnessLightModeLow,

                AppBackgroundStyle.linearcenterdark or
                AppBackgroundStyle.linearcenteroutdark or
                AppBackgroundStyle.lineartopbottomdark or
                AppBackgroundStyle.linearbottomtopdark or
                AppBackgroundStyle.radialcenterdark or
                AppBackgroundStyle.radialcenteroutdark or
                AppBackgroundStyle.radialtopbottomdark or
                AppBackgroundStyle.radialbottomtopdark or
                AppBackgroundStyle.radialtopleftdark =>
                    appMode == AppModeValue.light ? BrightnessDarkModeHigh : BrightnessDarkModeLow,

                AppBackgroundStyle.singlecolor => 0f,
                _ => BrightnessDefault
            };

            return GraphicFunctions.ChangeColorBrightness(backgroundColor, brightness);
        }
        catch (Exception)
        {
            return GraphicFunctions.ChangeColorBrightness(backgroundColor, BrightnessDefault);
        }
    }

    public static Color CheckGradientColor(Color gradientColor, Color backgroundColor)
    {
        try
        {
            if (Math.Abs(backgroundColor.GetBrightness() - gradientColor.GetBrightness()) < BrightnessThreshold)
            {
                float adjustment = gradientColor.GetBrightness() > BrightnessCheckThreshold 
                    ? BrightnessAdjustmentNegative 
                    : BrightnessAdjustmentPositive;
                
                return GraphicFunctions.ChangeColorBrightness(gradientColor, adjustment);
            }
            return gradientColor;
        }
        catch (Exception)
        {
            return backgroundColor;
        }
    }

    public static string GetGradientColorValue(AppModeValue appMode, AppBackgroundStyle backgroundStyle, Color backgroundColor)
    {
        try
        {
            Color gradientColor = GetGradientColor(appMode, backgroundStyle, backgroundColor);
            return ColorToHex(gradientColor);
        }
        catch (Exception)
        {
            return DefaultColorHex;
        }
    }

    public static Color GetAccentColor(string key) =>
        TryGetColorFromDictionary(AccentColors, key, DefaultOrangeHex);

    public static Color GetAccentTextColor(string key)
    {
        try
        {
            return AccentTextIsBlack.GetValueOrDefault(key, false) ? Color.Black : Color.White;
        }
        catch (Exception)
        {
            return Color.Gray;
        }
    }

    public static string GetAccentTextColorValue(string key)
    {
        try
        {
            Color textColor = GetAccentTextColor(key);
            return ColorToHex(textColor);
        }
        catch (Exception)
        {
            return DefaultColorHex;
        }
    }

    public static string GetBackgroundColorName(int id) =>
        BackgroundColorNames.GetValueOrDefault(id, string.Empty);

    public static Color GetBackgroundColor(int styleId) =>
        TryGetColorFromDictionary(BackgroundColorHex, styleId, "#000000");

    public static string GetBackgroundColorValue(int styleId)
    {
        try
        {
            Color backColor = GetBackgroundColor(styleId);
            return ColorToHex(backColor);
        }
        catch (Exception)
        {
            return "#000000";
        }
    }

    public static AppModeValue GetBackgroundColorStyleMode(int styleId) =>
        styleId is >= 1 and <= 72 ? AppModeValue.light : AppModeValue.dark;

    public static AppBackgroundStyle GetBackgroundStyle(string key) => key switch
    {
        "singlecolor" => AppBackgroundStyle.singlecolor,
        "linearcenterlight" => AppBackgroundStyle.linearcenterlight,
        "linearcenteroutlight" => AppBackgroundStyle.linearcenteroutlight,
        "lineartopbottomlight" => AppBackgroundStyle.lineartopbottomlight,
        "linearbottomtoplight" => AppBackgroundStyle.linearbottomtoplight,
        "radialcenterlight" => AppBackgroundStyle.radialcenterlight,
        "radialcenteroutlight" => AppBackgroundStyle.radialcenteroutlight,
        "radialtopbottomlight" => AppBackgroundStyle.radialtopbottomlight,
        "radialbottomtoplight" => AppBackgroundStyle.radialbottomtoplight,
        "radialtopleftlight" => AppBackgroundStyle.radialtopleftlight,
        "linearcenterdark" => AppBackgroundStyle.linearcenterdark,
        "linearcenteroutdark" => AppBackgroundStyle.linearcenteroutdark,
        "lineartopbottomdark" => AppBackgroundStyle.lineartopbottomdark,
        "linearbottomtopdark" => AppBackgroundStyle.linearbottomtopdark,
        "radialcenterdark" => AppBackgroundStyle.radialcenterdark,
        "radialcenteroutdark" => AppBackgroundStyle.radialcenteroutdark,
        "radialtopbottomdark" => AppBackgroundStyle.radialtopbottomdark,
        "radialbottomtopdark" => AppBackgroundStyle.radialbottomtopdark,
        "radialtopleftdark" => AppBackgroundStyle.radialtopleftdark,
        _ => AppBackgroundStyle.singlecolor
    };

    public static Color GetFontColor(string key) =>
        TryGetColorFromDictionary(FontColors, key, "#000000");

    public static string GetFontColorValue(string key)
    {
        try
        {
            Color fontColor = GetFontColor(key);
            return ColorToHex(fontColor);
        }
        catch (Exception)
        {
            return "#000000";
        }
    }

    /// <summary>
    /// OPTIMIZATION: Cache Typeface instances to avoid repeated resource loading
    /// </summary>
    public static Typeface GetTypeFace(string textFontName)
    {
        try
        {
            // Quick return for empty or null
            if (string.IsNullOrEmpty(textFontName))
            {
                return Typeface.Default!;
            }

            // Check cache first
            lock (_cacheLock)
            {
                if (_typefaceCache.TryGetValue(textFontName, out var cachedTypeface))
                {
                    return cachedTypeface;
                }
            }

            // Load the typeface if not cached
            Typeface typeface = Typeface.Default!;
            if (FontResources.TryGetValue(textFontName, out int resourceId))
            {
                typeface = AndroidX.Core.Content.Resources.ResourcesCompat.GetFont(
                    Android.App.Application.Context, 
                    resourceId) ?? Typeface.Default!;
            }

            // Cache the result
            lock (_cacheLock)
            {
                _typefaceCache[textFontName] = typeface;
            }

            return typeface;
        }
        catch (Exception)
        {
            return Typeface.Default!;
        }
    }

    public static int GetTypeFaceResourceId(string fontTypeFaceName) =>
        FontStyleResources.GetValueOrDefault(fontTypeFaceName, 0);

    /// <summary>
    /// OPTIMIZATION: Clear typeface cache when theme changes
    /// </summary>
    public static void ClearTypefaceCache()
    {
        lock (_cacheLock)
        {
            _typefaceCache.Clear();
        }
    }

    // Helper methods
    private static Color TryGetColorFromDictionary<TKey>(IReadOnlyDictionary<TKey, string> dictionary, TKey key, string defaultHex)
    {
        try
        {
            string hexValue = dictionary.GetValueOrDefault(key, defaultHex);
            return Color.ParseColor(hexValue);
        }
        catch (Exception)
        {
            return Color.ParseColor(defaultHex);
        }
    }

    private static string ColorToHex(Color color) =>
        $"{HexPrefix}{color.R.ToString(HexFormat)}{color.G.ToString(HexFormat)}{color.B.ToString(HexFormat)}";
}
