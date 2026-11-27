using ChronoRule.Core.Automation;
using ChronoRule.Core.Models;
using Xunit;

namespace ChronoRule.Tests;

public sealed class ScheduleHelperTests
{
    [Fact]
    public void CalculateNextExecutionUtc_Daily_ReturnsSameDayIfInFuture()
    {
        var trigger = new TriggerConfig
        {
            Type = TriggerType.Schedule,
            Recurrence = ScheduleRecurrence.Daily,
            ScheduleTime = new TimeSpan(14, 30, 0)
        };

        var nowLocal = new DateTime(2026, 5, 10, 9, 0, 0, DateTimeKind.Local);
        var nextUtc = ScheduleHelper.CalculateNextExecutionUtc(trigger, nowLocal);

        Assert.NotNull(nextUtc);
        var nextLocal = nextUtc!.Value.ToLocalTime();
        Assert.Equal(new DateTime(2026, 5, 10, 14, 30, 0), nextLocal);
    }

    [Fact]
    public void CalculateNextExecutionUtc_Weekly_SkipsUnselectedDays()
    {
        // 2026-05-08 is Friday
        var trigger = new TriggerConfig
        {
            Type = TriggerType.Schedule,
            Recurrence = ScheduleRecurrence.Weekly,
            ScheduleTime = new TimeSpan(8, 0, 0),
            DaysOfWeek = new List<DayOfWeek> { DayOfWeek.Monday }
        };

        var fridayMorning = new DateTime(2026, 5, 8, 9, 0, 0, DateTimeKind.Local);
        var nextUtc = ScheduleHelper.CalculateNextExecutionUtc(trigger, fridayMorning);

        Assert.NotNull(nextUtc);
        Assert.Equal(new DateTime(2026, 5, 11, 8, 0, 0), nextUtc!.Value.ToLocalTime());
    }

    [Fact]
    public void ShouldFireThisMinute_DoesNotFireTwiceInSameMinute()
    {
        var trigger = new TriggerConfig
        {
            Type = TriggerType.Schedule,
            Recurrence = ScheduleRecurrence.Daily,
            ScheduleTime = new TimeSpan(8, 0, 0)
        };

        var nowLocal = new DateTime(2026, 5, 11, 8, 0, 25, DateTimeKind.Local);
        var firstAttempt = ScheduleHelper.ShouldFireThisMinute(trigger, nowLocal, lastExecutedUtc: null);
        var secondAttempt = ScheduleHelper.ShouldFireThisMinute(trigger, nowLocal.AddSeconds(10), lastExecutedUtc: nowLocal.ToUniversalTime());

        Assert.True(firstAttempt);
        Assert.False(secondAttempt);
    }
}
