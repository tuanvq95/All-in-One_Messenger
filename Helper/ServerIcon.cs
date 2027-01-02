using System;
using System.IO;

namespace All_in_One_Messenger.Helper;

public static class ServerIcon
{
    /// <summary>
    /// Turn a built-in logo name into its file in the app folder. Glyphs and image paths stay the same.
    /// The settings keep the name because the app folder can change.
    /// </summary>
    public static string ResolvePath(string iconName) => iconName == AppConst.DefaultClaudeIcon
        ? Path.Combine(AppContext.BaseDirectory, "Assets", "claude.png")
        : iconName;
}
