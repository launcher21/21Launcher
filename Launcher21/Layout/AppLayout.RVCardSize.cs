namespace Launcher21;

/// <summary>
/// Defines how the card height is calculated relative to the card width.
/// </summary>
public enum CardType
{
    /// <summary>Cards maintain a square aspect ratio (height ≈ width).</summary>
    Square,
    /// <summary>Number of fully-fitting rows is chosen so the resulting card height is as close to the card width (square) as possible.</summary>
    NearSquare,
    /// <summary>Card height is based on the optimal card size, independent of width.</summary>
    Standard,
    /// <summary>Cards are wider than tall (height ≈ half the width).</summary>
    Wide
}

/// <summary>
/// Calculates optimal card dimensions and grid layout based on available space and card style.
/// </summary>
public class CardSize
{
    private const int MinimumSizeThreshold = 5;
    private const int DefaultFallbackSize = 2;
    private const int SmallCardThreshold = 10;
    private const int ItemDecorationSize = 1;

    /// <summary>
    /// Returns the total vertical space consumed by item decorations for the given number of rows.
    /// RecyclerViewMatrixItemDecoration adds Top to first row + Bottom to every row.
    /// </summary>
    private static int GetDecorationOverhead(int rows)
        => ItemDecorationSize * (rows + 1);

    public int CardButtonSizeDivisor { get; set; } = 5;

    private readonly double _cardSizeScale = 1.0;

    public enum CardSizeValue 
    { 
        VerySmall, 
        Small, 
        Medium, 
        Large, 
        VeryLarge, 
        ExtraLarge, 
        PhotoVerySmall, 
        PhotoSmall, 
        PhotoMedium, 
        PhotoLarge, 
        PhotoVeryLarge, 
        PhotoExtraLarge 
    }

    public int CardWidth { get; set; } = 200;
    public int CardHeight { get; set; } = 200;
    public int CardsPerRow { get; set; } = 1;
    public int CardsPerCol { get; set; } = 1;
    public int CardButtonSize { get; set; } = 50;
    /// <summary>
    /// Size of the favorite button: follows CardButtonSize but is limited to 50% of the FAB size.
    /// Other card buttons (power, selection, status, controller) keep using CardButtonSize.
    /// </summary>
    public int FavoriteButtonSize
    {
        get
        {
            int max = (int)((AppLayout.AppStyle?.FAButtonSize ?? 0) * 0.5);
            return max > 0 ? Math.Min(CardButtonSize, max) : CardButtonSize;
        }
    }
    public int HeightRequired { get; set; } = 50;

    public CardSize()
    {
        var size = new Android.Util.Size(AppLayout.AppSize!.Width, AppLayout.AppSize.Height);
        CalculateValues(size, 20);
    }

    public CardSize(
        Android.Util.Size availableSize, 
        int maxNumCards, 
        int cardStyleNumber = 3, 
        bool resizeAllowed = false, 
        int minItemsPerRow = 1, 
        int minItemsPerCol = 1, 
        int maxItemsPerRow = 100, 
        Android.Util.Size? fixedCardMatrix = null, 
        CardType cardType = CardType.Square,
        int cardButtonSizeDivisor = 5,
        double cardSizeScale = 1.0)
    {
        CardButtonSizeDivisor = cardButtonSizeDivisor;
        _cardSizeScale = cardSizeScale;
        availableSize = EnsureMinimumSize(availableSize);
        CardSizeValue cardStyle = GetSizeValue(cardStyleNumber);
        CalculateValues(availableSize, maxNumCards, cardStyle, resizeAllowed, 
            minItemsPerRow, minItemsPerCol, maxItemsPerRow, fixedCardMatrix, cardType);
    }

    private static Android.Util.Size EnsureMinimumSize(Android.Util.Size size)
    {
        int width = size.Width < MinimumSizeThreshold 
            ? AppLayout.AppSize!.Width / DefaultFallbackSize 
            : size.Width;
        int height = size.Height < MinimumSizeThreshold 
            ? AppLayout.AppSize!.Height / DefaultFallbackSize 
            : size.Height;
        
        return new Android.Util.Size(width, height);
    }

    private void CalculateValues(
        Android.Util.Size availableSize, 
        int numCards, 
        CardSizeValue cardStyle = CardSizeValue.Medium, 
        bool resizeAllowed = false, 
        int minItemsPerRow = 1, 
        int minItemsPerCol = 1, 
        int maxItemsPerRow = 100, 
        Android.Util.Size? fixedCardMatrix = null, 
        CardType cardType = CardType.Square)
    {
        if (resizeAllowed && numCards == 1)
        {
            SetSingleCardLayout(availableSize.Width, availableSize.Height);
            return;
        }

        if (fixedCardMatrix is not null)
        {
            ApplyFixedCardMatrix(fixedCardMatrix, availableSize.Width, availableSize.Height, 
                minItemsPerRow, minItemsPerCol);
            return;
        }

        CalculateDynamicLayout(availableSize.Width, availableSize.Height, numCards, cardStyle, 
            resizeAllowed, minItemsPerRow, minItemsPerCol, maxItemsPerRow, cardType);
    }

