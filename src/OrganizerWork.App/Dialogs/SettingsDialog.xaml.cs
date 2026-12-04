using System.Collections.ObjectModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using OrganizerWork.App.Services;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;
using OrganizerWork.Core.ViewModels;
using Windows.Foundation;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace OrganizerWork.App.Dialogs;

public sealed partial class SettingsDialog : ContentDialog
{
    public sealed record GlyphChoice(string Glyph, string Label);

    private static readonly IReadOnlyList<GlyphChoice> GlyphChoices =
    [
        new("\uE8B7", "Папка"),
        new("\uE7FC", "Игра"),
        new("\uE756", "Код / CLI"),
        new("\uE774", "Сеть / Web"),
        new("\uE753", "Сервер"),
        new("\uE943", "Скрипт"),
        new("\uEA80", "Идея"),
        new("\uE734", "Избранное"),
        new("\uE768", "Медиа"),
        new("\uE8A5", "Документы")
    ];

    private readonly IntPtr _ownerHwnd;
    private readonly ObservableCollection<CustomCategoryDefinition> _customCategories = [];
    private string _newCatAccentHex = "#38BDF8";
    private bool _isSyncingUi;

    public SettingsDialog(
        IntPtr ownerHwnd,
        MainViewModel viewModel)
    {
        _ownerHwnd = ownerHwnd;
        ViewModel = viewModel;
        InitializeComponent();

        WorkspacePathBox.Text = viewModel.WorkspaceRootPath;
        UseCategorySubfoldersSwitch.IsOn = viewModel.UseCategorySubfolders;
        DefaultDropModeRadio.SelectedIndex = viewModel.DefaultDropMode == DropTransferMode.Move ? 1 : 0;

        PresetCombo.ItemsSource = LiquidGlassThemeService.Presets;
        NewCatGlyphCombo.ItemsSource = GlyphChoices;
        NewCatGlyphCombo.SelectedIndex = 0;

        foreach (var cat in viewModel.CustomCategories)
        {
            _customCategories.Add(new CustomCategoryDefinition
            {
                Id = cat.Id,
                DisplayName = cat.DisplayName,
                FolderName = cat.FolderName,
                ShortDescription = cat.ShortDescription,
                Glyph = cat.Glyph,
                AccentHex = cat.AccentHex,
                DefaultSubfolders = cat.DefaultSubfolders?.ToList() ?? []
            });
        }

        CustomCategoriesRepeater.ItemsSource = _customCategories;
        UpdateNoCategoriesHint();

        LoadAppearanceIntoControls(viewModel.AppearanceSettings);
        Closed += OnDialogClosed;
    }

    public MainViewModel ViewModel { get; }

    public string WorkspacePath => WorkspacePathBox.Text.Trim();
    public bool UseCategorySubfolders => UseCategorySubfoldersSwitch.IsOn;
    public DropTransferMode DefaultDropMode =>
        DefaultDropModeRadio.SelectedIndex == 1 ? DropTransferMode.Move : DropTransferMode.Copy;

    public IReadOnlyList<CustomCategoryDefinition> CustomCategories => _customCategories.ToList();

    public void SelectTab(int index)
    {
        if (index >= 0 && index < SettingsPivot.Items.Count)
        {
            SettingsPivot.SelectedIndex = index;
        }
    }

    public UiAppearanceSettings BuildAppearanceSettings() => new()
    {
        ThemeMode = GetSelectedTag(ThemeModeCombo, "System"),
        BackdropStyle = GetSelectedTag(BackdropStyleCombo, "LiquidGlass"),
        AccentColorHex = NormalizeHex(AccentHexBox.Text, "#38BDF8"),
        GlassTintHex = NormalizeHex(TintHexBox.Text, "#111927"),
        GlassOpacity = Math.Clamp(OpacitySlider.Value / 100.0, 0.25, 0.92),
        SpecularIntensity = Math.Clamp(SpecularSlider.Value / 100.0, 0.05, 0.80),
        CornerRadius = (int)Math.Clamp(CornerRadiusSlider.Value, 4, 22)
    };

