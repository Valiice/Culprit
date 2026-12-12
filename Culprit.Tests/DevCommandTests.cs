using Culprit.Core.DevLoop;
using Xunit;

namespace Culprit.Tests;

public class DevCommandTests
{
    [Fact]
    public void Parse_Snapshot() => Assert.Equal(new DevCommand(DevCommandKind.Snapshot), DevCommandParser.Parse("snapshot"));

    [Fact]
    public void Parse_MarkKeepsText() => Assert.Equal(new DevCommand(DevCommandKind.Mark, "Entered Limsa"), DevCommandParser.Parse("MARK Entered Limsa"));

    [Fact]
    public void Parse_Set() => Assert.Equal(new DevCommand(DevCommandKind.Set, Value: 30, Setting: DevSetting.Stall), DevCommandParser.Parse("set stall 30"));

    [Fact]
    public void Parse_SetUsesInvariantCulture() => Assert.Equal(2.5, DevCommandParser.Parse("set sustained 2.5").Value);

    [Fact]
    public void Parse_SetRejectsNonNumber() => Assert.Throws<FormatException>(() => DevCommandParser.Parse("set stall fast"));

    [Fact]
    public void Parse_SetRejectsUnknownKey() => Assert.Throws<FormatException>(() => DevCommandParser.Parse("set colour 3"));

    [Fact]
    public void Parse_TraceFrames() => Assert.Equal("slow", DevCommandParser.Parse("trace frames slow").Argument);

    [Fact]
    public void Parse_TraceFramesRejectsOther() => Assert.Throws<FormatException>(() => DevCommandParser.Parse("trace frames some"));

    [Fact]
    public void Parse_Unknown() => Assert.Throws<FormatException>(() => DevCommandParser.Parse("explode"));

    [Fact]
    public void Parse_IgnoresBlankAndTrimsCrlf() => Assert.Equal(["snapshot", "pause"], DevCommandParser.Lines("snapshot \r\n\r\n  pause\r\n"));

    [Theory]
    [InlineData("pause", DevCommandKind.Pause)]
    [InlineData("Resume", DevCommandKind.Resume)]
    [InlineData("reset", DevCommandKind.Reset)]
    [InlineData("REPORT", DevCommandKind.Report)]
    public void Parse_PlainCommands(string line, DevCommandKind kind) => Assert.Equal(new DevCommand(kind), DevCommandParser.Parse(line));

    [Theory]
    [InlineData("set stall nan")]
    [InlineData("set stall Infinity")]
    [InlineData("set stall -infinity")]
    public void Parse_SetRejectsNonFinite(string line) => Assert.Throws<FormatException>(() => DevCommandParser.Parse(line));

    [Theory]
    [InlineData("", false)]
    [InlineData("set stall 4", false)]
    [InlineData("set stall 40\n", true)]
    [InlineData("snapshot\r\n", true)]
    public void IsComplete_RequiresTrailingNewline(string text, bool complete) => Assert.Equal(complete, DevCommandParser.IsComplete(text));

    [Theory]
    [InlineData("sustained-window", DevSetting.SustainedWindow)]
    [InlineData("repeat-window", DevSetting.RepeatWindow)]
    public void Parse_SetMapsEveryKeyToItsSetting(string key, DevSetting setting) =>
        Assert.Equal(setting, DevCommandParser.Parse($"set {key} 5").Setting);

    [Fact]
    public void SettingNames_CoverEverySetting() =>
        Assert.Equal(Enum.GetValues<DevSetting>().Length, DevCommandParser.SettingNames.Count);

    [Fact]
    public void Parse_DevOff() => Assert.Equal(new DevCommand(DevCommandKind.DevOff), DevCommandParser.Parse("dev off"));

    [Fact]
    public void Parse_DevRejectsOther() => Assert.Throws<FormatException>(() => DevCommandParser.Parse("dev on"));
}
