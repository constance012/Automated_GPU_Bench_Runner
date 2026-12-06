using System.Text;

namespace GpuBenchRunner.Core.Jobs;

/// <summary>
/// One job's log: a folder in the runner's <c>logs</c> folder named after the job's start and its card
/// (<c>2026-12-06 14-05-33 GPU-0123 Galax GTX 750</c>), holding the job's console lines (<c>log.txt</c>) and any
/// screenshot a check saved when it gave up. Only the newest <see cref="Keep"/> job folders are kept: starting a log
/// deletes the older ones. Messages outside a job are not logged.
/// </summary>
public sealed class JobLog : IDisposable
{
    public const int Keep = 10;
    public const string FileName = "log.txt";

    private readonly StreamWriter _writer;
    private readonly object _gate = new();

    private JobLog(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
        _writer = new StreamWriter(Path.Combine(folder, FileName), append: true, new UTF8Encoding(false)) { AutoFlush = true };
    }

    /// <summary>The job's folder, where its check screenshots go too.</summary>
    public string Folder { get; }

    public string FilePath => Path.Combine(Folder, FileName);

    /// <summary>Starts a job's log in <paramref name="logsRoot"/> and deletes the oldest job folders beyond <see cref="Keep"/>.</summary>
    public static JobLog Start(string logsRoot, DateTime started, string label)
    {
        Directory.CreateDirectory(logsRoot);
        var name = $"{started:yyyy-MM-dd HH-mm-ss} {SafeName(label)}".Trim();
        var log = new JobLog(Path.Combine(logsRoot, name));
        Prune(logsRoot, Keep);
        return log;
    }

    /// <summary>The newest job's log file in <paramref name="logsRoot"/>, or null when there is none.</summary>
    public static string? Latest(string logsRoot) =>
        JobFolders(logsRoot).Select(f => Path.Combine(f, FileName)).FirstOrDefault(File.Exists);

    public void Write(ConsoleEvent line)
    {
        lock (_gate)
        {
            try
            {
                _writer.WriteLine($"[{line.Time:HH:mm:ss}] {line.Level,-7} {line.Source,-10} {line.Message}");
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // A log line must never stop a job.
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _writer.Dispose();
    }

    /// <summary>Deletes every job folder but the newest <paramref name="keep"/> (by their time-stamped names).</summary>
    internal static void Prune(string logsRoot, int keep)
    {
        foreach (var old in JobFolders(logsRoot).Skip(keep))
        {
            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Open in an editor; the next job tries again.
            }
        }
    }

    /// <summary>Job folders, newest first: their names start with the job's time stamp.</summary>
    private static IEnumerable<string> JobFolders(string logsRoot) =>
        Directory.Exists(logsRoot)
            ? Directory.GetDirectories(logsRoot)
                .Where(d => Path.GetFileName(d) is { Length: >= 19 } n && DateTime.TryParseExact(n[..19], "yyyy-MM-dd HH-mm-ss",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
                .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
            : [];

    private static string SafeName(string label)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(label.Select(c => invalid.Contains(c) ? ' ' : c).ToArray());
        cleaned = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.');
        return cleaned.Length > 80 ? cleaned[..80].TrimEnd(' ', '.') : cleaned;
    }
}
