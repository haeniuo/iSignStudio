using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using iSignStudio.Core;
using Xunit;

namespace iSignStudio.Tests;

public class EngineLifetimeTests
{
    static EngineClient Shell(string unix, string windows) => OperatingSystem.IsWindows()
        ? new EngineClient("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", windows])
        : new EngineClient("/bin/sh", ["-c", unix]);

    [Fact]
    public async Task CancellationStopsOnlyTheOwnedWaitingChild()
    {
        await using var engine = Shell("read -r request; sleep 30", "$null = [Console]::ReadLine(); Start-Sleep -Seconds 30");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.CallAsync("ping", ct: timeout.Token));
        // Disposal completes after cancellation rather than waiting for the child's thirty-second delay.
        await engine.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task InvalidProtocolIsStructuredAndDoesNotExposeRawOutput()
    {
        await using var engine = Shell("read -r request; printf 'sensitive-test-value\\n'", "$null = [Console]::ReadLine(); [Console]::WriteLine('sensitive-test-value')");
        var error = await Assert.ThrowsAsync<EngineException>(() => engine.CallAsync("ping"));
        Assert.Equal("engine_protocol", error.Kind);
        Assert.DoesNotContain("sensitive-test-value", error.Message);
    }

    [Fact]
    public async Task AppleFailurePreservesTheCodeAndOperationWithoutServerText()
    {
        const string reply = """ISIGN/1 {"id":1,"err":{"kind":"apple","message":"sensitive-test-value","apple_code":9416,"apple_action":"register_app_id"}}""";
        await using var engine = Shell(
            $"read -r request; printf '%s\\n' '{reply}'",
            $"$null = [Console]::ReadLine(); [Console]::WriteLine('{reply}')");
        var error = await Assert.ThrowsAsync<EngineException>(() => engine.CallAsync("sign_ipa"));
        Assert.Equal(9416L, error.AppleCode);
        Assert.Equal("登记 App ID", error.AppleOperation);
        Assert.Contains("登记名称", error.Message);
        Assert.DoesNotContain("sensitive-test-value", error.Message);
    }

    [Theory]
    [InlineData("push_notifications", "推送通知")]
    [InlineData("unrecognized-private-value", null)]
    public async Task CapabilityFailureDisplaysOnlyKnownLabels(string code, string? name)
    {
        var payload = JsonSerializer.Serialize(new { id = 1, err = new { kind = "ipa_capability", capability = code, message = "raw-test-entitlement" } });
        var reply = $"ISIGN/1 {payload}";
        await using var engine = Shell(
            $"read -r request; printf '%s\\n' '{reply}'",
            $"$null = [Console]::ReadLine(); [Console]::WriteLine('{reply}')");
        var error = await Assert.ThrowsAsync<EngineException>(() => engine.CallAsync("sign_ipa"));
        Assert.Equal(name, error.CapabilityName);
        Assert.DoesNotContain(code, error.Message);
        Assert.DoesNotContain("raw-test-entitlement", error.Message);
    }

    [Fact]
    public async Task FramedProgressWithNoPercentageAndConsoleNoisePreservesTheReply()
    {
        const string ready = "ISIGN/1 {\"event\":\"ready\",\"protocol\":1}";
        const string progress = "ISIGN/1 {\"event\":\"progress\",\"data\":{\"id\":\"sign\",\"fraction\":null}}";
        const string reply = "ISIGN/1 {\"id\":1,\"ok\":\"pong\"}";
        const string diagnostic = "unframed library diagnostic containing a test secret";
        await using var engine = Shell(
            $"read -r request; printf '%s\\n' '{ready}' '{diagnostic}' '{progress}' '{reply}'",
            $"$null = [Console]::ReadLine(); [Console]::WriteLine('{ready}'); [Console]::WriteLine('{diagnostic}'); [Console]::WriteLine('{progress}'); [Console]::WriteLine('{reply}')");
        var events = new List<(string, double?)>();
        engine.Progress += (step, fraction) => events.Add((step, fraction));
        Assert.Equal("pong", (await engine.CallAsync("ping")).GetString());
        Assert.Equal(("sign", (double?)null), Assert.Single(events));
    }

    [Fact]
    public async Task Utf8ReplyPreservesChineseWindowsPaths()
    {
        const string path = @"C:\苹果自己控制手机\Poki.ipa";
        var reply = JsonSerializer.Serialize(new { id = 1, ok = path },
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var bytes = Convert.ToBase64String(Encoding.UTF8.GetBytes(reply + "\n"));
        await using var engine = Shell(
            $"read -r request; printf '%s\\n' '{reply}'",
            $"$null = [Console]::ReadLine(); $b = [Convert]::FromBase64String('{bytes}'); [Console]::OpenStandardOutput().Write($b, 0, $b.Length)");
        Assert.Equal(path, (await engine.CallAsync("ping")).GetString());
    }

    [Fact]
    public async Task UnexpectedExitIsStructured()
    {
        await using var engine = Shell("read -r request; exit 0", "$null = [Console]::ReadLine(); exit 0");
        var error = await Assert.ThrowsAsync<EngineException>(() => engine.CallAsync("ping"));
        Assert.Equal("engine_exit", error.Kind);
    }

    [Fact]
    public async Task DisposedClientCannotRestartAnEngine()
    {
        var engine = new EngineClient("must-not-start");
        await engine.DisposeAsync();
        await engine.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.CallAsync("ping"));
    }
}
