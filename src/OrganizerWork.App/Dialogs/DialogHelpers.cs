using OrganizerWork.Core.Models;
using OrganizerWork.Core.ViewModels;

namespace OrganizerWork.App.Dialogs;

public sealed record EnumChoice<T>(T Value, string Label);

public static class DialogChoices
{
    public static IReadOnlyList<EnumChoice<ProjectStatus>> GetStatuses() =>
        Enum.GetValues<ProjectStatus>()
            .Select(static s => new EnumChoice<ProjectStatus>(s, ProjectItemViewModel.FormatStatus(s)))
            .ToList();

    public static IReadOnlyList<EnumChoice<ProjectPriority>> GetPriorities() =>
        Enum.GetValues<ProjectPriority>()
            .Select(static p => new EnumChoice<ProjectPriority>(p, ProjectItemViewModel.FormatPriority(p)))
            .ToList();
}
