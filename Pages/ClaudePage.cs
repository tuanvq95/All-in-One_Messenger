using All_in_One_Messenger.Helper;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;
using System.IO;

namespace All_in_One_Messenger.Pages;

/// <summary>
/// Chat with Claude Code and Codex on another computer. The page is part of the app, not a website.
/// </summary>
public sealed partial class ClaudePage : WebViewPageBase
{
    private const string HostName = "ai-chat.example";

    private readonly Grid _host = new();

    protected override Panel WebViewHost => _host;
    protected override bool UsesSiteScripts => false;
    public override string AppId => AppConst.AppIdClaude;
    public override Uri StartUri => new($"https://{HostName}/index.html");

    public ClaudePage()
    {
        Content = _host;
    }

    protected override void OnCoreWebView2Ready(CoreWebView2 core)
    {
        core.SetVirtualHostNameToFolderMapping(
            HostName,
            Path.Combine(AppContext.BaseDirectory, "Assets", "AiChat"),
            CoreWebView2HostResourceAccessKind.Deny);
    }
}
