using Culprit.Core.Gc;
using Xunit;

namespace Culprit.Tests;

public class ThreadLabelTests
{
    [Fact]
    public void MainThread_IsMain() => Assert.Equal("main", ThreadLabel.Of(42, 42, "anything"));

    [Fact]
    public void NamedThread_UsesItsNameAndId() => Assert.Equal("Vigil scorer (14372)", ThreadLabel.Of(14372, 42, "Vigil scorer"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void UnnamedThread_UsesId(string? description) => Assert.Equal("thread 14372", ThreadLabel.Of(14372, 42, description));
}
