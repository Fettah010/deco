using System.Diagnostics;
using System.Text.Json;

namespace DevCli.Infrastructure.Tests;

public sealed class McpToolsTests : IDisposable
{
    private readonly string _tmp;

    public McpToolsTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "deco-mcp-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tmp, recursive: true);
        }
        catch
        {
        }
    }

    [Fact]
    public void GetRemediation_ReturnsActionableJson()
    {
        string json = DecoMcpTools.GetRemediation("portal-shots-order");
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("portal-shots-order", doc.RootElement.GetProperty("reason").GetString());
        Assert.Contains("01-", doc.RootElement.GetProperty("remediation").GetString()!);
    }

    [Fact]
    public void GetProjectInfo_ResolvesManifest()
    {
        File.WriteAllText(Path.Combine(_tmp, ".devcli.json"), """{"appId":"TestMcpApp","devStudio":"fettah"}""");
        string json = DecoMcpTools.GetProjectInfo(_tmp);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("TestMcpApp", doc.RootElement.GetProperty("appId").GetString());
        Assert.Equal("fettah", doc.RootElement.GetProperty("devStudio").GetString());
    }

    [Fact]
    public void ValidateLanguageShots_ReturnsOrderedFiles()
    {
        string en = Path.Combine(_tmp, "en-US");
        Directory.CreateDirectory(en);
        File.WriteAllBytes(Path.Combine(en, "10-end.png"), [1]);
        File.WriteAllBytes(Path.Combine(en, "2-mid.png"), [1]);
        File.WriteAllBytes(Path.Combine(en, "1-start.png"), [1]);

        string json = DecoMcpTools.ValidateLanguageShots(_tmp);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("valid").GetBoolean());
        var files = doc.RootElement.GetProperty("locales").GetProperty("en-US")
            .EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(["1-start.png", "2-mid.png", "10-end.png"], files);
    }

    [Fact]
    public void ParseWackReport_EvaluatesPolicy()
    {
        string xmlPath = Path.Combine(_tmp, "wack.xml");
        File.WriteAllText(xmlPath, """
            <REPORT OVERALL_RESULT="PASS">
              <REQUIREMENT>
                <TEST NAME="App manifest" RESULT="PASS" OPTIONAL="FALSE" />
                <TEST NAME="Optional check" RESULT="FAIL" OPTIONAL="TRUE" />
              </REQUIREMENT>
            </REPORT>
            """);

        string strictJson = DecoMcpTools.ParseWackReport(xmlPath, "strict");
        using var strictDoc = JsonDocument.Parse(strictJson);
        Assert.False(strictDoc.RootElement.GetProperty("passed").GetBoolean());

        string reqJson = DecoMcpTools.ParseWackReport(xmlPath, "required-only");
        using var reqDoc = JsonDocument.Parse(reqJson);
        Assert.True(reqDoc.RootElement.GetProperty("passed").GetBoolean());
    }

    [Fact]
    public async Task McpStdioServer_HandlesInitializeToolsListAndToolCallOnCleanStdout()
    {
        string decoDll = Path.Combine(AppContext.BaseDirectory, "deco.dll");
        Assert.True(File.Exists(decoDll), $"Expected {decoDll} alongside test assembly.");

        var psi = new ProcessStartInfo("dotnet", $"\"{decoDll}\" mcp")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var proc = Process.Start(psi)!;

        // Generous budget: cold `dotnet deco.dll` startup under parallel
        // full-suite load is the flake source, not the protocol exchange.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);

        var lines = new List<string>();
        string stderr = string.Empty;
        try
        {
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"xunit","version":"1.0"}}}""");
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"deco_portal_remediation","arguments":{"reason":"portal-login-needed"}}}""");
            await proc.StandardInput.FlushAsync(cts.Token);

            while (lines.Count < 3)
            {
                string? line = await proc.StandardOutput.ReadLineAsync(cts.Token);
                if (line is null)
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(line))
                {
                    lines.Add(line);
                }
            }

            proc.StandardInput.Close();
            stderr = await stderrTask;
            await proc.WaitForExitAsync(cts.Token);
        }
        catch
        {
            // Never leave an orphaned MCP server holding the test host's pipes.
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        Assert.Equal(0, proc.ExitCode);
        Assert.Equal(3, lines.Count);

        // Every stdout line must be valid JSON-RPC (no stray logs on stdout).
        // Match responses by id: concurrent dispatch may complete out of order.
        var byId = new Dictionary<int, string>();
        foreach (string line in lines)
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            if (doc.RootElement.TryGetProperty("id", out JsonElement idEl) && idEl.TryGetInt32(out int id))
            {
                byId[id] = line;
            }
        }

        Assert.Equal(3, byId.Count);
        Assert.Contains("protocolVersion", byId[1]);
        Assert.Contains("\"tools\"", byId[2]);
        Assert.Contains("deco_store_inspect", byId[2]);
        Assert.Contains("deco_security_audit", byId[2]);
        Assert.Contains("deco store portal-auth", byId[3]);
        Assert.NotEmpty(stderr);
    }
}
