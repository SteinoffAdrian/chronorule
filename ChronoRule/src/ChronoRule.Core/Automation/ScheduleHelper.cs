using ChronoRule.Core.Models;

namespace ChronoRule.Core.Automation;

public static class ScheduleHelper
{
    public static DateTime? CalculateNextExecutionUtc(TriggerConfig trigger, DateTime fromLocal)
    {
        if (trigger.Type != TriggerType.Schedule)
        {
            return null;
        }

        if (trigger.Recurrence == ScheduleRecurrence.Once)
        {
            var baseDate = (trigger.OneTimeDateLocal ?? fromLocal.Date).Date;
            var candidateLocal = baseDate + trigger.ScheduleTime;
            return candidateLocal > fromLocal ? candidateLocal.ToUniversalTime() : null;
        }

        if (trigger.Recurrence == ScheduleRecurrence.Daily)
        {
            var todayCandidate = fromLocal.Date + trigger.ScheduleTime;
            var nextLocal = todayCandidate > fromLocal ? todayCandidate : todayCandidate.AddDays(1);
            return nextLocal.ToUniversalTime();
        }

        HashSet<DayOfWeek> allowedDays;
        if (trigger.Recurrence == ScheduleRecurrence.Weekdays)
        {
            allowedDays = new HashSet<DayOfWeek>
            {
                DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                DayOfWeek.Thursday, DayOfWeek.Friday
            };
        }
        else if (trigger.Recurrence == ScheduleRecurrence.Weekends)
        {
            allowedDays = new HashSet<DayOfWeek>
            {
                DayOfWeek.Saturday, DayOfWeek.Sunday
            };
        }
        else
        {
            // Weekly
            if (trigger.DaysOfWeek.Count == 0)
            {
                return null;
            }
            allowedDays = trigger.DaysOfWeek.ToHashSet();
        }

        for (int offset = 0; offset <= 7; offset++)
        {
            var candidateDate = fromLocal.Date.AddDays(offset);
            if (!allowedDays.Contains(candidateDate.DayOfWeek))
            {
                continue;
            }

            var candidateLocal = candidateDate + trigger.ScheduleTime;
            if (candidateLocal > fromLocal)
            {
                return candidateLocal.ToUniversalTime();
            }
        }

        return null;
    }

    public static bool ShouldFireThisMinute(TriggerConfig trigger, DateTime nowLocal, DateTime? lastExecutedUtc)
    {
        if (trigger.Type != TriggerType.Schedule)
        {
            return false;
        }

        var targetMinute = new TimeSpan(trigger.ScheduleTime.Hours, trigger.ScheduleTime.Minutes, 0);
        var currentMinute = new TimeSpan(nowLocal.Hour, nowLocal.Minute, 0);

        if (currentMinute != targetMinute)
        {
            return false;
        }

        // Prevent firing twice within the same minute
        if (lastExecutedUtc.HasValue)
        {
            var lastLocal = lastExecutedUtc.Value.ToLocalTime();
            if (lastLocal.Date == nowLocal.Date &&
                lastLocal.Hour == nowLocal.Hour &&
                lastLocal.Minute == nowLocal.Minute)
            {
                return false;
            }
        }

        return trigger.Recurrence switch
        {
            ScheduleRecurrence.Daily => true,
            ScheduleRecurrence.Weekdays => nowLocal.DayOfWeek is >= DayOfWeek.Monday and <= DayOfWeek.Friday,
            ScheduleRecurrence.Weekends => nowLocal.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
            ScheduleRecurrence.Weekly => trigger.DaysOfWeek.Contains(nowLocal.DayOfWeek),
            ScheduleRecurrence.Once => (trigger.OneTimeDateLocal?.Date ?? nowLocal.Date) == nowLocal.Date && !lastExecutedUtc.HasValue,
            _ => false
        };
    }
}
