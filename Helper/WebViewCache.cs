using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace All_in_One_Messenger.Helper;

/// <summary>
/// The files of a WebView profile that a website downloads again when they are missing.
/// Logins, settings and messages (cookies, Local Storage, IndexedDB) are in other folders.
/// </summary>
public static class WebViewCache
{
    private static readonly string[] Folders =
    [
        @"EBWebView\Default\Cache",
        @"EBWebView\Default\Code Cache",
        @"EBWebView\Default\GPUCache",
        @"EBWebView\Default\DawnGraphiteCache",
        @"EBWebView\Default\DawnWebGPUCache",
        @"EBWebView\Default\Service Worker\CacheStorage",
        @"EBWebView\GrShaderCache",
        @"EBWebView\GraphiteDawnCache",
        @"EBWebView\ShaderCache",
    ];

    private static readonly EnumerationOptions AllFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    public static long Size(string profilePath) => Folders
        .Select(folder => new DirectoryInfo(Path.Combine(profilePath, folder)))
        .Where(folder => folder.Exists)
        .Sum(folder => folder.EnumerateFiles("*", AllFiles).Sum(SizeOf));

    /// <summary>
    /// Only for a profile that no WebView uses. Files that are still in use stay.
    /// </summary>
    public static void Delete(string profilePath)
    {
        foreach (var folder in Folders.Select(f => new DirectoryInfo(Path.Combine(profilePath, f))).Where(f => f.Exists))
        {
            foreach (var file in folder.EnumerateFiles("*", AllFiles))
            {
                try { file.Delete(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>"4,9 GB" or "120 MB".</summary>
    public static string Describe(long bytes)
    {
        double megabytes = bytes / 1024d / 1024;
        return megabytes >= 1000
            ? $"{(megabytes / 1024).ToString("0.0", CultureInfo.GetCultureInfo("vi-VN"))} GB"
            : $"{Math.Round(megabytes)} MB";
    }

    private static long SizeOf(FileInfo file)
    {
        try { return file.Length; }
        catch (IOException) { return 0; } // deleted just now
    }
}
