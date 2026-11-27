using ChronoRule.Core.Automation;
using ChronoRule.Core.Models;
using Xunit;

namespace ChronoRule.Tests;

public sealed class ConditionEvaluatorTests
{
    private readonly ConditionEvaluator _evaluator = new();

    [Fact]
    public void EvaluateAll_TimeRangeAndNegation_WorksCorrectly()
    {
        var rule = new AutomationRule
        {
            IsEnabled = true,
            Conditions =
            {
                new ConditionConfig
                {
                    Type = ConditionType.TimeRange,
                    StartTime = new TimeSpan(8, 0, 0),
                    EndTime = new TimeSpan(18, 0, 0)
                },
                new ConditionConfig
                {
                    Type = ConditionType.ApplicationRunning,
                    TargetProcessName = "cs2",
                    Negate = true
                }
            }
        };

        var validContext = new AutomationContext
        {
            NowLocal = new DateTime(2026, 5, 11, 10, 30, 0),
            RunningProcesses = new[] { "code", "chrome" }
        };

        var blockedContext = new AutomationContext
        {
            NowLocal = new DateTime(2026, 5, 11, 10, 30, 0),
            RunningProcesses = new[] { "code", "cs2" }
        };

        Assert.True(_evaluator.EvaluateAll(rule, validContext, out _));
        Assert.False(_evaluator.EvaluateAll(rule, blockedContext, out var reason));
        Assert.NotNull(reason);
    }

    [Fact]
    public void EvaluateAll_OvernightTimeRange_EvaluatesAcrossMidnight()
    {
        var rule = new AutomationRule
        {
            IsEnabled = true,
            Conditions =
            {
                new ConditionConfig
                {
                    Type = ConditionType.TimeRange,
                    StartTime = new TimeSpan(22, 0, 0),
                    EndTime = new TimeSpan(6, 0, 0)
                }
            }
        };

        var lateNight = new AutomationContext { NowLocal = new DateTime(2026, 5, 11, 23, 30, 0) };
        var earlyMorning = new AutomationContext { NowLocal = new DateTime(2026, 5, 12, 3, 15, 0) };
        var afternoon = new AutomationContext { NowLocal = new DateTime(2026, 5, 12, 14, 0, 0) };

        Assert.True(_evaluator.EvaluateAll(rule, lateNight, out _));
        Assert.True(_evaluator.EvaluateAll(rule, earlyMorning, out _));
        Assert.False(_evaluator.EvaluateAll(rule, afternoon, out _));
    }
}
