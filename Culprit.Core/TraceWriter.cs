using System.Text;
using System.Threading.Channels;

namespace Culprit.Core;

public sealed class TraceWriter : IAsyncDisposable
{
    private readonly string path;
    private readonly string oldPath;
    private readonly long maxBytes;
    private readonly Action<Exception> onError;
    private readonly Channel<string> lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task pump;

    public TraceWriter(string path, long maxBytes, Action<Exception> onError)
    {
        this.path = path;
        this.oldPath = Path.ChangeExtension(path, ".old.log");
        this.maxBytes = maxBytes;
        this.onError = onError;
        this.pump = Task.Run(this.PumpAsync);
    }

    public void Write(string line) => this.lines.Writer.TryWrite(line);

    public async ValueTask DisposeAsync()
    {
        this.lines.Writer.TryComplete();
        await this.pump.ConfigureAwait(false);
    }

    private async Task PumpAsync()
    {
        var batch = new StringBuilder();
        var reader = this.lines.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            while (reader.TryRead(out var line))
            {
                batch.AppendLine(line);
            }

            try
            {
                if (File.Exists(this.path) && new FileInfo(this.path).Length > this.maxBytes)
                {
                    File.Move(this.path, this.oldPath, overwrite: true);
                }

                File.AppendAllText(this.path, batch.ToString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                this.onError(e);
            }
        }
    }
}