    private void LoadAppearanceIntoControls(UiAppearanceSettings appearance)
    {
        _isSyncingUi = true;
        try
        {
            SelectByTag(ThemeModeCombo, appearance.ThemeMode);
            SelectByTag(BackdropStyleCombo, appearance.BackdropStyle);

            var accent = LiquidGlassThemeService.ParseHexOrDefault(appearance.AccentColorHex, Color.FromArgb(255, 56, 189, 248));
            var tint = LiquidGlassThemeService.ParseHexOrDefault(appearance.GlassTintHex, Color.FromArgb(255, 17, 25, 39));

            AccentHexBox.Text = LiquidGlassThemeService.ToHex(accent);
            TintHexBox.Text = LiquidGlassThemeService.ToHex(tint);
            AccentColorPicker.Color = accent;
            TintColorPicker.Color = tint;

            OpacitySlider.Value = Math.Clamp(Math.Round(appearance.GlassOpacity * 100), 25, 92);
            SpecularSlider.Value = Math.Clamp(Math.Round(appearance.SpecularIntensity * 100), 5, 80);
            CornerRadiusSlider.Value = Math.Clamp(appearance.CornerRadius, 4, 22);
        }
        finally
        {
            _isSyncingUi = false;
        }

        UpdateGlassPreview();
    }

