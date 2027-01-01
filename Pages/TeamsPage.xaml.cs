using All_in_One_Messenger.Helper;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;

namespace All_in_One_Messenger.Pages;

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class TeamsPage : WebViewPageBase
{
    protected override Panel WebViewHost => HostGrid;
    public override string AppId => "Teams";
    public override Uri StartUri => new("https://teams.microsoft.com/");

    public TeamsPage()
    {
        InitializeComponent();
    }

    protected override void OnCoreWebView2Ready(CoreWebView2 core)
    {
        WebViewNotificationHelper.AttachSessionDetector(
            AppId, core,
            url => (url.Contains("teams.microsoft.com") || url.Contains("teams.live.com")) &&
                   !url.Contains("/login"),
            resetOnFalse: false);
    }
}