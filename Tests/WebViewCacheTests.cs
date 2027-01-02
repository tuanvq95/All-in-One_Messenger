using All_in_One_Messenger.Helper;
using System;
using System.IO;
using Xunit;

namespace All_in_One_Messenger.Tests;

public sealed class WebViewCacheTests : IDisposable
{
    private readonly string _profile = Directory.CreateTempSubdirectory("aio-cache-").FullName;

    public void Dispose() => Directory.Delete(_profile, recursive: true);

    private string Write(string path, int size)
    {
        string file = Path.Combine(_profile, "EBWebView", path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, new byte[size]);
        return file;
    }

    [Fact]
    public void Only_cached_files_are_counted_and_deleted()
    {
        string[] cached = [Write(@"Default\Cache\Cache_Data\f_1", 100), Write(@"Default\Code Cache\js\a", 20), Write(@"Default\Service Worker\CacheStorage\x\y\0", 3)];
        string[] kept =
        [
            Write(@"Default\Network\Cookies", 1000), Write(@"Default\Local Storage\leveldb\1.log", 1000), Write(@"Default\IndexedDB\site\1.ldb", 1000),
            Write(@"Default\Service Worker\Database\1.log", 1000), Write(@"Default\Login Data", 1000), Write("Local State", 1000),
        ];
        Assert.Equal(123, WebViewCache.Size(_profile));

        WebViewCache.Delete(_profile);
        Assert.Equal(0, WebViewCache.Size(_profile));
        Assert.All(cached, file => Assert.False(File.Exists(file)));
        Assert.All(kept, file => Assert.Equal(1000, new FileInfo(file).Length));
    }

    [Fact]
    public void A_file_in_use_does_not_stop_the_others()
    {
        string used = Write(@"Default\Cache\Cache_Data\data_0", 5);
        Write(@"Default\Cache\Cache_Data\data_1", 7);
        using (File.Open(used, FileMode.Open, FileAccess.Read, FileShare.None)) WebViewCache.Delete(_profile);
        Assert.Equal(5, WebViewCache.Size(_profile));
    }

    [Fact]
    public void A_profile_that_was_never_opened_is_empty()
    {
        string path = Path.Combine(_profile, "none");
        Assert.Equal(0, WebViewCache.Size(path));
        WebViewCache.Delete(path);
    }

    [Theory]
    [InlineData(0, "0 MB")]
    [InlineData(120L << 20, "120 MB")]
    [InlineData(5018L << 20, "4,9 GB")]
    public void Sizes_are_readable(long bytes, string text) => Assert.Equal(text, WebViewCache.Describe(bytes));
}
