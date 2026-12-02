using MedicationSystem.Server.Domain;

namespace MedicationSystem.Server.Scheduling;

public static class ScheduleTimeAdjuster
{
    public static TimeSpan ApplyLoadingCompletion(Patient patient, IReadOnlyCollection<ScheduleTask> tasks, DateTimeOffset completedAt)
    {
        var pending = tasks.Where(x => !x.IsCompleted).OrderBy(x => x.PlannedTime).ThenBy(x => x.Id).ToArray();
        if (pending.Length == 0) return TimeSpan.Zero;

        var delay = completedAt > pending[0].PlannedTime ? completedAt - pending[0].PlannedTime : TimeSpan.Zero;
        if (delay <= TimeSpan.Zero) return TimeSpan.Zero;
        foreach (var task in pending) task.PlannedTime = task.PlannedTime.Add(delay);
        patient.Offset += delay;
        return delay;
    }

    public static TimeSpan ApplyPresumedIntake(Patient patient, ScheduleTask task, IReadOnlyCollection<ScheduleTask> tasks, DateTimeOffset openedAt)
    {
        var originalPlannedTime = task.PlannedTime;
        task.IsCompleted = true;
        task.PresumedIntake = true;
        task.ActualTime = openedAt;

        var delay = openedAt > originalPlannedTime ? openedAt - originalPlannedTime : TimeSpan.Zero;
        if (delay <= TimeSpan.Zero) return TimeSpan.Zero;

        foreach (var later in tasks.Where(x => !x.IsCompleted && x.Id != task.Id &&
                     (x.PlannedTime > originalPlannedTime || x.PlannedTime == originalPlannedTime && x.Id > task.Id)))
            later.PlannedTime = later.PlannedTime.Add(delay);
        patient.Offset += delay;
        return delay;
    }
}
