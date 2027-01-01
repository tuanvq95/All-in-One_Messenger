using Microsoft.Web.WebView2.Core;
using System;
using System.Threading.Tasks;

namespace All_in_One_Messenger.Helper;

public static class WebViewShortcutHelper
{
    /// <summary>
    /// Forward the keyboard shortcuts of the app (Alt+1..9, Alt+F5...) while a website has the focus.
    /// Call BEFORE setting the Source.
    /// </summary>
    public static async Task InjectAsync(CoreWebView2 webView)
        => await webView.AddScriptToExecuteOnDocumentCreatedAsync(EmbeddedScript.Read("shortcuts.js"));
}
