using System.IO;

namespace All_in_One_Messenger.Helper;

internal static class EmbeddedScript
{
    /// <summary>
    /// Read a script of Assets/Scripts, which is embedded in the app.
    /// </summary>
    public static string Read(string name)
    {
        using var stream = typeof(EmbeddedScript).Assembly.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException("Missing embedded script", name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
