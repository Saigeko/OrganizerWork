using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using OrganizerWork.App.Services;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.ViewModels;
using Windows.UI;

namespace OrganizerWork.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility v && (Invert ? v != Visibility.Visible : v == Visibility.Visible);
}

public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string s && !string.IsNullOrWhiteSpace(s) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        LiquidGlassThemeService.GetCachedBrush(value as string, "#2F81F7");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PlannedBrush = new(Color.FromArgb(255, 210, 153, 34));
    private static readonly SolidColorBrush InProgressBrush = new(Color.FromArgb(255, 47, 129, 247));
    private static readonly SolidColorBrush OnHoldBrush = new(Color.FromArgb(255, 139, 148, 158));
    private static readonly SolidColorBrush CompletedBrush = new(Color.FromArgb(255, 63, 185, 80));
    private static readonly SolidColorBrush ArchivedBrush = new(Color.FromArgb(255, 110, 118, 129));

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is ProjectStatus status
            ? status switch
            {
                ProjectStatus.Planned => PlannedBrush,
                ProjectStatus.InProgress => InProgressBrush,
                ProjectStatus.OnHold => OnHoldBrush,
                ProjectStatus.Completed => CompletedBrush,
                ProjectStatus.Archived => ArchivedBrush,
                _ => OnHoldBrush
            }
            : OnHoldBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class EntryGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? "\uE8B7" : "\uE8A5";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class FileSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is FileEntryInfo entry)
        {
            return entry.IsDirectory ? "Папка" : ProjectItemViewModel.FormatBytes(entry.SizeBytes);
        }

        if (value is long size)
        {
            return ProjectItemViewModel.FormatBytes(size);
        }

        return string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
