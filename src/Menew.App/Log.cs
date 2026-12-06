using System.Globalization;

namespace Menew;

/// <summary>
/// A small diagnostic log on this computer only (never sent anywhere): crashes and the errors Menew recovers
/// from, in <c>%LocalAppData%\Menew\logs\menew.log</c>. At about 1 MB it moves to <c>menew.old.log</c> and starts
/// over, so it never grows past 2 MB. Writing it must never fail the app.
/// </summary>
internal static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly Lock Gate = new();

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Menew", "logs");

    public static string FilePath { get; } = Path.Combine(Folder, "menew.log");

    public static void Error(string area, Exception e) => Write(area, e.ToString());

    public static void Write(string area, string message)
    {
        var line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{area}] {message}{Environment.NewLine}";
        System.Diagnostics.Debug.Write($"Menew {line}");
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                {
                    File.Move(FilePath, Path.Combine(Folder, "menew.old.log"), overwrite: true);
                }
                File.AppendAllText(FilePath, line);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
