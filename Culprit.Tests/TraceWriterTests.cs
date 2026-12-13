using Culprit.Core;
using Xunit;

namespace Culprit.Tests;

public sealed class TraceWriterTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("culprit-trace").FullName;

    private string TracePath => Path.Combine(this.folder, "trace.log");

    private string OldPath => Path.Combine(this.folder, "trace.old.log");

    [Fact]
    public async Task WritesLinesInOrder()
    {
        var writer = new TraceWriter(this.TracePath, maxBytes: 1000, onError: _ => { });

        writer.Write("first");
        writer.Write("second");
        await writer.DisposeAsync();

        Assert.Equal(["first", "second"], File.ReadAllLines(this.TracePath));
    }

    [Fact]
    public async Task MovesAFileOverTheCapAside()
    {
        File.WriteAllText(this.TracePath, "an old trace that is over the cap\n");
        var writer = new TraceWriter(this.TracePath, maxBytes: 10, onError: _ => { });

        writer.Write("fresh");
        await writer.DisposeAsync();

        Assert.Equal(["fresh"], File.ReadAllLines(this.TracePath));
        Assert.Equal(["an old trace that is over the cap"], File.ReadAllLines(this.OldPath));
    }

    [Fact]
    public async Task KeepsTheCapDuringALongSession()
    {
        var writer = new TraceWriter(this.TracePath, maxBytes: 100, onError: _ => { });

        for (var i = 0; i < 50; i++)
        {
            writer.Write($"line {i:00} padded to some length");
            await Task.Delay(1);
        }

        await writer.DisposeAsync();

        Assert.True(new FileInfo(this.TracePath).Length <= 200);
        Assert.Equal("line 49 padded to some length", File.ReadAllLines(this.TracePath)[^1]);
    }

    [Fact]
    public async Task IgnoresWritesAfterDispose()
    {
        var writer = new TraceWriter(this.TracePath, maxBytes: 1000, onError: _ => { });
        await writer.DisposeAsync();

        writer.Write("late");

        Assert.False(File.Exists(this.TracePath));
    }

    public void Dispose() => Directory.Delete(this.folder, recursive: true);
}
