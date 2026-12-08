using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Microsoft.Maui;

namespace NativoAgent.Mobile;

// Stable component name permits pairing via authorized USB debugging.
// There is intentionally no public VIEW/deep-link intent-filter for secret-bearing URLs.
[Activity(Name = "net.nativoagent.mobile.MainActivity", Theme = "@style/Maui.SplashTheme",
    MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation |
        ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        ReceivePairing(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        ReceivePairing(intent);
    }

    private static void ReceivePairing(Intent? intent)
    {
        if (intent is null) return;
        string? url = intent.GetStringExtra("nativo_pair_url");
        string? token = intent.GetStringExtra("nativo_pair_token");
        if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(token))
        {
            PairingInbox.Offer(url, token);
            intent.RemoveExtra("nativo_pair_url");
            intent.RemoveExtra("nativo_pair_token");
        }
    }
}
