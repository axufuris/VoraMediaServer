using Vora.Application.Backups.ViewModels;
using Vora.Application.Settings.Schedules;

namespace Vora.Application.Backups;

public static class BackupSettingsMapper
{
    public static BackupSettingsVM ToVM(BackupSettings s, string effectiveDirectory, List<AvailableSectionVM> available, ScheduleView view)
    {
        var runsIn = view.ZoneOf(s.TimeZone);
        var times = BackupTimes.Show(s, view, view.ShownIn);
        return new BackupSettingsVM
        {
            AutoBackupEnabled = s.AutoBackupEnabled,
            Cadence = s.Cadence.ToString(),
            Hour = times.Hour,
            Minute = times.Minute,
            DayOfWeek = times.DayOfWeek.ToString(),
            DayOfMonth = times.DayOfMonth,
            MaxToKeep = s.MaxToKeep,
            OverrideDirectory = s.OverrideDirectory,
            EffectiveDirectory = effectiveDirectory,
            LastSuccessfulRunUtc = s.LastSuccessfulRunUtc,
            NextScheduledRunUtc = BackupScheduleEvaluator.GetDisplayedNextRunUtc(s, view.UtcNow, runsIn),
            ScheduleTimeZone = times.Zone.Id,
            SetInTimeZone = runsIn.Id,
            IncludedSectionKeys = BackupSectionSelection.IncludedKeys(s, available.Select(a => a.Key)),
            AvailableSections = available
        };
    }

    public static BackupSettings FromVM(BackupSettingsVM vm, BackupSettings existing, IEnumerable<string> availableKeys, ScheduleView view)
    {
        var updated = new BackupSettings
        {
            AutoBackupEnabled = vm.AutoBackupEnabled,
            Cadence = Enum.TryParse<BackupCadence>(vm.Cadence, true, out var cadence) ? cadence : BackupCadence.Daily,
            Hour = Math.Clamp(vm.Hour, 0, 23),
            Minute = Math.Clamp(vm.Minute, 0, 59),
            DayOfWeek = Enum.TryParse<DayOfWeek>(vm.DayOfWeek, true, out var dow) ? dow : DayOfWeek.Sunday,
            DayOfMonth = Math.Clamp(vm.DayOfMonth <= 0 ? 1 : vm.DayOfMonth, 1, 28),
            MaxToKeep = Math.Max(1, vm.MaxToKeep),
            OverrideDirectory = string.IsNullOrWhiteSpace(vm.OverrideDirectory) ? null : vm.OverrideDirectory,
            LastSuccessfulRunUtc = existing.LastSuccessfulRunUtc,
            ExcludedSectionKeys = BackupSectionSelection.ExcludedKeys(vm.IncludedSectionKeys, availableKeys)
        };
        BackupTimes.Apply(updated, existing, vm.ScheduleTimeZone, view);
        return updated;
    }
}
