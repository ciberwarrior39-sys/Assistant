using System.Text;

namespace Assistant.Core.Storage;

/// <summary>
/// Rewrites a file without ever leaving half of it behind: the new content goes to a temporary file next to it, which
/// then takes the old file's place in one step. A crash or power cut mid-write leaves the old file as it was.
/// For the user's own files that are rewritten whole (settings, notes, to-dos, reminders).
/// </summary>
public static class SafeFile
{
    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static void WriteAllText(string path, string text) => Replace(path, writer => writer.Write(text));

    public static void WriteAllLines(string path, IEnumerable<string> lines) => Replace(path, writer =>
    {
        foreach (string line in lines) writer.WriteLine(line);
    });

    // The temporary file reaches the disk before it takes the old one's place: otherwise Windows may save the rename
    // first, and a power cut right after leaves an empty or half-written file where the old one was.
    static void Replace(string path, Action<StreamWriter> write)
    {
        string temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, Utf8))
        {
            write(writer);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
