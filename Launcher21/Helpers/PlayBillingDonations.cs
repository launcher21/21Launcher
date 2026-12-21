#if !WITHOUT_GOOGLE
using Android.App;
using Android.BillingClient.Api;
using Android.OS;

namespace Launcher21;

/// <summary>
/// Freiwillige Spenden über Google Play Billing (Verbrauchsprodukte, mehrfach kaufbar).
/// Die Produkt-IDs müssen in der Play Console als "Einmalige Produkte" angelegt sein.
/// </summary>
public sealed class PlayBillingDonations : Java.Lang.Object, IPurchasesUpdatedListener, IBillingClientStateListener
{
    public static readonly string[] ProductIds = ["donation_2", "donation_5", "donation_10"];

    private readonly Activity _activity;
    private readonly Handler _mainHandler = new(Looper.MainLooper!);
    private readonly Dictionary<string, ProductDetails> _products = new(StringComparer.Ordinal);
    private BillingClient? _client;
    private bool _disposed;

    /// <summary>Produkt-ID → formatierter Preis (z. B. "2,00 €"), in der Reihenfolge von <see cref="ProductIds"/>.</summary>
    public event Action<IReadOnlyList<(string ProductId, string Price)>>? ProductsLoaded;
    public event Action? Unavailable;
    public event Action? DonationCompleted;
    public event Action? DonationPending;
    public event Action? DonationFailed;

    public PlayBillingDonations(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        _activity = activity;
    }

    public void Connect()
    {
        try
        {
            _client = BillingClient.NewBuilder(_activity)
                .SetListener(this)
                .EnablePendingPurchases(PendingPurchasesParams.NewBuilder().EnableOneTimeProducts().Build())
                .Build();
            _client.StartConnection(this);
        }
        catch (Exception ex)
        {
            global::Launcher21.AppLog.Swallowed(ex);
            Post(() => Unavailable?.Invoke());
        }
    }

    public bool Donate(string productId)
    {
        try
        {
            if (_client is null || !_client.IsReady || !_products.TryGetValue(productId, out var details))
                return false;

            var productParams = BillingFlowParams.ProductDetailsParams.NewBuilder()
                .SetProductDetails(details)
                .Build();
            var flowParams = BillingFlowParams.NewBuilder()
                .SetProductDetailsParamsList([productParams])
                .Build();

            var result = _client.LaunchBillingFlow(_activity, flowParams);
            return result.ResponseCode == BillingResponseCode.Ok;
        }
        catch (Exception ex)
        {
            global::Launcher21.AppLog.Swallowed(ex);
            return false;
        }
    }

    public void OnBillingSetupFinished(BillingResult result)
    {
        if (_disposed) return;

        if (result.ResponseCode != BillingResponseCode.Ok)
        {
            Post(() => Unavailable?.Invoke());
            return;
        }

        QueryProducts();
        ConsumeOpenPurchases();
    }

    public void OnBillingServiceDisconnected()
    {
        // Verbindung wird beim nächsten Öffnen des Dialogs neu aufgebaut.
    }

    public void OnPurchasesUpdated(BillingResult result, IList<Purchase>? purchases)
    {
        if (_disposed) return;

        if (result.ResponseCode == BillingResponseCode.Ok && purchases is not null)
            HandlePurchases(purchases);
        else if (result.ResponseCode != BillingResponseCode.UserCancelled)
            Post(() => DonationFailed?.Invoke());
    }

    private void QueryProducts()
    {
        var productList = ProductIds
            .Select(id => QueryProductDetailsParams.Product.NewBuilder()
                .SetProductId(id)
                .SetProductType(BillingClient.ProductType.Inapp)
                .Build())
            .ToList();

        var queryParams = QueryProductDetailsParams.NewBuilder()
            .SetProductList(productList)
            .Build();

        _client?.QueryProductDetails(queryParams, new ProductDetailsListener((result, details) =>
        {
            if (_disposed) return;

            var list = details?.ProductDetailsList;
            if (result.ResponseCode != BillingResponseCode.Ok || list is null || list.Count == 0)
            {
                Post(() => Unavailable?.Invoke());
                return;
            }

            lock (_products)
            {
                _products.Clear();
                foreach (var product in list)
                    _products[product.ProductId] = product;
            }

            var loaded = new List<(string ProductId, string Price)>();
            foreach (string id in ProductIds)
            {
                if (_products.TryGetValue(id, out var product)
                    && product.GetOneTimePurchaseOfferDetails()?.FormattedPrice is { Length: > 0 } price)
                    loaded.Add((id, price));
            }

            Post(() =>
            {
                if (loaded.Count == 0) Unavailable?.Invoke();
                else ProductsLoaded?.Invoke(loaded);
            });
        }));
    }

    /// <summary>
    /// Spenden, die z. B. durch einen App-Abbruch noch nicht verbraucht wurden, nachträglich verbrauchen,
    /// damit sie erneut gekauft werden können.
    /// </summary>
    private void ConsumeOpenPurchases()
    {
        var queryParams = QueryPurchasesParams.NewBuilder()
            .SetProductType(BillingClient.ProductType.Inapp)
            .Build();

        _client?.QueryPurchases(queryParams, new PurchasesResponseListener((result, purchases) =>
        {
            if (_disposed) return;
            if (result.ResponseCode == BillingResponseCode.Ok && purchases is not null)
                HandlePurchases(purchases, notify: false);
        }));
    }

    private void HandlePurchases(IList<Purchase> purchases, bool notify = true)
    {
        foreach (var purchase in purchases)
        {
            if (purchase.PurchaseState == PurchaseState.Purchased)
            {
                var consumeParams = ConsumeParams.NewBuilder()
                    .SetPurchaseToken(purchase.PurchaseToken)
                    .Build();

                _client?.Consume(consumeParams, new ConsumeListener((result, _) =>
                {
                    if (_disposed || !notify) return;
                    Post(() =>
                    {
                        if (result.ResponseCode == BillingResponseCode.Ok) DonationCompleted?.Invoke();
                        else DonationFailed?.Invoke();
                    });
                }));
            }
            else if (notify && purchase.PurchaseState == PurchaseState.Pending)
            {
                Post(() => DonationPending?.Invoke());
            }
        }
    }

    private void Post(Action action) => _mainHandler.Post(() =>
    {
        if (_disposed) return;
        try { action(); }
        catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
    });

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing)
            {
                try { _client?.EndConnection(); }
                catch (Exception ex) { global::Launcher21.AppLog.Swallowed(ex); }
                _client = null;
            }
        }
        base.Dispose(disposing);
    }

    private sealed class ProductDetailsListener(Action<BillingResult, QueryProductDetailsResult?> callback)
        : Java.Lang.Object, IProductDetailsResponseListener
    {
        public void OnProductDetailsResponse(BillingResult result, QueryProductDetailsResult? details) => callback(result, details);
    }

    private sealed class PurchasesResponseListener(Action<BillingResult, IList<Purchase>?> callback)
        : Java.Lang.Object, IPurchasesResponseListener
    {
        public void OnQueryPurchasesResponse(BillingResult result, IList<Purchase>? purchases) => callback(result, purchases);
    }

    private sealed class ConsumeListener(Action<BillingResult, string?> callback)
        : Java.Lang.Object, IConsumeResponseListener
    {
        public void OnConsumeResponse(BillingResult result, string? purchaseToken) => callback(result, purchaseToken);
    }
}
#endif
