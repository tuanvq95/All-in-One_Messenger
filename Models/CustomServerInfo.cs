using All_in_One_Messenger.Helper;
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace All_in_One_Messenger.Models;

public enum IconType { Glyph, Image }

/// <summary>
/// Information about a custom chat server added by the user.
/// The part that needs WinUI types is in CustomServerInfo.View.cs, so this one can be unit tested.
/// </summary>
public partial class CustomServerInfo : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private string _id = Guid.NewGuid().ToString("N")[..8];
    private string _name = string.Empty;
    private string _url = string.Empty;
    private string _iconName = "\uE774";
    private bool _isEnabled = true;
    private bool _notificationsEnabled = false;
    private int _order = 0;

    /// <summary>
    /// A unique ID (short GUID) used as a tag for NavigationViewItem and WebView profile.
    /// </summary>
    public string Id
    {
        get => _id;
        set { if (_id != value) { _id = value; Notify(); } }
    }

    /// <summary>
    /// The name displayed on the menu.
    /// </summary>
    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; Notify(); } }
    }

    /// <summary>
    /// Website URL.
    /// </summary>
    public string Url
    {
        get => _url;
        set { if (_url != value) { _url = value; Notify(); } }
    }

    /// <summary>
    /// Icon source type: Glyph (Segoe MDL2) or Image (URI).
    /// </summary>
    [JsonIgnore]
    public IconType IconType => IsGlyph(IconName) ? IconType.Glyph : IconType.Image;

    [JsonIgnore]
    public bool IsGlyphIcon => IconType == IconType.Glyph;

    [JsonIgnore]
    public bool IsImageIcon => IconType == IconType.Image;

    /// <summary>
    /// Either a single Segoe MDL2 glyph character or an absolute image URI.
    /// </summary>
    public string IconName
    {
        get => _iconName;
        set
        {
            if (_iconName != value)
            {
                _iconName = value;
                Notify();
                Notify(nameof(IconType));
                Notify(nameof(IsGlyphIcon));
                Notify(nameof(IsImageIcon));
                Notify("ImageSource"); // declared in CustomServerInfo.View.cs
            }
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set { if (_isEnabled != value) { _isEnabled = value; Notify(); } }
    }

    /// <summary>
    /// True: loaded at startup and kept in the background to receive notifications.
    /// False: no notifications, loaded only when opened, closed after being idle to save RAM.
    /// </summary>
    public bool NotificationsEnabled
    {
        get => _notificationsEnabled;
        set { if (_notificationsEnabled != value) { _notificationsEnabled = value; Notify(); } }
    }

    /// <summary>
    /// Display order of this server in the navigation list.
    /// </summary>
    public int Order
    {
        get => _order;
        set { if (_order != value) { _order = value; Notify(); } }
    }

    /// <summary>Returns the appropriate toggle icon glyph.</summary>
    public string GetIconForServer(bool isEnabled)
        => isEnabled ? "\uE890" : "\uE921";

    /// <summary>Returns the glyph of the notification switch: a bell, crossed out when off.</summary>
    public string GetIconForNotifications(bool enabled)
        => enabled ? "\uEA8F" : "\uE7ED";

    public string GetTooltipForNotifications(bool enabled)
        => enabled
            ? "Đang nhận thông báo và luôn chạy nền. Nhấn để tắt."
            : "Không nhận thông báo, chỉ tải khi mở. Nhấn để bật.";

    /// <summary>Built-in tabs are recognized by id: the user can give any name to a tab.</summary>
    internal static bool IsDefaultServer(string id) => id switch
    {
        AppConst.TabZalo => true,
        AppConst.TabTeams => true,
        AppConst.TabMessenger => true,
        AppConst.TabClaude => true,
        _ => false
    };

    private static bool IsGlyph(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        return value.Length == 1 && value[0] >= '\uE700' && value[0] <= '\uF8FF';
    }
}