    private void OnPresetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingUi || PresetCombo.SelectedItem is not GlassThemePreset preset)
        {
            return;
        }

        LoadAppearanceIntoControls(new UiAppearanceSettings
        {
            ThemeMode = preset.ThemeMode,
            BackdropStyle = preset.BackdropStyle,
            AccentColorHex = preset.AccentHex,
            GlassTintHex = preset.GlassTintHex,
            GlassOpacity = preset.GlassOpacity,
            SpecularIntensity = preset.SpecularIntensity,
            CornerRadius = preset.CornerRadius
        });
    }

    private void OnAppearanceInputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isSyncingUi)
        {
            UpdateGlassPreview();
        }
    }

    private void OnSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_isSyncingUi)
        {
            UpdateGlassPreview();
        }
    }

    private void OnHexBoxChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingUi)
        {
            return;
        }

        _isSyncingUi = true;
        try
        {
            AccentColorPicker.Color = LiquidGlassThemeService.ParseHexOrDefault(AccentHexBox.Text, AccentColorPicker.Color);
            TintColorPicker.Color = LiquidGlassThemeService.ParseHexOrDefault(TintHexBox.Text, TintColorPicker.Color);
        }
        finally
        {
            _isSyncingUi = false;
        }

        UpdateGlassPreview();
    }

    private void OnAccentPickerChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_isSyncingUi)
        {
            return;
        }

        _isSyncingUi = true;
        try
        {
            AccentHexBox.Text = LiquidGlassThemeService.ToHex(args.NewColor);
        }
        finally
        {
            _isSyncingUi = false;
        }

        UpdateGlassPreview();
    }

    private void OnTintPickerChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_isSyncingUi)
        {
            return;
        }

        _isSyncingUi = true;
        try
        {
            TintHexBox.Text = LiquidGlassThemeService.ToHex(args.NewColor);
        }
        finally
        {
            _isSyncingUi = false;
        }

        UpdateGlassPreview();
    }

    private void UpdateGlassPreview()
    {
        if (GlassPreviewBorder is null)
        {
            return;
        }

        var accent = LiquidGlassThemeService.ParseHexOrDefault(AccentHexBox.Text, Color.FromArgb(255, 56, 189, 248));
        var tint = LiquidGlassThemeService.ParseHexOrDefault(TintHexBox.Text, Color.FromArgb(255, 17, 25, 39));
        var alpha = (byte)Math.Round(Math.Clamp(OpacitySlider.Value / 100.0, 0.25, 0.92) * 255);
        var specAlpha = (byte)Math.Round(Math.Clamp(SpecularSlider.Value / 100.0, 0.05, 0.80) * 180);
        var radius = Math.Clamp(CornerRadiusSlider.Value, 4, 22);

        AccentSwatch.Background = new SolidColorBrush(accent);
        TintSwatch.Background = new SolidColorBrush(tint);
        PreviewAccentBadge.Background = new SolidColorBrush(accent);
        PreviewStatusPill.Background = new SolidColorBrush(accent);

        GlassPreviewBorder.CornerRadius = new CornerRadius(radius);
        GlassPreviewBorder.Background = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(alpha, (byte)Math.Min(255, tint.R + 22), (byte)Math.Min(255, tint.G + 22), (byte)Math.Min(255, tint.B + 26)), Offset = 0 },
                new GradientStop { Color = Color.FromArgb(alpha, tint.R, tint.G, tint.B), Offset = 1 }
            }
        };
        GlassPreviewBorder.BorderBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(specAlpha, 255, 255, 255), Offset = 0 },
                new GradientStop { Color = Color.FromArgb((byte)(specAlpha / 3), accent.R, accent.G, accent.B), Offset = 0.5 },
                new GradientStop { Color = Color.FromArgb((byte)(specAlpha * 0.7), 255, 255, 255), Offset = 1 }
            }
        };
    }

    private void OnNewCatColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        _newCatAccentHex = LiquidGlassThemeService.ToHex(args.NewColor);
        NewCatColorSwatch.Background = new SolidColorBrush(args.NewColor);
    }

    private void OnAddCustomCategoryClick(object sender, RoutedEventArgs e)
    {
        var name = NewCatNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var folder = string.IsNullOrWhiteSpace(NewCatFolderBox.Text)
            ? PathSanitizer.SanitizeFolderName(name, "Custom-Projects")
            : PathSanitizer.SanitizeFolderName(NewCatFolderBox.Text, "Custom-Projects");

        var subfolders = NewCatSubfoldersBox.Text
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var glyph = NewCatGlyphCombo.SelectedItem is GlyphChoice choice ? choice.Glyph : "\uE8B7";

        _customCategories.Add(new CustomCategoryDefinition
        {
            Id = $"{PathSanitizer.SanitizeFolderName(name, "cat").ToLowerInvariant()}-{Guid.NewGuid().ToString("N")[..5]}",
            DisplayName = name,
            FolderName = folder,
            ShortDescription = $"Пользовательская категория ({folder})",
            Glyph = glyph,
            AccentHex = _newCatAccentHex,
            DefaultSubfolders = subfolders
        });

        NewCatNameBox.Text = string.Empty;
        NewCatFolderBox.Text = string.Empty;
        UpdateNoCategoriesHint();
    }

    private void OnRemoveCustomCategoryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            var item = _customCategories.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                _customCategories.Remove(item);
                UpdateNoCategoriesHint();
            }
        }
    }

    private void UpdateNoCategoriesHint() =>
        NoCustomCategoriesText.Visibility = _customCategories.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private async void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _ownerHwnd);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            WorkspacePathBox.Text = folder.Path;
        }
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e) =>
        await ViewModel.CheckForUpdatesAsync(silent: false);

    private void OnDialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        Closed -= OnDialogClosed;
        Bindings.StopTracking();
    }

    private static string GetSelectedTag(ComboBox combo, string fallback) =>
        combo.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : fallback;

    private static void SelectByTag(ComboBox combo, string tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private static string NormalizeHex(string? raw, string fallback) =>
        LiquidGlassThemeService.ToHex(LiquidGlassThemeService.ParseHexOrDefault(raw, LiquidGlassThemeService.ParseHexOrDefault(fallback, Colors.DeepSkyBlue)));
}