    private void SetSingleCardLayout(int width, int height)
    {
        CardsPerRow = 1;
        CardsPerCol = 1;
        CardWidth = width;
        CardHeight = height;
        UpdateCardButtonSize(0);
    }

    private void ApplyFixedCardMatrix(Android.Util.Size matrix, int availableWidth, int availableHeight, 
        int minItemsPerRow, int minItemsPerCol)
    {
        CardsPerRow = Math.Max(matrix.Width, minItemsPerRow);
        CardWidth = availableWidth / CardsPerRow;
        CardsPerCol = Math.Max(matrix.Height, minItemsPerCol);
        CardHeight = (availableHeight - GetDecorationOverhead(CardsPerCol)) / CardsPerCol;
        UpdateCardButtonSize(0);
    }

    private void CalculateDynamicLayout(int availableWidth, int availableHeight, int numCards, 
        CardSizeValue cardStyle, bool resizeAllowed, int minItemsPerRow, int minItemsPerCol, 
        int maxItemsPerRow, CardType cardType)
    {
        int optimalCardSize = (int)(GetOptimalCardSize(cardStyle, maxItemsPerRow == 1) * _cardSizeScale);
        CardButtonSize = optimalCardSize / CardButtonSizeDivisor;

        if (resizeAllowed && numCards < SmallCardThreshold && maxItemsPerRow != 1)
        {
            ApplyResizedLayout(availableWidth, availableHeight, numCards,
                minItemsPerRow, minItemsPerCol, maxItemsPerRow);
        }
        else if (maxItemsPerRow == 1)
        {
            ApplySingleColumnLayout(availableWidth, availableHeight, optimalCardSize, minItemsPerCol);
        }
        else
        {
            ApplyStandardLayout(availableWidth, availableHeight, numCards, optimalCardSize, 
                minItemsPerRow, minItemsPerCol, maxItemsPerRow, cardType, resizeAllowed);
        }

        UpdateCardButtonSize(optimalCardSize);
    }

    private void ApplyResizedLayout(int availableWidth, int availableHeight, int numCards, 
        int minItemsPerRow, int minItemsPerCol, int maxItemsPerRow)
    {
        bool isLandscape = availableWidth > availableHeight;
        var (optimalRows, optimalCols) = GetOptimalMatrixForCards(numCards, isLandscape);

        CardsPerRow = Math.Clamp(optimalRows, minItemsPerRow, maxItemsPerRow);
        CardWidth = availableWidth / CardsPerRow;
        CardsPerCol = Math.Max(optimalCols, minItemsPerCol);
        CardHeight = (availableHeight - GetDecorationOverhead(CardsPerCol)) / CardsPerCol;
    }

    private void ApplySingleColumnLayout(int availableWidth, int availableHeight, 
        int optimalCardSize, int minItemsPerCol)
    {
        CardsPerRow = 1;
        CardWidth = availableWidth;
        CardsPerCol = Math.Max(availableHeight / optimalCardSize, minItemsPerCol);
        CardHeight = (availableHeight - GetDecorationOverhead(CardsPerCol)) / CardsPerCol;
    }

    private void ApplyStandardLayout(int availableWidth, int availableHeight, int numCards, 
        int optimalCardSize, int minItemsPerRow, int minItemsPerCol, int maxItemsPerRow, 
        CardType cardType, bool resizeAllowed)
    {
        CardsPerRow = Math.Clamp(availableWidth / optimalCardSize, minItemsPerRow, maxItemsPerRow);
        CardWidth = availableWidth / CardsPerRow;

        CardsPerCol = cardType switch
        {
            CardType.Square     => (int)Math.Ceiling((double)availableHeight / CardWidth),
            CardType.NearSquare => CalculateNearSquareRows(availableHeight, CardWidth),
            CardType.Wide       => (int)Math.Ceiling(4.0 * availableHeight / CardWidth),
            _                   => availableHeight / optimalCardSize   // Standard
        };

        CardsPerCol = Math.Max(CardsPerCol, minItemsPerCol);

        int totalCapacity = CardsPerRow * CardsPerCol;
        int usableHeight = availableHeight - GetDecorationOverhead(CardsPerCol);
        CardHeight = totalCapacity > numCards
            ? (usableHeight - CardsPerCol) / CardsPerCol
            : usableHeight / CardsPerCol;

        if (resizeAllowed && totalCapacity > numCards)
        {
            OptimizeGridForExactCount(availableWidth, availableHeight, numCards, 
                minItemsPerRow, minItemsPerCol);
        }

        HeightRequired = CardsPerCol * CardHeight + GetDecorationOverhead(CardsPerCol);
    }

    /// <summary>
    /// Determines the number of fully-fitting rows whose resulting height (after subtracting
    /// the decoration overhead between tiles) is as close as possible to a square cell.
    /// </summary>
    private static int CalculateNearSquareRows(int availableHeight, int cardWidth)
    {
        int estimatedRows = Math.Max(1, (int)Math.Round((double)availableHeight / cardWidth, MidpointRounding.AwayFromZero));
        int usableHeight = availableHeight - GetDecorationOverhead(estimatedRows);
        return Math.Max(1, (int)Math.Round((double)usableHeight / cardWidth, MidpointRounding.AwayFromZero));
    }

