using DevCli.Commands;

namespace DevCli.Commands.Tests;

public sealed class SandboxDiagnoseTests
{
    private const string Full = """
        {"mode":"diagnose","startedUtc":"2026-10-13T00:00:00Z","finishedUtc":"2026-10-13T00:01:00Z",
         "user":"WDAGUtilityAccount","elevated":true,"os":"Microsoft Windows NT 10.0","resolution":"2048x1152","screens":1,
         "windows":[{"hwnd":11,"title":"Taskbar","w":2048,"h":40,"pid":22}],
         "app":{"pid":33,"hwnd":44,"title":"MyApp","w":800,"h":600},"tree":"tree.json"}
        """;

    [Fact]
    public void BuildReport_ParsesFull()
    {
        SandboxDiagnose.Report r = SandboxDiagnose.BuildReport(Full);

        Assert.Equal("WDAGUtilityAccount", r.User);
        Assert.True(r.Elevated);
        Assert.Equal("2048x1152", r.Resolution);
        var win = Assert.Single(r.Windows);
        Assert.Equal(11, win.Hwnd);
        Assert.Equal("Taskbar", win.Title);
        Assert.NotNull(r.App);
        Assert.Equal(33, r.App.Pid);
        Assert.True(r.HasTree);
    }

    [Fact]
    public void BuildReport_DegradesGracefully()
    {
        SandboxDiagnose.Report r = SandboxDiagnose.BuildReport("{}");

        Assert.Equal(string.Empty, r.User);
        Assert.False(r.Elevated);
        Assert.Empty(r.Windows);
        Assert.Null(r.App);
        Assert.False(r.HasTree);
    }

    [Fact]
    public void BuildReport_InvalidJsonGivesEmpty()
    {
        SandboxDiagnose.Report r = SandboxDiagnose.BuildReport("not json{{{");

        Assert.Equal(string.Empty, r.Resolution);
        Assert.Empty(r.Windows);
    }
}
