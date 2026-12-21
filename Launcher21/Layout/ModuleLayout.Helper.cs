using System.Collections.Frozen;

namespace Launcher21;

public class ModuleMargin(int top, int right, int bottom, int left)
{
    public int Top { get; set; } = top;
    public int Right { get; set; } = right;
    public int Bottom { get; set; } = bottom;
    public int Left { get; set; } = left;
}
public class ModuleParentPageInfo(int pageID, int moduleID, int pageStyle, int pageModuleNum)
{
    public int PageID { get; set; } = pageID;
    public int ModuleID { get; set; } = moduleID;
    public int PageStyle { get; set; } = pageStyle;
    public int PageModuleNum { get; set; } = pageModuleNum;
}
internal static class ModuleLayoutHelper
{
    private static readonly FrozenDictionary<(int PageStyle, int Container, bool IsPortrait), MarginMultiplier> MarginConfigs =
        new Dictionary<(int, int, bool), MarginMultiplier>
        {
            // Portrait configurations
            [(1, 1, true)] = new(1, 1, 1, 1),
            
            [(2, 1, true)] = new(1, 1, 0, 1),
            [(2, 2, true)] = new(0, 1, 1, 1),
            
            [(3, 1, true)] = new(1, 1, 0, 1),
            [(3, 2, true)] = new(0, 1, 1, 1),
            [(3, 3, true)] = new(0, 1, 1, 1),
            
            [(4, 1, true)] = new(1, 1, 0, 1),
            [(4, 2, true)] = new(0, 0, 1, 1),
            [(4, 3, true)] = new(0, 1, 1, 0),
            
            [(5, 1, true)] = new(1, 0, 0, 1),
            [(5, 2, true)] = new(1, 1, 0, 0),
            [(5, 3, true)] = new(0, 1, 1, 1),
            
            [(6, 1, true)] = new(1, 1, 0, 1),
            [(6, 2, true)] = new(0, 1, 1, 1),
            [(6, 3, true)] = new(0, 1, 1, 1),
            
            [(7, 1, true)] = new(1, 1, 0, 1),
            [(7, 2, true)] = new(0, 1, 1, 1),
            [(7, 3, true)] = new(0, 1, 1, 1),
            
            [(8, 1, true)] = new(1, 0, 0, 1),
            [(8, 2, true)] = new(1, 1, 0, 0),
            [(8, 3, true)] = new(0, 0, 1, 1),
            [(8, 4, true)] = new(0, 1, 1, 0),
            
            [(9, 1, true)] = new(1, 1, 0, 1),
            [(9, 2, true)] = new(0, 1, 0, 1),
            [(9, 3, true)] = new(0, 1, 0, 1),
            [(9, 4, true)] = new(0, 1, 1, 1),
            
            [(10, 1, true)] = new(1, 1, 0, 1),
            [(10, 2, true)] = new(0, 0, 0, 1),
            [(10, 3, true)] = new(0, 1, 0, 0),
            [(10, 4, true)] = new(0, 1, 1, 1),
            
            [(11, 1, true)] = new(1, 0, 0, 1),
            [(11, 2, true)] = new(1, 1, 0, 0),
            [(11, 3, true)] = new(0, 1, 0, 1),
            [(11, 4, true)] = new(0, 1, 1, 1),
            
            [(12, 1, true)] = new(1, 1, 0, 1),
            [(12, 2, true)] = new(0, 1, 0, 1),
            [(12, 3, true)] = new(0, 0, 1, 1),
            [(12, 4, true)] = new(0, 1, 1, 0),
            
            [(13, 1, true)] = new(1, 1, 0, 1),
            [(13, 2, true)] = new(0, 0, 0, 1),
            [(13, 3, true)] = new(0, 1, 0, 0),
            [(13, 4, true)] = new(0, 1, 0, 1),
            [(13, 5, true)] = new(0, 1, 1, 1),
            
            [(14, 1, true)] = new(1, 1, 0, 1),
            [(14, 2, true)] = new(0, 1, 0, 1),
            [(14, 3, true)] = new(0, 0, 0, 1),
            [(14, 4, true)] = new(0, 1, 0, 0),
            [(14, 5, true)] = new(0, 1, 1, 1),
            
            [(15, 1, true)] = new(1, 1, 0, 1),
            [(15, 2, true)] = new(0, 0, 0, 1),
            [(15, 3, true)] = new(0, 1, 0, 0),
            [(15, 4, true)] = new(0, 0, 1, 1),
            [(15, 5, true)] = new(0, 1, 1, 0),
            
            [(16, 1, true)] = new(1, 0, 0, 1),
            [(16, 2, true)] = new(1, 1, 0, 0),
            [(16, 3, true)] = new(1, 0, 0, 1),
            [(16, 4, true)] = new(1, 1, 0, 0),
            [(16, 5, true)] = new(0, 1, 1, 1),
            
            [(17, 1, true)] = new(1, 0, 0, 1),
            [(17, 2, true)] = new(1, 1, 0, 0),
            [(17, 3, true)] = new(0, 1, 0, 1),
            [(17, 4, true)] = new(0, 0, 1, 1),
            [(17, 5, true)] = new(0, 1, 1, 0),
            
            // Landscape configurations
            [(1, 1, false)] = new(1, 1, 1, 1),
            
            [(2, 1, false)] = new(1, 0, 1, 1),
            [(2, 2, false)] = new(1, 1, 1, 0),
            
            [(3, 1, false)] = new(1, 0, 1, 1),
            [(3, 2, false)] = new(1, 0, 1, 0),
            [(3, 3, false)] = new(1, 1, 1, 0),
            
            [(4, 1, false)] = new(1, 0, 1, 1),
            [(4, 2, false)] = new(1, 1, 0, 0),
            [(4, 3, false)] = new(0, 1, 1, 0),
            
            [(5, 1, false)] = new(1, 0, 0, 1),
            [(5, 2, false)] = new(0, 0, 1, 1),
            [(5, 3, false)] = new(1, 1, 1, 0),
            
            [(6, 1, false)] = new(1, 0, 1, 1),
            [(6, 2, false)] = new(1, 0, 1, 0),
            [(6, 3, false)] = new(1, 1, 1, 0),
            
            [(7, 1, false)] = new(1, 0, 1, 1),
            [(7, 2, false)] = new(1, 0, 1, 0),
            [(7, 3, false)] = new(1, 1, 1, 0),
            
            [(8, 1, false)] = new(1, 0, 0, 1),
            [(8, 2, false)] = new(0, 0, 1, 1),
            [(8, 3, false)] = new(1, 1, 0, 0),
            [(8, 4, false)] = new(0, 1, 1, 0),
            
            [(9, 1, false)] = new(1, 0, 1, 1),
            [(9, 2, false)] = new(1, 0, 1, 0),
            [(9, 3, false)] = new(1, 0, 1, 0),
            [(9, 4, false)] = new(1, 1, 1, 0),
            
            [(10, 1, false)] = new(1, 0, 1, 1),
            [(10, 2, false)] = new(1, 0, 0, 0),
            [(10, 3, false)] = new(0, 0, 1, 0),
            [(10, 4, false)] = new(1, 1, 1, 0),
            
            [(11, 1, false)] = new(1, 0, 0, 1),
            [(11, 2, false)] = new(0, 0, 1, 1),
            [(11, 3, false)] = new(1, 0, 1, 0),
            [(11, 4, false)] = new(1, 1, 1, 0),
            
            [(12, 1, false)] = new(1, 0, 1, 1),
            [(12, 2, false)] = new(1, 0, 1, 0),
            [(12, 3, false)] = new(1, 1, 0, 0),
            [(12, 4, false)] = new(0, 1, 1, 0),
            
            [(13, 1, false)] = new(1, 0, 1, 1),
            [(13, 2, false)] = new(1, 0, 0, 0),
            [(13, 3, false)] = new(0, 0, 1, 0),
            [(13, 4, false)] = new(1, 0, 1, 0),
            [(13, 5, false)] = new(1, 1, 1, 0),
            
            [(14, 1, false)] = new(1, 0, 1, 1),
            [(14, 2, false)] = new(1, 0, 1, 0),
            [(14, 3, false)] = new(1, 0, 0, 0),
            [(14, 4, false)] = new(0, 0, 1, 0),
            [(14, 5, false)] = new(1, 1, 1, 0),
            
            [(15, 1, false)] = new(1, 0, 1, 1),
            [(15, 2, false)] = new(1, 0, 0, 0),
            [(15, 3, false)] = new(0, 0, 1, 0),
            [(15, 4, false)] = new(1, 1, 0, 0),
            [(15, 5, false)] = new(0, 1, 1, 0),
            
            [(16, 1, false)] = new(1, 0, 0, 1),
            [(16, 2, false)] = new(0, 0, 1, 1),
            [(16, 3, false)] = new(1, 0, 0, 0),
            [(16, 4, false)] = new(0, 0, 1, 0),
            [(16, 5, false)] = new(1, 1, 1, 0),
            
            [(17, 1, false)] = new(1, 0, 0, 1),
            [(17, 2, false)] = new(0, 0, 1, 1),
            [(17, 3, false)] = new(1, 0, 1, 0),
            [(17, 4, false)] = new(1, 1, 0, 0),
            [(17, 5, false)] = new(0, 1, 1, 0),
        }.ToFrozenDictionary();

    public static ModuleMargin GetModuleMargins(int pageStyle, int containerNumber)
    {
        try
        {
            int margin = AppLayout.AppStyle!.ModuleMargin;
            int halfMargin = margin / 2;
            bool isPortrait = AppLayout.AppSize!.Orientation == Android.Content.Res.Orientation.Portrait;

            if (MarginConfigs.TryGetValue((pageStyle, containerNumber, isPortrait), out var multiplier))
            {
                return new ModuleMargin(
                    multiplier.Top == 1 ? margin : halfMargin,
                    multiplier.Right == 1 ? margin : halfMargin,
                    multiplier.Bottom == 1 ? margin : halfMargin,
                    multiplier.Left == 1 ? margin : halfMargin);
            }

            return new ModuleMargin(margin, margin, margin, margin);
        }
        catch
        {
            int fallbackMargin = AppLayout.AppStyle!.ModuleMargin;
            return new ModuleMargin(fallbackMargin, fallbackMargin, fallbackMargin, fallbackMargin);
        }
    }

    private readonly record struct MarginMultiplier(int Top, int Right, int Bottom, int Left);
}