    private void OptimizeGridForExactCount(int availableWidth, int availableHeight, int numCards, 
        int minItemsPerRow, int minItemsPerCol)
    {
        // Find the smallest grid that can fit numCards
        int bestRows = CardsPerRow;
        int bestCols = CardsPerCol;
        
        // Start from 1x1 and incrementally find optimal dimensions
        for (int cols = minItemsPerCol; cols <= CardsPerCol; cols++)
        {
            int requiredRows = (int)Math.Ceiling((double)numCards / cols);
            if (requiredRows >= minItemsPerRow && requiredRows <= CardsPerRow)
            {
                bestRows = requiredRows;
                bestCols = cols;
                break;
            }
        }

        CardsPerRow = bestRows;
        CardWidth = availableWidth / CardsPerRow;
        CardsPerCol = bestCols;
        CardHeight = (availableHeight - GetDecorationOverhead(CardsPerCol)) / CardsPerCol;
    }

    private void UpdateCardButtonSize(int optimalCardSize)
    {
        int smallerDimension = Math.Min(CardWidth, CardHeight);

        // Button size is derived from the final card size (after fitting to the screen).
        CardButtonSize = smallerDimension / CardButtonSizeDivisor;
    }

    private static (int rows, int cols) GetOptimalMatrixForCards(int numCards, bool isLandscape) 
        => numCards switch
        {
            1 => (1, 1),
            2 => isLandscape ? (2, 1) : (1, 2),
            3 => isLandscape ? (3, 1) : (1, 3),
            4 => (2, 2),
            5 or 6 => isLandscape ? (3, 2) : (2, 3),
            7 or 8 => isLandscape ? (4, 2) : (2, 4),
            9 => (3, 3),
            _ => (1, 1)
        };

    public static CardSizeValue GetSizeValue(int valueNum) => valueNum switch
    {
        1 => CardSizeValue.VerySmall,
        2 => CardSizeValue.Small,
        3 => CardSizeValue.Medium,
        4 => CardSizeValue.Large,
        5 => CardSizeValue.VeryLarge,
        6 => CardSizeValue.ExtraLarge,
        10 => CardSizeValue.PhotoVerySmall,
        20 => CardSizeValue.PhotoSmall,
        30 => CardSizeValue.PhotoMedium,
        40 => CardSizeValue.PhotoLarge,
        50 => CardSizeValue.PhotoVeryLarge,
        60 => CardSizeValue.PhotoExtraLarge,
        _ => CardSizeValue.PhotoMedium
    };

    private static int GetOptimalCardSize(CardSizeValue cardStyle, bool singleColumn)
    {
        int baseSize = AppLayout.AppSize!.LayoutBaseSize;
        bool isTablet = AppLayout.AppSize.IsTablet;

        return cardStyle switch
        {
            CardSizeValue.VerySmall => CalculateSizeMultiplier(baseSize, singleColumn, isTablet, 3, 4, 5),
            CardSizeValue.Small => CalculateSizeMultiplier(baseSize, singleColumn, isTablet, 5, 6, 7, 4),
            CardSizeValue.Medium => CalculateSizeMultiplier(baseSize, singleColumn, isTablet, 7, 8, 9, 6),
            CardSizeValue.Large => CalculateSizeMultiplier(baseSize, singleColumn, isTablet, 9, 10, 11, 8),
            CardSizeValue.VeryLarge => CalculateSizeMultiplier(baseSize, singleColumn, isTablet, 11, 12, 13, 10),
            CardSizeValue.ExtraLarge =>  CalculateSizeMultiplier(baseSize, singleColumn, isTablet, 15, 16, 15, 14),
            
            CardSizeValue.PhotoVerySmall => baseSize * (isTablet ? 9 : 8),
            CardSizeValue.PhotoSmall => baseSize * (isTablet ? 11 : 10),
            CardSizeValue.PhotoMedium => baseSize * (isTablet ? 13 : 12),
            CardSizeValue.PhotoLarge => baseSize * (isTablet ? 15 : 14),
            CardSizeValue.PhotoVeryLarge => baseSize * (isTablet ? 17 : 16),
            CardSizeValue.PhotoExtraLarge => baseSize * (isTablet ? 22 : 20),
            
            _ => baseSize * (isTablet ? 9 : 8)
        };
    }

    private static int CalculateSizeMultiplier(
        int baseSize, 
        bool singleColumn, 
        bool isTablet, 
        int singleColPhone,
        int multiColPhone,
        int multiColTablet,
        int singleColTablet = 0)
    {
        if (singleColumn)
        {
            int singleTablet = singleColTablet > 0 ? singleColTablet : singleColPhone;
            return baseSize * (isTablet ? singleTablet : singleColPhone);
        }
        
        return baseSize * (isTablet ? multiColTablet : multiColPhone);
    }
}
