using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using Android.Content;

namespace Launcher21.Models
{
    public class ActivityResultCallback : Java.Lang.Object, IActivityResultCallback
    {
        public event EventHandler<ActivityResult>? OnActivityResultCalled;

        public void OnActivityResult(Java.Lang.Object? result)
        {
            try
            {
                if (result is ActivityResult activityResult)
                {
                    OnActivityResultCalled?.Invoke(this, activityResult);
                }
            }
            catch (Exception exSwallowed) { global::Launcher21.AppLog.Swallowed(exSwallowed); }
        }
    }

    public class StartIntentSenderForResultContract : ActivityResultContract
    {
        public override Intent CreateIntent(Context context, Java.Lang.Object? input)
        {
            if (input is AndroidX.Activity.Result.IntentSenderRequest request)
            {
                var intent = new Intent("androidx.activity.result.contract.action.INTENT_SENDER_REQUEST");
                intent.PutExtra("androidx.activity.result.contract.extra.INTENT_SENDER_REQUEST", request);
                return intent;
            }
            return new Intent();
        }

        public override Java.Lang.Object? ParseResult(int resultCode, Intent? intent)
        {
            return new ActivityResult(resultCode, intent);
        }
    }
}
