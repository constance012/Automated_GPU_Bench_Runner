using System.IO.Compression;

namespace GpuBenchRunner.Core.Updates;

/// <summary>
/// The folder the runner was unzipped to, and what an update keeps in it: <c>previous</c>, the one build before this
/// one (for Roll back), and <c>update</c>, the unpacked download and the helper while an update runs. Both stay in
/// this folder so files only ever move within one drive.
/// </summary>
public sealed class RunnerFolder(string folder, Func<string, BuildVersion?>? versionOf = null)
{
    public const string ExeName = "GpuBenchRunner.exe";

    private readonly Func<string, BuildVersion?> _versionOf = versionOf ?? BuildVersion.OfExe;

    public string Folder { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    public string Exe => Path.Combine(Folder, ExeName);

    /// <summary>The files of the build before this one, laid out like the runner folder.</summary>
    public string Previous => Path.Combine(Folder, "previous");

    public string Update => Path.Combine(Folder, "update");

    public string Zip => Path.Combine(Update, "download.zip");

    public string NewFiles => Path.Combine(Update, "new");

    /// <summary>A copy of this build's exe, which swaps the files while the runner itself is closed.</summary>
    public string HelperExe => Path.Combine(Update, "helper", ExeName);

    /// <summary>False for a build run from Visual Studio or <c>dotnet run</c>, whose exe needs the DLLs next to it.</summary>
    public bool CanUpdate => File.Exists(Exe) && !File.Exists(Path.Combine(Folder, "GpuBenchRunner.dll"));

    /// <summary>The build Roll back returns to; null when none is kept.</summary>
    public BuildVersion? PreviousVersion() => _versionOf(Path.Combine(Previous, ExeName));

    /// <summary>
    /// Unpacks the downloaded zip and checks that it holds the runner build it should. Returns the build's version;
    /// its commit may differ from the offer's when the zip and the tag were not published together.
    /// </summary>
    public BuildVersion Unpack(UpdateOffer offer)
    {
        if (Directory.Exists(NewFiles))
            Directory.Delete(NewFiles, recursive: true);
        try
        {
            ZipFile.ExtractToDirectory(Zip, NewFiles);
        }
        catch (InvalidDataException ex)
        {
            throw new UpdateException($"{offer.Name}'s zip could not be unpacked: {ex.Message}", ex);
        }

        File.Delete(Zip);
        if (!File.Exists(Path.Combine(NewFiles, ExeName)) || !File.Exists(Path.Combine(NewFiles, "config", "config.example.json")))
            throw new UpdateException($"{offer.Name}'s zip doesn't hold {ExeName} and config\\config.example.json.");
        var build = _versionOf(Path.Combine(NewFiles, ExeName));
        if (build is null || build.Version != offer.Release.Version)
            throw new UpdateException($"{offer.Name}'s zip holds {(build is null ? "a runner without a version" : build.ToString())}.");
        return build;
    }

    /// <summary>Copies the running exe to <see cref="HelperExe"/>.</summary>
    public void CopyHelper()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(HelperExe)!);
        File.Copy(Exe, HelperExe, overwrite: true);
    }

    /// <summary>Deletes the <c>update</c> folder; false while a file in it is still in use (the helper is closing).</summary>
    public bool TryClean()
    {
        try
        {
            if (Directory.Exists(Update))
                Directory.Delete(Update, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// Puts every file of one folder in another folder's place, moving the files it replaces to a third. Files the source
/// doesn't have are left alone. A failure part-way moves everything back.
/// </summary>
internal sealed class FolderSwap
{
    private readonly Stack<(string From, string To)> _moves = [];

    public static FolderSwap Apply(string source, string target, string replaced)
    {
        // The exe last: until then the runner in the folder is still a working one.
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(source, f))
            .OrderBy(f => f.Equals(RunnerFolder.ExeName, StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var swap = new FolderSwap();
        try
        {
            foreach (var file in files)
            {
                if (File.Exists(Path.Combine(target, file)))
                    swap.Move(Path.Combine(target, file), Path.Combine(replaced, file));
                swap.Move(Path.Combine(source, file), Path.Combine(target, file));
            }
        }
        catch
        {
            swap.Undo();
            throw;
        }

        return swap;
    }

    public void Undo()
    {
        while (_moves.TryPop(out var move))
            FileMoves.Move(move.To, move.From);
    }

    private void Move(string from, string to)
    {
        FileMoves.Move(from, to);
        _moves.Push((from, to));
    }
}

/// <summary>Moves and deletes that wait out a file still held for a moment (a program just closed, a virus scan).</summary>
internal static class FileMoves
{
    /// <summary>How long a file may stay in use before the move fails.</summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(15);

    public static void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        Retry(() => File.Move(from, to));
    }

    public static void MoveFolder(string from, string to) => Retry(() => Directory.Move(from, to));

    public static void DeleteFolder(string folder) => Retry(() =>
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    });

    private static void Retry(Action action)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (true)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException and not (FileNotFoundException or DirectoryNotFoundException) or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= deadline)
                    throw;
                Thread.Sleep(250);
            }
        }
    }
}
