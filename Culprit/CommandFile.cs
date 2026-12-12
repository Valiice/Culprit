using Culprit.Core.DevLoop;

namespace Culprit;

internal sealed class CommandFile : IDisposable
{
    private const string FileName = "commands.txt";
    private const int ReadAttempts = 5;
    private const int ReadRetryDelayMs = 50;

    private readonly Action<IReadOnlyList<string>> onLines;
    private readonly Lock readGate = new();
    private readonly FileSystemWatcher watcher;

    public CommandFile(string directory, Action<IReadOnlyList<string>> onLines)
    {
        this.onLines = onLines;
        this.Path = System.IO.Path.Combine(directory, FileName);
        Directory.CreateDirectory(directory);
        this.watcher = new FileSystemWatcher(directory, FileName);
        this.watcher.Created += this.OnFileEvent;
        this.watcher.Changed += this.OnFileEvent;
        this.watcher.Renamed += this.OnFileEvent;
        this.watcher.EnableRaisingEvents = true;

        // A command file written while Culprit was unloaded is picked up now, off the game thread because reads retry.
        Task.Run(() => this.Read(this.Path));
    }

    public string Path { get; }

    public void Dispose()
    {
        this.watcher.EnableRaisingEvents = false;
        this.watcher.Created -= this.OnFileEvent;
        this.watcher.Changed -= this.OnFileEvent;
        this.watcher.Renamed -= this.OnFileEvent;
        this.watcher.Dispose();
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e) => this.Read(e.FullPath);

    private void Read(string path)
    {
        // The watcher and the startup read can overlap; one reader at a time keeps a command from running twice.
        lock (this.readGate)
        {
            if (this.TryReadAndDelete(path) is { Count: > 0 } lines)
            {
                this.onLines(lines);
            }
        }
    }

    private IReadOnlyList<string>? TryReadAndDelete(string path)
    {
        for (var attempt = 1; attempt <= ReadAttempts; attempt++)
        {
            try
            {
                var text = File.ReadAllText(path);

                // Writers can still be mid-write when Created fires; a complete file ends with a newline.
                if (!DevCommandParser.IsComplete(text) && attempt < ReadAttempts)
                {
                    Thread.Sleep(ReadRetryDelayMs);
                    continue;
                }

                File.Delete(path);
                return DevCommandParser.Lines(text);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (IOException) when (attempt < ReadAttempts)
            {
                Thread.Sleep(ReadRetryDelayMs);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Diagnostics.Event($"CMD error read: {e.Message}");
                return null;
            }
        }

        return null;
    }
}
