using Android.Graphics;
using Launcher21.Models.Devices;
using static Launcher21.AppLayout;

namespace Launcher21.Layout
{
    public class AppSettingValues
    {
        public List<SimpleSelectionBoxItem> GetBackgroundColorSelectionBoxList(int filterSchema = 0) //filterSchema 0 = all; 1 = light; 2 = dark
        {
            try
            {
                List<SimpleSelectionBoxItem> items = new List<SimpleSelectionBoxItem>();

                if (filterSchema == 0 || filterSchema == 1)
                {
                    items.Add(new SimpleSelectionBoxItem(1, "White", "white", false, null, "", "#fbfaf5", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(2, "Seasalt", "seasalt", false, null, "", "#f8f9fa", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(3, "Concrete", "concrete", false, null, "", "#f3f3f3", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(4, "White Gray", "whitegray", false, null, "", "#ecf0f3", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(5, "Light White", "lightwhite", false, null, "", "#f0f0f3", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(6, "Flash White", "flashwhite", false, null, "", "#e9ecef", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(7, "Platinum", "platinum", false, null, "", "#dee2e6", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(8, "French Light Gray", "frenchlightgray", false, null, "", "#ced4da", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(9, "French Gray", "frenchgray", false, null, "", "#adb5bd", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(10, "Aircraft Gray", "aircraftgray", false, null, "", "#a2a7ad", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(11, "Frosted Sage", "frostedsage", false, null, "", "#93a1a1", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(12, "Morning Fog", "morningfog", false, null, "", "#839496", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(13, "Floral White", "floralwhite", false, null, "", "#fbfbf2", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(14, "Desert Bloom", "desertbloom", false, null, "", "#fdf6e3", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(15, "Sunbleached Sand", "sunbleachedsand", false, null, "", "#eee8d5", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(16, "Cararra", "cararra", false, null, "", "#ecede7", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(17, "Light Beige", "lightbeige", false, null, "", "#e5e6e4", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(18, "Pumice", "pumice", false, null, "", "#bcbdbc", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(19, "Silver", "silver", false, null, "", "#bbbbbb", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(20, "Light Gray", "lightgray", false, null, "", "#b0aaad", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(21, "Timberwolf Gray", "timberwolfgray", false, null, "", "#cfd2cd", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(22, "Platinum Green", "platinumgreen", false, null, "", "#d8e2dc", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(23, "Mint Cream", "mintcream", false, null, "", "#f3f7f0", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(24, "Alabaster", "alabaster", false, null, "", "#e0e2db", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(25, "Beige", "beige", false, null, "", "#e0e2d4", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(26, "Timberwolf", "timberwolf", false, null, "", "#d2d4c8", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(27, "Ash Gray", "ashgray", false, null, "", "#b8bdb5", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(28, "Light Gull Gray", "lightgullgray", false, null, "", "#acaca4", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(29, "Sky", "sky", false, null, "", "#acac9a", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(30, "Light Brown", "lightbrown", false, null, "", "#9d928e", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(31, "Jet Stream", "jetstream", false, null, "", "#b0cece", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(32, "Light Green", "lightgreen", false, null, "", "#b0c4b9", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(33, "Honeydew", "honeydew", false, null, "", "#f1faee", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(34, "Nyanza", "nyanza", false, null, "", "#d8f3dc", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(35, "Celadon Light", "celadonlight", false, null, "", "#b7e4c7", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(36, "Celadon", "celadon", false, null, "", "#95d5b2", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(37, "Celadon Green", "celadongreen", false, null, "", "#b9fbc0", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(38, "Pastel Green", "pastelgreen", false, null, "", "#84ee95", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(39, "Fountain Blue", "fountainblue", false, null, "", "#53b9ac", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(40, "Aquamarine", "aquamarine", false, null, "", "#98f5e1", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(41, "Viking", "viking", false, null, "", "#5fcde0", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(42, "Shakespeare", "shakespeare", false, null, "", "#5f9fb5", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(43, "Water", "water", false, null, "", "#21c5ff", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(44, "Anakiwa", "anakiwa", false, null, "", "#79e4fe", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(45, "Electric blue", "electricblue", false, null, "", "#8eecf5", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(46, "Pacific Sky", "pacificsky", false, null, "", "#90e0ef", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(47, "Light Sky Blue", "lightskyblue", false, null, "", "#ade8f4", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(48, "Non Photo Blue", "nonphotoblue", false, null, "", "#90dbf4", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(49, "Light Cyan", "lightcyan", false, null, "", "#caf0f8", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(50, "Perano", "perano", false, null, "", "#a3d4f2", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(51, "Powder Blue", "powderblue", false, null, "", "#99C1DE", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(52, "Regent St Blue", "regentstblue", false, null, "", "#94c4e1", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(53, "Jordy Blue", "jordyblue", false, null, "", "#a3c4f3", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(54, "Lavender Blush", "lavenderblush", false, null, "", "#fff0f3", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(55, "Champagne Pink", "champagnepink", false, null, "", "#ffe5d9", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(56, "Pink", "pink", false, null, "", "#ffccd5", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(57, "Cherry Blossom Pink", "cherryblossompink", false, null, "", "#ffb3c1", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(58, "Petite Orchid", "petiteorchid", false, null, "", "#e18891", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(59, "Lavender", "lavender", false, null, "", "#f1c0e8", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(60, "Pink Lavender", "pinklavender", false, null, "", "#ffceff", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(61, "Mauve", "mauve", false, null, "", "#cfbaf0", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(62, "Mountbatten Pink", "mountbattenpink", false, null, "", "#9d8189", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(63, "Desert Sand", "desertsand", false, null, "", "#b19083", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(64, "Sierra Tan", "sierratan", false, null, "", "#987563", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(65, "Tan", "tan", false, null, "", "#a98652", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(66, "Cream", "cream", false, null, "", "#f0c282", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(67, "Atomic Tangerine", "atomictangerine", false, null, "", "#ffb18a", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(68, "Peach", "peach", false, null, "", "#ffbd8e", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(69, "Sunset", "sunset", false, null, "", "#ffd597", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(70, "Peach Yellow", "peachyellow", false, null, "", "#ffe19c", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(71, "Vanilla", "vanilla", false, null, "", "#ffeda0", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(72, "Lemon chiffon", "lemonchiffon", false, null, "", "#fcf3c4", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));

                }
                if (filterSchema == 0 || filterSchema == 2)
                {
                    items.Add(new SimpleSelectionBoxItem(73, "Black", "black", false, null, "", "#0a0a0a", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(74, "Real Dark Gray", "realdarkgray", false, null, "", "#0b0b0d", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(75, "Black Gray", "blackgray", false, null, "", "#191919", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(76, "Instrument Black", "instrumentblack", false, null, "", "#1c1d22", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(77, "Eerie Black", "eerieblack", false, null, "", "#212529", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(78, "Rusty", "rusty", false, null, "", "#222222", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(79, "Onyx", "onyx", false, null, "", "#343a40", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(80, "Aircraft Black", "aircraftblack", false, null, "", "#383839", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(81, "Navy Black", "navyblack", false, null, "", "#343236", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(82, "Gray", "gray", false, null, "", "#434343", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(83, "Engine Gray", "enginegray", false, null, "", "#47484a", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(84, "Sea Gray", "seagray", false, null, "", "#4b4c50", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(85, "Outer Space", "outerspace", false, null, "", "#495057", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(86, "Ship Gray", "shipgray", false, null, "", "#5b5e6a", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(87, "Slate Gray", "slategray", false, null, "", "#6c757d", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(88, "Air Dark Gray", "airdarkgray", false, null, "", "#7e7e87", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(89, "Navy Light Blue", "navylightblue", false, null, "", "#646e83", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(90, "Cerulean", "cerulean", false, null, "", "#457b9d", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(91, "Blue", "blue", false, null, "", "#3f91cb", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(92, "Blue Sky", "bluesky", false, null, "", "#048abd", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(93, "Morning Sky", "morningsky", false, null, "", "#136bab", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(94, "Blue Gray", "bluegray", false, null, "", "#185488", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(95, "Middle Blue", "middleblue", false, null, "", "#01579B", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(96, "Cyan Blue", "cyanblue", false, null, "", "#004e92", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(97, "Winsor Blue", "winsorblue", false, null, "", "#024a94", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(98, "Berkeley Blue", "berkeleyblue", false, null, "", "#1d3557", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(99, "Prussian Blue", "prussianblue", false, null, "", "#00295d", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(100, "Azure Blue", "azureblue", false, null, "", "#09568d", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(101, "Marian Blue", "marianblue", false, null, "", "#023e8a", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(102, "Bright Blue", "brightblue", false, null, "", "#1e5aff", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(103, "Duke Blue", "dukeblue", false, null, "", "#0d00a4", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(104, "Navy Blue", "navyblue", false, null, "", "#22007c", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(105, "Fibre Blue", "fibreblue", false, null, "", "#00095b", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(106, "Obergine", "obergine", false, null, "", "#2b1e53", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(107, "Horizon", "horizon", false, null, "", "#202a72", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(108, "Federal Blue", "federalblue", false, null, "", "#140152", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(109, "Midnight Blue", "midnightblue", false, null, "", "#000433", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(110, "Oxford Blue", "oxfordblue", false, null, "", "#04052e", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(111, "Deep Sea Blue", "deepseablue", false, null, "", "#000428", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(112, "Dark Blue", "darkblue", false, null, "", "#00021b", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(113, "Real Dark Blue", "realdarkblue", false, null, "", "#02010a", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(114, "Aircraft Insignia Blue", "aircraftinsigniablue", false, null, "", "#363848", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(115, "Sea Blue", "seablue", false, null, "", "#373a42", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(116, "Charcole", "charcole", false, null, "", "#2F3E46", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(117, "Aircraft Sea Blue", "aircraftseablue", false, null, "", "#262f39", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(118, "Board", "board", false, null, "", "#1e2c37", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(119, "Insignia Blue", "insigniablue", false, null, "", "#172035", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(120, "Strata Blue", "stratablue", false, null, "", "#122b3e", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(121, "Dark Green Gray", "darkgreengray", false, null, "", "#172a3a", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(122, "Teal Blue", "tealblue", false, null, "", "#002d30", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(123, "Gunmetal", "gunmetal", false, null, "", "#092327", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(124, "Dark Green", "darkgreen", false, null, "", "#081c15", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(125, "Abyssal Blue", "abyssalblue", false, null, "", "#002b36", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(126, "Cyan Eclipse", "cyaneclipse", false, null, "", "#073642", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(127, "Dark Turquoise", "darkturquoise", false, null, "", "#004346", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(128, "Dark Slate Gray", "darkslategray", false, null, "", "#0b5351", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(129, "Middle Turquoise", "middleturquoise", false, null, "", "#006064", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(130, "Light Turquoise", "lightturquoise", false, null, "", "#006d77", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(131, "Light Sea Green", "lightseagreen", false, null, "", "#00a9a5", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(132, "Turquoise", "turquoise", false, null, "", "#028090", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(133, "Green", "green", false, null, "", "#008000", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(134, "Brunswick Green", "brunswickgreen", false, null, "", "#1b4332", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(135, "Dartmouth Green", "dartmouthgreen", false, null, "", "#2d6a4f", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(136, "Grass Green", "grassgreen", false, null, "", "#567d46", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(137, "Shining Green", "shininggreen", false, null, "", "#84c011", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(138, "Oxygen Green", "oxygengreen", false, null, "", "#457725", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(139, "Field Green", "fieldgreen", false, null, "", "#575c45", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(140, "Forest Green", "forestgreen", false, null, "", "#46554f", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(141, "Dark Olive Drab", "darkolivedrab", false, null, "", "#4d4c30", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(142, "Medium Green", "mediumgreen", false, null, "", "#375d45", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(143, "Interior Green", "interiorgreen", false, null, "", "#6d6d51", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(144, "Fogstone", "fogstone", false, null, "", "#586e75", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(145, "Green Gray", "greengray", false, null, "", "#607D8B", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(146, "Misty Fjord", "mistyfjord", false, null, "", "#657b83", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(147, "Hookers Green", "hookersgreen", false, null, "", "#5f7470", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(148, "Cadet Gray", "cadetgray", false, null, "", "#889696", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(149, "Olive Drab", "olivedrab", false, null, "", "#686b69", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(150, "Shade Brown", "shadebrown", false, null, "", "#312113", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(151, "Maroon", "maroon", false, null, "", "#421814", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(152, "Field Drab", "fielddrab", false, null, "", "#705a43", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(153, "Dull Red", "dullred", false, null, "", "#874840", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(154, "Insignia Red", "insigniared", false, null, "", "#901E1D", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(155, "Aircraft Red", "aircraftred", false, null, "", "#a0333a", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(156, "Pantone Red", "pantonered", false, null, "", "#E63946", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(157, "Aviation Orange", "aviationorange", false, null, "", "#ce3500", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(158, "Orange", "orange", false, null, "", "#E65100", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(159, "Aircraft Yellow", "aircraftyellow", false, null, "", "#f8a300", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(160, "Magenta", "magenta", false, null, "", "#A90076", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(161, "Purple", "purple", false, null, "", "#4c1a57", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(162, "Evening Sky", "eveningsky", false, null, "", "#290135", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                }

                int backStyleLight = AppLayout.storageUserSettings!.Get("LayoutStyleLight", AppLayout.DefaultStyleIDLight);
                int backStyleDark = AppLayout.storageUserSettings.Get("LayoutStyleDark", AppLayout.DefaultStyleIDDark);
                foreach (SimpleSelectionBoxItem myItem in items)
                {
                    if (myItem.ID == backStyleLight) { myItem.Selected = true; if (filterSchema == 1) { break; } }
                    if (myItem.ID == backStyleDark) { myItem.Selected = true; if (filterSchema == 2) { break; } }
                }

                return items;
            }
            catch (Exception) { return []; }
        }
        public List<SimpleSelectionBoxItem> GetBackgroundStyleSelectionBoxList(AppLayout.AppModeValue appMode, int backgroundStyle, Color backgroundColor)
        {
            try
            {
                string currentKey;
                if (appMode == AppModeValue.light)
                {
                    currentKey = "black100";
                }
                else
                {
                    currentKey = "white100";
                }
                List<SimpleSelectionBoxItem> items = new List<SimpleSelectionBoxItem>();

                items.Add(new SimpleSelectionBoxItem(0, Android.App.Application.Context.Resources!.GetString(Resource.String.GradientNone), "singlecolor", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(1, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearCenterLight), "linearcenterlight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.linearcenterlight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.linearcenterlight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(2, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearCenterOutLight), "linearcenteroutlight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.linearcenteroutlight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.linearcenteroutlight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(3, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearTopBottomLight), "lineartopbottomlight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.lineartopbottomlight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.lineartopbottomlight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(4, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearBottomTopLight), "linearbottomtoplight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.linearbottomtoplight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.linearbottomtoplight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(5, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialCenterLight), "radialcenterlight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialcenterlight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialcenterlight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(6, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialCenterOutLight), "radialcenteroutlight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialcenteroutlight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialcenteroutlight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(7, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialTopBottomLight), "radialtopbottomlight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialtopbottomlight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialtopbottomlight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(8, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialBottomTopLight), "radialbottomtoplight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialbottomtoplight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialbottomtoplight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(9, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialTopLeftLight), "radialtopleftlight", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialtopleftlight, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialtopleftlight, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(10, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearCenterDark), "linearcenterdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.linearcenterdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.linearcenterdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(11, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearCenterOutDark), "linearcenteroutdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.linearcenteroutdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.linearcenteroutdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(12, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearTopBottomDark), "lineartopbottomdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.lineartopbottomdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.lineartopbottomdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(13, Android.App.Application.Context.Resources.GetString(Resource.String.GradientLinearBottomTopDark), "linearbottomtopdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.linearbottomtopdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.linearbottomtopdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(14, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialCenterDark), "radialcenterdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialcenterdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialcenterdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(15, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialCenterOutDark), "radialcenteroutdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialcenteroutdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialcenteroutdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(16, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialTopBottomDark), "radialtopbottomdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialtopbottomdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialtopbottomdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(17, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialBottomTopDark), "radialbottomtopdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialbottomtopdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialbottomtopdark, StyleData.GetFontColorValue(currentKey)));
                items.Add(new SimpleSelectionBoxItem(18, Android.App.Application.Context.Resources.GetString(Resource.String.GradientRadialTopLeftDark), "radialtopleftdark", false, null, "", StyleData.GetBackgroundColorValue(backgroundStyle), StyleData.GetGradientColorValue(appMode, AppLayout.AppBackgroundStyle.radialtopleftdark, StyleData.GetBackgroundColor(backgroundStyle)), AppLayout.AppBackgroundStyle.radialtopleftdark, StyleData.GetFontColorValue(currentKey)));

                if (appMode == AppModeValue.light)
                {
                    currentKey = AppLayout.storageUserSettings!.Get("LayoutBackgroundStyleLight", "radialtopleftdark");
                }
                else
                {
                    currentKey = AppLayout.storageUserSettings!.Get("LayoutBackgroundStyleDark", "radialtopleftdark");
                }
                foreach (SimpleSelectionBoxItem myItem in items)
                {
                    if (myItem.Key == currentKey) { myItem.Selected = true; break; }
                }

                return items;
            }
            catch (Exception) { return []; }
        }
        public List<SimpleSelectionBoxItem> GetAccentColorSelectionBoxList(AppLayout.AppModeValue appMode)
        {
            try
            {
                List<SimpleSelectionBoxItem> items = new List<SimpleSelectionBoxItem>();

                items.Add(new SimpleSelectionBoxItem(1, "Lime", "lime", false, null, "", "#40e93e", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("lime")));
                items.Add(new SimpleSelectionBoxItem(2, "Green", "green", false, null, "", "#60A917", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("green")));
                items.Add(new SimpleSelectionBoxItem(3, "Emerald", "emerald", false, null, "", "#008A00", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("emerald")));
                items.Add(new SimpleSelectionBoxItem(4, "Teal", "teal", false, null, "", "#00ABA9", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("teal")));
                items.Add(new SimpleSelectionBoxItem(5, "Lagoon", "lagoon", false, null, "", "#2aa198", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("lagoon")));
                items.Add(new SimpleSelectionBoxItem(6, "Aqua", "aqua", false, null, "", "#00ffff", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("aqua")));
                items.Add(new SimpleSelectionBoxItem(7, "Icy", "icy", false, null, "", "#82D0F6", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("icy")));
                items.Add(new SimpleSelectionBoxItem(8, "Cyan", "cyan", false, null, "", "#1BA1E2", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("cyan")));
                items.Add(new SimpleSelectionBoxItem(9, "Ocean", "ocean", false, null, "", "#268bd2", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("ocean")));
                items.Add(new SimpleSelectionBoxItem(10, "Cobalt", "cobalt", false, null, "", "#0050EF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("cobalt")));
                items.Add(new SimpleSelectionBoxItem(11, "Lavender", "lavender", false, null, "", "#6c71c4", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("lavender")));
                items.Add(new SimpleSelectionBoxItem(12, "Indigo", "indigo", false, null, "", "#6A00FF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("indigo")));
                items.Add(new SimpleSelectionBoxItem(13, "Violet", "violet", false, null, "", "#AA00FF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("violet")));
                items.Add(new SimpleSelectionBoxItem(14, "Pink", "pink", false, null, "", "#F472D0", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("pink")));
                items.Add(new SimpleSelectionBoxItem(15, "Fuchsia", "fuchsia", false, null, "", "#d33682", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("fuchsia")));
                items.Add(new SimpleSelectionBoxItem(16, "Magenta", "magenta", false, null, "", "#D80073", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("magenta")));
                items.Add(new SimpleSelectionBoxItem(17, "Crimson", "crimson", false, null, "", "#A20025", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("crimson")));
                items.Add(new SimpleSelectionBoxItem(18, "Red", "red", false, null, "", "#E51400", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("red")));
                items.Add(new SimpleSelectionBoxItem(19, "Bloodstone", "bloodstone", false, null, "", "#dc322f", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("bloodstone")));
                items.Add(new SimpleSelectionBoxItem(20, "Rustflare", "rustflare", false, null, "", "#cb4b16", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("rustflare")));
                items.Add(new SimpleSelectionBoxItem(21, "Orange", "orange", false, null, "", "#FA6800", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("orange")));
                items.Add(new SimpleSelectionBoxItem(22, "Sunflare", "sunflare", false, null, "", "#F28800", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("sunflare")));
                items.Add(new SimpleSelectionBoxItem(23, "Amber", "amber", false, null, "", "#F0A30A", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("amber")));
                items.Add(new SimpleSelectionBoxItem(24, "Yellow", "yellow", false, null, "", "#E3C800", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("yellow")));
                items.Add(new SimpleSelectionBoxItem(25, "Sunroot", "sunroot", false, null, "", "#b58900", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("sunroot")));
                items.Add(new SimpleSelectionBoxItem(26, "Brown", "brown", false, null, "", "#825A2C", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("brown")));
                items.Add(new SimpleSelectionBoxItem(27, "Olive", "olive", false, null, "", "#6D8764", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("olive")));
                items.Add(new SimpleSelectionBoxItem(28, "Chartreuse", "chartreuse", false, null, "", "#859900", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("chartreuse")));
                items.Add(new SimpleSelectionBoxItem(29, "Steel", "steel", false, null, "", "#647687", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("steel")));
                items.Add(new SimpleSelectionBoxItem(30, "Mauve", "mauve", false, null, "", "#76608A", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("mauve")));
                items.Add(new SimpleSelectionBoxItem(31, "Taupe", "taupe", false, null, "", "#87794E", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("taupe")));
                items.Add(new SimpleSelectionBoxItem(32, "White", "white", false, null, "", "#ffffff", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("white")));
                items.Add(new SimpleSelectionBoxItem(33, "Gray", "gray", false, null, "", "#494949", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("gray")));
                items.Add(new SimpleSelectionBoxItem(34, "Black", "black", false, null, "", "#000000", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("black")));

                string currentKey = "singlecolor";
                if (appMode == AppModeValue.light)
                {
                    currentKey = AppLayout.storageUserSettings!.Get("LayoutAccentColorLight", "fuchsia");
                }
                else
                {
                    currentKey = AppLayout.storageUserSettings!.Get("LayoutAccentColorDark", "cyan");
                }
                foreach (SimpleSelectionBoxItem myItem in items)
                {
                    if (myItem.Key == currentKey) { myItem.Selected = true; break; }
                }
                return items;
            }
            catch (Exception) { return []; }
        }
        public List<SimpleSelectionBoxItem> GetLEDColorSelectionBoxList()
        {
            try
            {
                List<SimpleSelectionBoxItem> items = new List<SimpleSelectionBoxItem>();
                var whiteIcon = Android.App.Application.Context.GetDrawable(Resource.Drawable.DeviceWhiteTone);
                items.Add(new SimpleSelectionBoxItem(1, "Cool White", "coolwhite", false, whiteIcon?.GetConstantState()?.NewDrawable()?.Mutate(), "", "#FFFFFF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("coolwhite")));
                items.Add(new SimpleSelectionBoxItem(2, "Daylight White", "daylightwhite", false, whiteIcon?.GetConstantState()?.NewDrawable()?.Mutate(), "", "#FFF4E5", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("daylightwhite")));
                items.Add(new SimpleSelectionBoxItem(3, "Neutral White", "neutralwhite", false, whiteIcon?.GetConstantState()?.NewDrawable()?.Mutate(), "", "#FFE8CC", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("neutralwhite")));
                items.Add(new SimpleSelectionBoxItem(4, "Warm White", "warmwhite", false, whiteIcon?.GetConstantState()?.NewDrawable()?.Mutate(), "", "#FFD1A0", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("warmwhite")));
                items.Add(new SimpleSelectionBoxItem(5, "Soft White", "softwhite", false, whiteIcon?.GetConstantState()?.NewDrawable()?.Mutate(), "", "#FFBE7A", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("softwhite")));
                items.Add(new SimpleSelectionBoxItem(6, "Ultra Warm White", "ultrawarmwhite", false, whiteIcon?.GetConstantState()?.NewDrawable()?.Mutate(), "", "#FFA852", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("ultrawarmwhite")));
                foreach (var whiteItem in items)
                    whiteItem.FixedImageTint = Android.Graphics.Color.ParseColor("#4A4A4A");
                items.Add(new SimpleSelectionBoxItem(7, "Red", "red", false, null, "", "#FF0000", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("red")));
                items.Add(new SimpleSelectionBoxItem(8, "Tomato", "tomato", false, null, "", "#FF6347", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("tomato")));
                items.Add(new SimpleSelectionBoxItem(9, "Coral", "coral", false, null, "", "#FF7F50", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("coral")));
                items.Add(new SimpleSelectionBoxItem(10, "Dark Orange", "darkorange", false, null, "", "#FF8C00", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("darkorange")));
                items.Add(new SimpleSelectionBoxItem(11, "Orange", "orange", false, null, "", "#FFA500", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("orange")));
                items.Add(new SimpleSelectionBoxItem(12, "Gold", "gold", false, null, "", "#FFD700", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("gold")));
                items.Add(new SimpleSelectionBoxItem(13, "Yellow", "yellow", false, null, "", "#FFFF00", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("yellow")));
                items.Add(new SimpleSelectionBoxItem(14, "Chartreuse", "chartreuse", false, null, "", "#7FFF00", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("chartreuse")));
                items.Add(new SimpleSelectionBoxItem(15, "Lime", "lime", false, null, "", "#56FF01", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("lime")));
                items.Add(new SimpleSelectionBoxItem(16, "Green", "green", false, null, "", "#00FF00", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("green")));
                items.Add(new SimpleSelectionBoxItem(17, "Light Green", "lightgreen", false, null, "", "#9AFE9A", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("lightgreen")));
                items.Add(new SimpleSelectionBoxItem(18, "Spring Green", "springgreen", false, null, "", "#00FF7F", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("springgreen")));
                items.Add(new SimpleSelectionBoxItem(19, "Aquamarine", "aquamarine", false, null, "", "#7FFFD4", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("aquamarine")));
                items.Add(new SimpleSelectionBoxItem(20, "Turquoise Blue", "turquoiseblue", false, null, "", "#48FDEB", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("turquoiseblue")));
                items.Add(new SimpleSelectionBoxItem(21, "Cyan", "cyan", false, null, "", "#00FFFF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("cyan")));
                items.Add(new SimpleSelectionBoxItem(22, "Sky Blue", "skyblue", false, null, "", "#92E0FF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("skyblue")));
                items.Add(new SimpleSelectionBoxItem(23, "Steel Blue", "steelblue", false, null, "", "#63B7FD", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("steelblue")));
                items.Add(new SimpleSelectionBoxItem(24, "Dodger Blue", "dodgerblue", false, null, "", "#1E90FF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("dodgerblue")));
                items.Add(new SimpleSelectionBoxItem(25, "Blue", "blue", false, null, "", "#0000FF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("blue")));
                items.Add(new SimpleSelectionBoxItem(26, "Purple", "purple", false, null, "", "#AA22FF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("purple")));
                items.Add(new SimpleSelectionBoxItem(27, "Magenta", "magenta", false, null, "", "#FF00FF", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("magenta")));
                items.Add(new SimpleSelectionBoxItem(28, "Violet", "violet", false, null, "", "#FB89FB", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("violet")));
                items.Add(new SimpleSelectionBoxItem(29, "Deep Pink", "deeppink", false, null, "", "#FF1493", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("deeppink")));
                items.Add(new SimpleSelectionBoxItem(30, "Pink", "pink", false, null, "", "#FF69B4", "", AppLayout.AppBackgroundStyle.singlecolor, StyleData.GetAccentTextColorValue("pink")));

                return items;
            }
            catch (Exception) { return []; }
        }
        public List<SimpleSelectionBoxItem> GetWLEDEffectSelectionBoxList()
        {
            try
            {
                List<SimpleSelectionBoxItem> items = new List<SimpleSelectionBoxItem>();
                items.Add(new SimpleSelectionBoxItem(0, "Solid", "0", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_000.gif"));
                items.Add(new SimpleSelectionBoxItem(1, "Blink", "1", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_001.gif"));
                items.Add(new SimpleSelectionBoxItem(2, "Breathe", "2", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_002.gif"));
                items.Add(new SimpleSelectionBoxItem(3, "Wipe", "3", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_003.gif"));
                items.Add(new SimpleSelectionBoxItem(4, "Wipe Random", "4", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_005.gif"));
                items.Add(new SimpleSelectionBoxItem(5, "Random Colors", "5", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_005.gif"));
                items.Add(new SimpleSelectionBoxItem(6, "Sweep", "6", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_006.gif"));
                items.Add(new SimpleSelectionBoxItem(7, "Dynamic", "7", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_007.gif"));
                items.Add(new SimpleSelectionBoxItem(8, "Colorloop", "8", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_008.gif"));
                items.Add(new SimpleSelectionBoxItem(9, "Rainbow", "9", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_009.gif"));
                items.Add(new SimpleSelectionBoxItem(10, "Scan", "10", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_010.gif"));
                items.Add(new SimpleSelectionBoxItem(11, "Scan Dual", "11", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_011.gif"));
                items.Add(new SimpleSelectionBoxItem(12, "Fade", "12", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_012.gif"));
                items.Add(new SimpleSelectionBoxItem(13, "Theater", "13", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_013.gif"));
                items.Add(new SimpleSelectionBoxItem(14, "Theater Rainbow", "14", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_014.gif"));
                items.Add(new SimpleSelectionBoxItem(15, "Running", "15", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_015.gif"));
                items.Add(new SimpleSelectionBoxItem(16, "Saw", "16", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_016.gif"));
                items.Add(new SimpleSelectionBoxItem(17, "Twinkle", "17", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_017.gif"));
                items.Add(new SimpleSelectionBoxItem(18, "Dissolve", "18", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_018.gif"));
                items.Add(new SimpleSelectionBoxItem(19, "Dissolve Rnd", "19", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_019.gif"));
                items.Add(new SimpleSelectionBoxItem(20, "Sparkle", "20", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_020.gif"));
                items.Add(new SimpleSelectionBoxItem(21, "Sparkle Dark", "21", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_021.gif"));
                items.Add(new SimpleSelectionBoxItem(22, "Sparkle+", "22", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_022.gif"));
                items.Add(new SimpleSelectionBoxItem(23, "Strobe", "23", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_023.gif"));
                items.Add(new SimpleSelectionBoxItem(24, "Strobe Rainbow", "24", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_024.gif"));
                items.Add(new SimpleSelectionBoxItem(25, "Strobe Mega", "25", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_025.gif"));
                items.Add(new SimpleSelectionBoxItem(26, "Blink Rainbow", "26", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_026.gif"));
                items.Add(new SimpleSelectionBoxItem(27, "Android", "27", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_027.gif"));
                items.Add(new SimpleSelectionBoxItem(28, "Chase", "28", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_028.gif"));
                items.Add(new SimpleSelectionBoxItem(29, "Chase Random", "29", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_029.gif"));
                items.Add(new SimpleSelectionBoxItem(30, "Chase Rainbow", "30", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_030.gif"));
                items.Add(new SimpleSelectionBoxItem(31, "Chase Flash", "31", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_031.gif"));
                items.Add(new SimpleSelectionBoxItem(32, "Chase Flash Rnd", "32", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_032.gif"));
                items.Add(new SimpleSelectionBoxItem(33, "Rainbow Runner", "33", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_033.gif"));
                items.Add(new SimpleSelectionBoxItem(34, "Colorful", "34", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_034.gif"));
                items.Add(new SimpleSelectionBoxItem(35, "Traffic Light", "35", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_035.gif"));
                items.Add(new SimpleSelectionBoxItem(36, "Sweep Random", "36", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_036.gif"));
                items.Add(new SimpleSelectionBoxItem(37, "Chase 2", "37", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_037.gif"));
                items.Add(new SimpleSelectionBoxItem(38, "Aurora", "38", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_038.gif"));
                items.Add(new SimpleSelectionBoxItem(39, "Stream", "39", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_039.gif"));
                items.Add(new SimpleSelectionBoxItem(40, "Scanner", "40", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_040.gif"));
                items.Add(new SimpleSelectionBoxItem(41, "Lighthouse", "41", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_041.gif"));
                items.Add(new SimpleSelectionBoxItem(42, "Fireworks", "42", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_042.gif"));
                items.Add(new SimpleSelectionBoxItem(43, "Rain", "43", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_043.gif"));
                items.Add(new SimpleSelectionBoxItem(44, "Tetrix", "44", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_044.gif"));
                items.Add(new SimpleSelectionBoxItem(45, "Fire Flicker", "45", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_045.gif"));
                items.Add(new SimpleSelectionBoxItem(46, "Gradient", "46", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_046.gif"));
                items.Add(new SimpleSelectionBoxItem(47, "Loading", "47", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_047.gif"));
                items.Add(new SimpleSelectionBoxItem(49, "Fairy", "49", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_049.gif"));
                items.Add(new SimpleSelectionBoxItem(50, "Two Dots", "50", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_050.gif"));
                items.Add(new SimpleSelectionBoxItem(51, "Fairytwinkle", "51", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_051.gif"));
                items.Add(new SimpleSelectionBoxItem(52, "Running Dual", "52", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_052.gif"));
                items.Add(new SimpleSelectionBoxItem(54, "Chase 3", "54", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_054.gif"));
                items.Add(new SimpleSelectionBoxItem(55, "Tri Wipe", "55", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_055.gif"));
                items.Add(new SimpleSelectionBoxItem(56, "Tri Fade", "56", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_056.gif"));
                items.Add(new SimpleSelectionBoxItem(57, "Lightning", "57", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_057.gif"));
                items.Add(new SimpleSelectionBoxItem(58, "ICU", "58", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_058.gif"));
                items.Add(new SimpleSelectionBoxItem(59, "Multi Comet", "59", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_059.gif"));
                items.Add(new SimpleSelectionBoxItem(60, "Scanner Dual", "60", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_060.gif"));
                items.Add(new SimpleSelectionBoxItem(61, "Stream 2", "61", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_061.gif"));
                items.Add(new SimpleSelectionBoxItem(62, "Oscillate", "62", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_062.gif"));
                items.Add(new SimpleSelectionBoxItem(63, "Pride 2015", "63", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_063.gif"));
                items.Add(new SimpleSelectionBoxItem(64, "Juggle", "64", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_064.gif"));
                items.Add(new SimpleSelectionBoxItem(65, "Palette", "65", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_065.gif"));
                items.Add(new SimpleSelectionBoxItem(66, "Fire 2012", "66", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_066.gif"));
                items.Add(new SimpleSelectionBoxItem(67, "Colorwaves", "67", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_067.gif"));
                items.Add(new SimpleSelectionBoxItem(68, "Bpm", "68", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_068.gif"));
                items.Add(new SimpleSelectionBoxItem(69, "Fill Noise", "69", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_069.gif"));
                items.Add(new SimpleSelectionBoxItem(70, "Noise 1", "70", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_070.gif"));
                items.Add(new SimpleSelectionBoxItem(71, "Noise 2", "71", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_071.gif"));
                items.Add(new SimpleSelectionBoxItem(72, "Noise 3", "72", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_072.gif"));
                items.Add(new SimpleSelectionBoxItem(73, "Noise 4", "73", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_073.gif"));
                items.Add(new SimpleSelectionBoxItem(74, "Colortwinkles", "74", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_074.gif"));
                items.Add(new SimpleSelectionBoxItem(75, "Lake", "75", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_075.gif"));
                items.Add(new SimpleSelectionBoxItem(76, "Meteor", "76", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_076.gif"));
                items.Add(new SimpleSelectionBoxItem(77, "Meteor Smooth", "77", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_077.gif"));
                items.Add(new SimpleSelectionBoxItem(78, "Railway", "78", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_078.gif"));
                items.Add(new SimpleSelectionBoxItem(79, "Ripple", "79", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_079.gif"));
                items.Add(new SimpleSelectionBoxItem(80, "Twinklefox", "80", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_080.gif"));
                items.Add(new SimpleSelectionBoxItem(81, "Twinklecat", "81", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_081.gif"));
                items.Add(new SimpleSelectionBoxItem(82, "Halloween Eyes", "82", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_082.gif"));
                items.Add(new SimpleSelectionBoxItem(83, "Solid Pattern", "83", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_083.gif"));
                items.Add(new SimpleSelectionBoxItem(84, "Solid Pattern Tri", "84", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_084.gif"));
                items.Add(new SimpleSelectionBoxItem(85, "Spots", "85", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_085.gif"));
                items.Add(new SimpleSelectionBoxItem(86, "Spots Fade", "86", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_086.gif"));
                items.Add(new SimpleSelectionBoxItem(87, "Glitter", "87", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_087.gif"));
                items.Add(new SimpleSelectionBoxItem(88, "Candle", "88", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_088.gif"));
                items.Add(new SimpleSelectionBoxItem(89, "Fireworks Starburst", "89", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_089.gif"));
                items.Add(new SimpleSelectionBoxItem(90, "Fireworks 1D", "90", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_090.gif"));
                items.Add(new SimpleSelectionBoxItem(91, "Bouncing Balls", "91", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_091.gif"));
                items.Add(new SimpleSelectionBoxItem(92, "Sinelon", "92", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_092.gif"));
                items.Add(new SimpleSelectionBoxItem(93, "Sinelon Dual", "93", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_093.gif"));
                items.Add(new SimpleSelectionBoxItem(94, "Sinelon Rainbow", "94", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_094.gif"));
                items.Add(new SimpleSelectionBoxItem(95, "Popcorn", "95", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_095.gif"));
                items.Add(new SimpleSelectionBoxItem(96, "Drip", "96", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_096.gif"));
                items.Add(new SimpleSelectionBoxItem(97, "Plasma", "97", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_097.gif"));
                items.Add(new SimpleSelectionBoxItem(98, "Percent", "98", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_098.gif"));
                items.Add(new SimpleSelectionBoxItem(99, "Ripple Rainbow", "99", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_099.gif"));
                items.Add(new SimpleSelectionBoxItem(100, "Heartbeat", "100", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_100.gif"));
                items.Add(new SimpleSelectionBoxItem(101, "Pacifica", "101", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_101.gif"));
                items.Add(new SimpleSelectionBoxItem(102, "Candle Multi", "102", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_102.gif"));
                items.Add(new SimpleSelectionBoxItem(103, "Solid Glitter", "103", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_103.gif"));
                items.Add(new SimpleSelectionBoxItem(104, "Sunrise", "104", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_104.gif"));
                items.Add(new SimpleSelectionBoxItem(105, "Phased", "105", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_105.gif"));
                items.Add(new SimpleSelectionBoxItem(106, "Twinkleup", "106", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_106.gif"));
                items.Add(new SimpleSelectionBoxItem(107, "Noise Pal", "107", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_107.gif"));
                items.Add(new SimpleSelectionBoxItem(108, "Sine", "108", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_108.gif"));
                items.Add(new SimpleSelectionBoxItem(109, "Phased Noise", "109", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_109.gif"));
                items.Add(new SimpleSelectionBoxItem(110, "Flow", "110", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_110.gif"));
                items.Add(new SimpleSelectionBoxItem(111, "Chunchun", "111", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_111.gif"));
                items.Add(new SimpleSelectionBoxItem(112, "Dancing Shadows", "112", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_112.gif"));
                items.Add(new SimpleSelectionBoxItem(113, "Washing Machine", "113", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_113.gif"));
                items.Add(new SimpleSelectionBoxItem(115, "Blends", "115", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_115.gif"));
                items.Add(new SimpleSelectionBoxItem(116, "TV Simulator", "116", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_116.gif"));
                items.Add(new SimpleSelectionBoxItem(117, "Dynamic Smooth", "117", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_117.gif"));
                items.Add(new SimpleSelectionBoxItem(118, "Spaceships", "118", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_118.gif"));
                items.Add(new SimpleSelectionBoxItem(119, "Crazy Bees", "119", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_119.gif"));
                items.Add(new SimpleSelectionBoxItem(120, "Ghost Rider", "120", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_120.gif"));
                items.Add(new SimpleSelectionBoxItem(121, "Blobs", "121", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_121.gif"));
                items.Add(new SimpleSelectionBoxItem(122, "Scrolling Text", "122", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_122.gif"));
                items.Add(new SimpleSelectionBoxItem(123, "Drift Rose", "123", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_123.gif"));
                items.Add(new SimpleSelectionBoxItem(124, "Distortion Waves", "124", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_124.gif"));
                items.Add(new SimpleSelectionBoxItem(125, "Soap", "125", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_125.gif"));
                items.Add(new SimpleSelectionBoxItem(126, "Octopus", "126", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_126.gif"));
                items.Add(new SimpleSelectionBoxItem(127, "Waving Cell", "127", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_127.gif"));
                items.Add(new SimpleSelectionBoxItem(128, "Pixels", "128", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_128.gif"));
                items.Add(new SimpleSelectionBoxItem(129, "Pixelwave", "129", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_129.gif"));
                items.Add(new SimpleSelectionBoxItem(130, "Juggles", "130", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_130.gif"));
                items.Add(new SimpleSelectionBoxItem(131, "Matripix", "131", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_131.gif"));
                items.Add(new SimpleSelectionBoxItem(132, "Gravimeter", "132", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_132.gif"));
                items.Add(new SimpleSelectionBoxItem(133, "Plasmoid", "133", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_133.gif"));
                items.Add(new SimpleSelectionBoxItem(134, "Puddles", "134", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_134.gif"));
                items.Add(new SimpleSelectionBoxItem(135, "Midnoise", "135", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_135.gif"));
                items.Add(new SimpleSelectionBoxItem(136, "Noisemeter", "136", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_136.gif"));
                items.Add(new SimpleSelectionBoxItem(137, "Freqwave", "137", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_137.gif"));
                items.Add(new SimpleSelectionBoxItem(138, "Freqmatrix", "138", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_138.gif"));
                items.Add(new SimpleSelectionBoxItem(139, "GEQ", "139", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_139.gif"));
                items.Add(new SimpleSelectionBoxItem(140, "Waterfall", "140", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_140.gif"));
                items.Add(new SimpleSelectionBoxItem(141, "Freqpixels", "141", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_141.gif"));
                items.Add(new SimpleSelectionBoxItem(143, "Noisefire", "143", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_143.gif"));
                items.Add(new SimpleSelectionBoxItem(144, "Puddlepeak", "144", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_144.gif"));
                items.Add(new SimpleSelectionBoxItem(145, "Noisemove", "145", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_145.gif"));
                items.Add(new SimpleSelectionBoxItem(146, "Noise2D", "146", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_146.gif"));
                items.Add(new SimpleSelectionBoxItem(147, "Perlin Move", "147", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_147.gif"));
                items.Add(new SimpleSelectionBoxItem(148, "Ripple Peak", "148", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_148.gif"));
                items.Add(new SimpleSelectionBoxItem(149, "Firenoise", "149", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_149.gif"));
                items.Add(new SimpleSelectionBoxItem(150, "Squared Swirl", "150", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_150.gif"));
                items.Add(new SimpleSelectionBoxItem(152, "DNA", "152", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_152.gif"));
                items.Add(new SimpleSelectionBoxItem(153, "Matrix", "153", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_153.gif"));
                items.Add(new SimpleSelectionBoxItem(154, "Metaballs", "154", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_154.gif"));
                items.Add(new SimpleSelectionBoxItem(155, "Freqmap", "155", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_155.gif"));
                items.Add(new SimpleSelectionBoxItem(156, "Gravcenter", "156", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_156.gif"));
                items.Add(new SimpleSelectionBoxItem(157, "Gravcentric", "157", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_157.gif"));
                items.Add(new SimpleSelectionBoxItem(158, "Gravfreq", "158", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_158.gif"));
                items.Add(new SimpleSelectionBoxItem(159, "DJ Light", "159", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_159.gif"));
                items.Add(new SimpleSelectionBoxItem(160, "Funky Plank", "160", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_160.gif"));
                items.Add(new SimpleSelectionBoxItem(162, "Pulser", "162", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_162.gif"));
                items.Add(new SimpleSelectionBoxItem(163, "Blurz", "163", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_163.gif"));
                items.Add(new SimpleSelectionBoxItem(164, "Drift", "164", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_164.gif"));
                items.Add(new SimpleSelectionBoxItem(165, "Waverly", "165", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_165.gif"));
                items.Add(new SimpleSelectionBoxItem(166, "Sun Radiation", "166", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_166.gif"));
                items.Add(new SimpleSelectionBoxItem(167, "Colored Bursts", "167", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_167.gif"));
                items.Add(new SimpleSelectionBoxItem(168, "Julia", "168", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_168.gif"));
                items.Add(new SimpleSelectionBoxItem(172, "Game Of Life", "172", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_172.gif"));
                items.Add(new SimpleSelectionBoxItem(173, "Tartan", "173", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_173.gif"));
                items.Add(new SimpleSelectionBoxItem(174, "Polar Lights", "174", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_174.gif"));
                items.Add(new SimpleSelectionBoxItem(175, "Swirl", "175", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_175.gif"));
                items.Add(new SimpleSelectionBoxItem(176, "Lissajous", "176", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_176.gif"));
                items.Add(new SimpleSelectionBoxItem(177, "Frizzles", "177", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_177.gif"));
                items.Add(new SimpleSelectionBoxItem(178, "Plasma Ball", "178", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_178.gif"));
                items.Add(new SimpleSelectionBoxItem(179, "Flow Stripe", "179", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_179.gif"));
                items.Add(new SimpleSelectionBoxItem(180, "Hiphotic", "180", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_180.gif"));
                items.Add(new SimpleSelectionBoxItem(181, "Sindots", "181", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_181.gif"));
                items.Add(new SimpleSelectionBoxItem(182, "DNA Spiral", "182", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_182.gif"));
                items.Add(new SimpleSelectionBoxItem(183, "Black Hole", "183", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_183.gif"));
                items.Add(new SimpleSelectionBoxItem(184, "Wavesins", "184", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_184.gif"));
                items.Add(new SimpleSelectionBoxItem(185, "Rocktaves", "185", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_185.gif"));
                items.Add(new SimpleSelectionBoxItem(186, "Akemi", "186", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", "https://raw.githubusercontent.com/scottrbailey/WLED-Utils/master/gifs/FX_186.gif"));

                                // New effects since WLED 16 (no preview GIFs available in WLED-Utils)
                                string[] newEffects =
                                [
                                    "PS Volcano", "PS Fire", "PS Fireworks", "PS Vortex", "PS Perlin", "PS Pit", "PS Box", "PS Attractor",
                                    "PS Impact", "PS Waterfall", "PS Spray", "PS GEQ", "PS Center GEQ", "PS Ghost Rider", "PS Blobs",
                                    "PS Drip", "PS Pinball", "PS Dancing Shadows", "PS Fireworks 1D", "PS Sparkler", "PS Hourglass",
                                    "PS 1D Spray", "PS Balance", "PS Chase", "PS Starburst", "PS 1D GEQ", "PS Fire 1D",
                                    "PS Sonic Stream", "PS Sonic Boom", "PS Springy", "PS Galaxy", "Color Clouds", "Slow Transition",
                                    "Analog Clock"
                                ];
                                for (int i = 0; i < newEffects.Length; i++)
                                {
                                    int id = 187 + i;
                                    string gif = id <= 219 ? $"https://kno.wled.ge/assets/images/content/effect_gifs/FX_{id}.gif" : "";
                                    items.Add(new SimpleSelectionBoxItem(id, newEffects[i], id.ToString(), false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "", gif));
                                }

                                return items;
            }
            catch (Exception) { return null!; }
        }

        public List<SimpleSelectionBoxItem> GetCustomEffectSelectionBoxList()
        {
            try
            {
                List<SimpleSelectionBoxItem> items =
                [
                    new SimpleSelectionBoxItem((int)LightCustomEffect.None, Android.App.Application.Context.GetString(Resource.String.EffectStop) ?? "Stop Effect", "stop",
                        image: Android.App.Application.Context.GetDrawable(Resource.Drawable.MediaStopCircle),
                        colorBackground: "#37474F", colorGradient: "#263238"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.RainbowCycle, "Rainbow Cycle", "rainbow",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescRainbow),
                        colorBackground: "#E53935", colorGradient: "#8E24AA"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.ColorBreathing, "Color Breathing", "breathing",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescBreathing),
                        colorBackground: "#5C6BC0", colorGradient: "#283593"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.CandleFlicker, "Candle Flicker", "candle",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescCandle),
                        colorBackground: "#FB8C00", colorGradient: "#BF360C"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.Sunset, "Sunset", "sunset",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescSunset),
                        colorBackground: "#FF7043", colorGradient: "#1A237E"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.OceanWave, "Ocean Wave", "ocean",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescOcean),
                        colorBackground: "#0288D1", colorGradient: "#00695C"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.NorthernLights, "Northern Lights", "aurora",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescAurora),
                        colorBackground: "#00897B", colorGradient: "#6A1B9A"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.Fireplace, "Fireplace", "fireplace",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescFireplace),
                        colorBackground: "#C62828", colorGradient: "#E65100"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.ColorJump, "Color Jump", "colorjump",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescColorJump),
                        colorBackground: "#D81B60", colorGradient: "#F57F17"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.StrobeSoft, "Strobe Soft", "strobe",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescStrobe),
                        colorBackground: "#546E7A", colorGradient: "#37474F"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.SunriseWakeUp, "Sunrise Wake-Up", "sunrise",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescSunrise),
                        colorBackground: "#FFB300", colorGradient: "#E64A19"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.ColorDrift, "Color Drift", "colordrift",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescColorDrift),
                        colorBackground: "#7B1FA2", colorGradient: "#1565C0"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.PulseSync, "Pulse Sync", "pulsesync",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescPulseSync),
                        colorBackground: "#00838F", colorGradient: "#00600F"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.Lava, "Lava", "lava",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescLava),
                        colorBackground: "#B71C1C", colorGradient: "#FF6F00"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.Fireflies, "Fireflies", "fireflies",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescFireflies),
                        colorBackground: "#F9A825", colorGradient: "#263238"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.Miami, "Miami", "miami",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescMiami),
                        colorBackground: "#FF80AB", colorGradient: "#4DD0E1"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.Synthwave, "Synthwave", "synthwave",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescSynthwave),
                        colorBackground: "#D500F9", colorGradient: "#00E5FF"),
                    new SimpleSelectionBoxItem((int)LightCustomEffect.SunsetBeach, "Sunset Beach", "sunsetbeach",
                        subTitle: Android.App.Application.Context.GetString(Resource.String.EffectDescSunsetBeach),
                        colorBackground: "#FF8F00", colorGradient: "#7E57C2"),
                ];
                return items;
            }
            catch (Exception) { return null!; }
        }

        public List<SimpleSelectionBoxItem> GetFontsSelectionBoxList(AppLayout.AppModeValue appMode)
        {
            try
            {
                List<SimpleSelectionBoxItem> items = new List<SimpleSelectionBoxItem>();

                items.Add(new SimpleSelectionBoxItem(0, "Standard", "", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", ""));
                items.Add(new SimpleSelectionBoxItem(1, "Roboto Regular", "robotoregular", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "robotoregular"));
                items.Add(new SimpleSelectionBoxItem(2, "Roboto Light", "robotolight", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "robotolight"));
                items.Add(new SimpleSelectionBoxItem(3, "Roboto Thin", "robotothin", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "robotothin"));
                items.Add(new SimpleSelectionBoxItem(4, "Akaya Kanadaka", "akayakanadaka", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "akayakanadaka"));
                items.Add(new SimpleSelectionBoxItem(5, "Aldrich", "aldrich", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "aldrich"));
                items.Add(new SimpleSelectionBoxItem(6, "Andika", "andika", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "andika"));
                items.Add(new SimpleSelectionBoxItem(7, "Anuphan", "anuphan", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "anuphan"));
                items.Add(new SimpleSelectionBoxItem(8, "Bonbon", "bonbon", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "bonbon"));
                items.Add(new SimpleSelectionBoxItem(9, "Brawler", "brawler", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "brawler"));
                items.Add(new SimpleSelectionBoxItem(10, "Carme", "carme", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "carme"));
                items.Add(new SimpleSelectionBoxItem(33, "Caveat", "caveat", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "caveat"));
                items.Add(new SimpleSelectionBoxItem(11, "Cutive Mono", "cutivemono", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "cutivemono"));
                items.Add(new SimpleSelectionBoxItem(12, "Dekko", "dekko", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "dekko"));
                items.Add(new SimpleSelectionBoxItem(13, "Didact Gothic", "didactgothic", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "didactgothic"));
                items.Add(new SimpleSelectionBoxItem(14, "Frank Ruhl Libre", "frankruhllibre", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "frankruhllibre"));
                items.Add(new SimpleSelectionBoxItem(15, "Griffy", "griffy", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "griffy"));
                items.Add(new SimpleSelectionBoxItem(16, "Gruppo", "gruppo", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "gruppo"));
                items.Add(new SimpleSelectionBoxItem(17, "Inconsolata", "inconsolata", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "inconsolata"));
                items.Add(new SimpleSelectionBoxItem(18, "Indie Flower", "indieflower", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "indieflower"));
                items.Add(new SimpleSelectionBoxItem(19, "Kumbh Sans", "kumbhsans", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "kumbhsans"));
                items.Add(new SimpleSelectionBoxItem(20, "Lexendexa", "lexendexa", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "lexendexa"));
                items.Add(new SimpleSelectionBoxItem(21, "Lora", "lora", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "lora"));
                items.Add(new SimpleSelectionBoxItem(22, "Merriweather", "merriweather", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "merriweather"));
                items.Add(new SimpleSelectionBoxItem(23, "Montserrat", "montserrat", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "montserrat"));
                items.Add(new SimpleSelectionBoxItem(24, "Montserrat Alternates", "montserratalternates", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "montserratalternates"));
                items.Add(new SimpleSelectionBoxItem(25, "Nanum Gothic", "nanumgothic", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "nanumgothic"));
                items.Add(new SimpleSelectionBoxItem(26, "Nanumpen Script", "nanumpenscript", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "nanumpenscript"));
                items.Add(new SimpleSelectionBoxItem(27, "Pavanam", "pavanam", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "pavanam"));
                items.Add(new SimpleSelectionBoxItem(28, "Playfair Display", "playfairdisplay", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "playfairdisplay"));
                items.Add(new SimpleSelectionBoxItem(29, "Poiretone", "poiretone", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "poiretone"));
                items.Add(new SimpleSelectionBoxItem(30, "Quicksand", "quicksand", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "quicksand"));
                items.Add(new SimpleSelectionBoxItem(31, "Rugeboogie", "rugeboogie", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "rugeboogie"));
                items.Add(new SimpleSelectionBoxItem(32, "Snippet", "snippet", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "snippet"));
                items.Add(new SimpleSelectionBoxItem(33, "Sofia Sans Condensed", "sofiasanscondensed", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "sofiasanscondensed"));
                items.Add(new SimpleSelectionBoxItem(34, "Specialelite", "specialelite", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "specialelite"));
                items.Add(new SimpleSelectionBoxItem(35, "Work Sans", "worksans", false, null, "", "", "", AppLayout.AppBackgroundStyle.singlecolor, "", "worksans"));


                string currentKey = "singlecolor";
                if (appMode == AppModeValue.light)
                {
                    currentKey = AppLayout.storageUserSettings!.Get("LayoutFontLight", "");
                }
                else
                {
                    currentKey = AppLayout.storageUserSettings!.Get("LayoutFontDark", "");
                }
                foreach (SimpleSelectionBoxItem myItem in items)
                {
                    if (myItem.Key == currentKey) { myItem.Selected = true; break; }
                }

                return items;
            }
            catch (Exception) { return null!; }
        }

        public List<SimpleSelectionBoxItem> GetFontColorsSelectionBoxList(AppLayout.AppModeValue appMode)
        {
            try
            {
                List<SimpleSelectionBoxItem> items = new List<SimpleSelectionBoxItem>();

                if (appMode == AppModeValue.light)
                {
                    items.Add(new SimpleSelectionBoxItem(1, "Black 100", "black100", false, null, "", "#121212", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(2, "Black 90", "black90", false, null, "", "#222222", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(3, "Black 80", "black80", false, null, "", "#323232", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(4, "Black 70", "black70", false, null, "", "#424242", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(5, "Black 60", "black60", false, null, "", "#525252", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(6, "Black 50", "black50", false, null, "", "#626262", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(7, "Black 40", "black40", false, null, "", "#727272", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                    items.Add(new SimpleSelectionBoxItem(8, "Black 30", "black30", false, null, "", "#828282", "", AppLayout.AppBackgroundStyle.singlecolor, "#ffffff"));
                }
                else
                {
                    items.Add(new SimpleSelectionBoxItem(9, "White 100", "white100", false, null, "", "#f7f7f7", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(10, "White 90", "white90", false, null, "", "#f2f2f2", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(11, "White 80", "white80", false, null, "", "#ededed", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(12, "White 70", "white70", false, null, "", "#e8e8e8", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(13, "White 60", "white60", false, null, "", "#e3e3e3", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(14, "White 50", "white50", false, null, "", "#dedede", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(15, "White 40", "white40", false, null, "", "#d9d9d9", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                    items.Add(new SimpleSelectionBoxItem(16, "White 30", "white30", false, null, "", "#d4d4d4", "", AppLayout.AppBackgroundStyle.singlecolor, "#000000"));
                }

                string currentKey = "black80";
                if (appMode == AppModeValue.light)
                {
                    if (AppLayout.storageUserSettings is not null)
                        currentKey = AppLayout.storageUserSettings.Get("LayoutFontColorLight", "black80");
                }
                else
                {
                    if (AppLayout.storageUserSettings is not null)
                        currentKey = AppLayout.storageUserSettings.Get("LayoutFontColorDark", "white100");
                }
                foreach (SimpleSelectionBoxItem myItem in items)
                {
                    if (myItem.Key == currentKey) { myItem.Selected = true; break; }
                }

                    return items;
                }
                catch (Exception) { return null!; }
        }
    }
}
