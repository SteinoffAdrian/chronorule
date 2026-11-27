using ChronoRule.Core.Models;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class SecurityGuardTests
{
    private readonly SecurityGuard _guard = new();

    [Theory]
    [InlineData("https://example.com/docs", true)]
    [InlineData("http://localhost:8080/status", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData("", false)]
    public void ValidateUrl_EnforcesHttpAndHttpsOnly(string url, bool expectedValid)
    {
        var result = _guard.ValidateUrl(url);
        Assert.Equal(expectedValid, result.IsValid);
    }

    [Theory]
    [InlineData("csrss", false)]
    [InlineData("lsass.exe", false)]
    [InlineData("explorer", false)]
    [InlineData("discord.exe", true)]
    [InlineData("notepad", true)]
    public void ValidateCloseProcessTarget_ProtectsCriticalSystemProcesses(string proc, bool expectedValid)
    {
        var result = _guard.ValidateCloseProcessTarget(proc, allowForceKill: false);
        Assert.Equal(expectedValid, result.IsValid);
    }

    [Fact]
    public void ValidateCustomCommand_DisabledByDefault_BlocksExecution()
    {
        var result = _guard.ValidateCustomCommand("echo hola", allowCustomCommands: false);
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("format C:", false)]
    [InlineData("diskpart", false)]
    [InlineData("shutdown /s /t 0", false)]
    [InlineData("echo Proceso completado", true)]
    public void ValidateCustomCommand_BlocksDestructivePatternsEvenWhenEnabled(string cmd, bool expectedValid)
    {
        var result = _guard.ValidateCustomCommand(cmd, allowCustomCommands: true);
        Assert.Equal(expectedValid, result.IsValid);
    }

    [Fact]
    public void Cooldown_PreventsDuplicateTriggerWithinWindow()
    {
        var id = Guid.NewGuid();
        var t0 = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);

        _guard.MarkRuleTriggered(id, t0);

        Assert.True(_guard.IsCooldownActive(id, 30, t0.AddSeconds(10), out var remaining));
        Assert.True(remaining.TotalSeconds >= 19);
        Assert.False(_guard.IsCooldownActive(id, 30, t0.AddSeconds(31), out _));
    }
}
