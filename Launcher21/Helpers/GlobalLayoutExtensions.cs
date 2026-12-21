using System.Runtime.CompilerServices;
using Android.Views;

namespace Launcher21;

/// <summary>
/// Leak-safe replacement for <c>view.ViewTreeObserver.GlobalLayout += / -=</c>.
/// The .NET event wrapper stores its listener on the managed ViewTreeObserver peer. Android hands out a
/// different observer once the view is attached/detached and the managed peer itself can be recreated,
/// so "-=" often silently fails. The listener then stays registered at the window's root observer and
/// keeps the whole fragment incl. its view tree alive (GREF leak on every module rebuild).
/// This helper keeps the Java listener and the observer it was added to, and removes it from both
/// the original and the current observer.
/// </summary>
public static class GlobalLayoutExtensions
{
    private sealed class Listener : Java.Lang.Object, ViewTreeObserver.IOnGlobalLayoutListener, View.IOnAttachStateChangeListener
    {
        public EventHandler? Handler;
        public View? Source;
        public ViewTreeObserver? Observer;

        public void OnGlobalLayout()
        {
            try { Handler?.Invoke(Source, EventArgs.Empty); }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        // Register only while attached: the observer of an attached view is the window's observer,
        // which stays alive, so removal always reaches the observer that really holds the listener.
        public void OnViewAttachedToWindow(View? attachedView)
        {
            try
            {
                if (Handler is null || attachedView?.ViewTreeObserver is not { IsAlive: true } observer) return;
                Unregister();
                observer.AddOnGlobalLayoutListener(this);
                Observer = observer;
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }

        public void OnViewDetachedFromWindow(View? detachedView) => Unregister();

        public void Unregister()
        {
            try
            {
                if (Observer is { IsAlive: true } observer)
                    observer.RemoveOnGlobalLayoutListener(this);
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
            Observer = null;
        }
    }

    private static readonly ConditionalWeakTable<View, List<Listener>> _listeners = new();

    public static void AddGlobalLayout(this View? view, EventHandler handler)
    {
        if (view is null || view.Handle == IntPtr.Zero) return;
        try
        {
            view.RemoveGlobalLayout(handler);

            var listener = new Listener { Handler = handler, Source = view };
            view.AddOnAttachStateChangeListener(listener);
            if (view.IsAttachedToWindow)
                listener.OnViewAttachedToWindow(view);
            _listeners.GetOrCreateValue(view).Add(listener);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
    }

    public static void RemoveGlobalLayout(this View? view, EventHandler handler)
    {
        if (view is null || !_listeners.TryGetValue(view, out var list)) return;

        for (int i = list.Count - 1; i >= 0; i--)
        {
            var listener = list[i];
            if (listener.Handler != handler) continue;

            list.RemoveAt(i);
            Detach(view, listener);
        }
    }

    private static void Detach(View view, Listener listener)
    {
        listener.Unregister();

        try
        {
            if (view.Handle != IntPtr.Zero)
                view.RemoveOnAttachStateChangeListener(listener);
        }
        catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }

        listener.Handler = null;
        listener.Source = null;
    }
}
