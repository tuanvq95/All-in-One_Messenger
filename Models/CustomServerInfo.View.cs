using All_in_One_Messenger.Helper;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.IO;
using System.Text.Json.Serialization;

namespace All_in_One_Messenger.Models;

public partial class CustomServerInfo
{
    /// <summary>
    /// Returns a BitmapImage when IconName is a valid URI (Image type),
    /// or null when it is a glyph character.
    /// </summary>
    [JsonIgnore]
    public ImageSource? ImageSource
    {
        get
        {
            if (!IsImageIcon) return null;

            var path = ServerIcon.ResolvePath(IconName);
            if (File.Exists(path) && Uri.TryCreate(path, UriKind.Absolute, out var uri))
                return new BitmapImage(uri);
            return null;
        }
    }

    /// <summary>Visible only for user-added (non-default) servers.</summary>
    public Visibility GetCustomVisibility(string id)
        => IsDefaultServer(id) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Name and logo can be changed for user-added servers and Claude.</summary>
    public Visibility GetEditVisibility(string id)
        => id == AppConst.TabClaude ? Visibility.Visible : GetCustomVisibility(id);

    /// <summary>The address of the Claude tab means nothing to the user.</summary>
    public Visibility GetUrlVisibility(string id)
        => id == AppConst.TabClaude ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Visible only for built-in default servers.</summary>
    public Visibility GetDefaultVisibility(string id)
        => IsDefaultServer(id) ? Visibility.Visible : Visibility.Collapsed;
}
