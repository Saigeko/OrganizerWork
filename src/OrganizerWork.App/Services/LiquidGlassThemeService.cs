using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using OrganizerWork.Core.Models;
using Windows.Foundation;
using Windows.UI;
using WinRT.Interop;

namespace OrganizerWork.App.Services;

public sealed record GlassThemePreset(
    string Name,
    string ThemeMode,
    string BackdropStyle,
    string AccentHex,
    string GlassTintHex,
    double GlassOpacity,
    double SpecularIntensity,
    int CornerRadius);

public sealed class LiquidGlassThemeService
{
    private static readonly ConcurrentDictionary<string, SolidColorBrush> CachedHexBrushes = new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush GetCachedBrush(string? hex, string fallbackHex = "#38BDF8")
    {
        var key = string.IsNullOrWhiteSpace(hex) ? fallbackHex : hex.Trim();
        return CachedHexBrushes.GetOrAdd(key, static k => new SolidColorBrush(ParseHexOrDefault(k, Color.FromArgb(255, 56, 189, 248))));
    }

    public static IReadOnlyList<GlassThemePreset> Presets { get; } =
    [
        new("Liquid Ocean (Dark)", "Dark", "LiquidGlass", "#38BDF8", "#0F172A", 0.58, 0.36, 14),
        new("Frosted Ice (Light)", "Light", "LiquidGlass", "#0284C7", "#F1F5F9", 0.68, 0.72, 14),
        new("Cyber Violet", "Dark", "LiquidGlass", "#C084FC", "#1A102B", 0.56, 0.38, 16),
        new("Emerald Glass", "Dark", "LiquidGlass", "#34D399", "#0B1F1A", 0.58, 0.34, 14),
        new("Sunset Amber", "Dark", "LiquidGlass", "#FB923C", "#241610", 0.60, 0.34, 14),
        new("Obsidian Minimal", "Dark", "MicaAlt", "#60A5FA", "#090D16", 0.82, 0.20, 10)
    ];

    public static void ApplyToWindow(
        Window window,
        FrameworkElement rootElement,
        UiAppearanceSettings settings,
        params Border[] glassPanels)
    {
        var requestedTheme = settings.ThemeMode switch
        {
            "Dark" => ElementTheme.Dark,
            "Light" => ElementTheme.Light,
            _ => ElementTheme.Default
        };

        rootElement.RequestedTheme = requestedTheme;
        var isDark = rootElement.ActualTheme == ElementTheme.Dark
                     || (requestedTheme == ElementTheme.Dark);

        ApplyBackdrop(window, settings.BackdropStyle);
        UpdateTitleBarColors(window, isDark);

        var accent = ParseHexOrDefault(settings.AccentColorHex, Color.FromArgb(255, 56, 189, 248));
        var tint = ParseHexOrDefault(
            settings.GlassTintHex,
            isDark ? Color.FromArgb(255, 17, 25, 39) : Color.FromArgb(255, 241, 245, 249));

        var opacity = Math.Clamp(settings.GlassOpacity, 0.20, 0.95);
        var specular = Math.Clamp(settings.SpecularIntensity, 0.05, 0.85);
        var cornerRadius = new CornerRadius(Math.Clamp(settings.CornerRadius, 4, 24));

        var baseAlpha = (byte)Math.Round(opacity * 255);
        var innerAlpha = (byte)Math.Round(Math.Clamp(opacity - 0.12, 0.14, 0.90) * 255);
        var highlightAlpha = (byte)Math.Round(specular * (isDark ? 90 : 185));
        var edgeHighAlpha = (byte)Math.Round(specular * (isDark ? 125 : 220));
        var edgeLowAlpha = (byte)Math.Round(specular * (isDark ? 35 : 85));

        var specularTint = isDark
            ? Color.FromArgb(highlightAlpha, 255, 255, 255)
            : Color.FromArgb(highlightAlpha, 255, 255, 255);

        var glassFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = BlendOver(tint, specularTint, isDark ? 0.16 : 0.35, baseAlpha), Offset = 0.0 },
                new GradientStop { Color = Color.FromArgb(baseAlpha, tint.R, tint.G, tint.B), Offset = 0.48 },
                new GradientStop { Color = Color.FromArgb((byte)Math.Min(255, baseAlpha + 12), tint.R, tint.G, tint.B), Offset = 1.0 }
            }
        };

        var glassBorder = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(edgeHighAlpha, 255, 255, 255), Offset = 0.0 },
                new GradientStop { Color = Color.FromArgb(edgeLowAlpha, accent.R, accent.G, accent.B), Offset = 0.5 },
                new GradientStop { Color = Color.FromArgb((byte)(edgeHighAlpha * 0.65), 255, 255, 255), Offset = 1.0 }
            }
        };

        var solidTint = settings.BackdropStyle == "Solid"
            ? new SolidColorBrush(Color.FromArgb(255, tint.R, tint.G, tint.B))
            : null;

        rootElement.Resources["LiquidGlassPanelBrush"] = glassFill;
        rootElement.Resources["LiquidGlassBorderBrush"] = glassBorder;
        rootElement.Resources["LiquidGlassAccentBrush"] = new SolidColorBrush(accent);
        rootElement.Resources["LiquidGlassAccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(42, accent.R, accent.G, accent.B));
        rootElement.Resources["LiquidGlassCardBrush"] = new SolidColorBrush(Color.FromArgb(innerAlpha, tint.R, tint.G, tint.B));

        if (rootElement is Panel rootPanel)
        {
            rootPanel.Background = solidTint ?? new SolidColorBrush(Colors.Transparent);
        }
        else if (rootElement is Page page && page.Content is Panel pagePanel)
        {
            pagePanel.Background = solidTint ?? new SolidColorBrush(Colors.Transparent);
        }

        foreach (var panel in glassPanels)
        {
            panel.Background = glassFill;
            panel.BorderBrush = glassBorder;
            panel.CornerRadius = cornerRadius;
            panel.BorderThickness = new Thickness(1);
        }
    }

    public static Color ParseHexOrDefault(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 && uint.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return Color.FromArgb(
                255,
                (byte)((rgb >> 16) & 0xFF),
                (byte)((rgb >> 8) & 0xFF),
                (byte)(rgb & 0xFF));
        }

        if (clean.Length == 8 && uint.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
        {
            return Color.FromArgb(
                (byte)((argb >> 24) & 0xFF),
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF));
        }

        return fallback;
    }

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static Color BlendOver(Color baseColor, Color overlay, double ratio, byte alpha)
    {
        var r = (byte)Math.Clamp(baseColor.R * (1 - ratio) + overlay.R * ratio, 0, 255);
        var g = (byte)Math.Clamp(baseColor.G * (1 - ratio) + overlay.G * ratio, 0, 255);
        var b = (byte)Math.Clamp(baseColor.B * (1 - ratio) + overlay.B * ratio, 0, 255);
        return Color.FromArgb(alpha, r, g, b);
    }

    private static void ApplyBackdrop(Window window, string backdropStyle)
    {
        try
        {
            window.SystemBackdrop = backdropStyle switch
            {
                "Mica" => new MicaBackdrop { Kind = MicaKind.Base },
                "MicaAlt" => new MicaBackdrop { Kind = MicaKind.BaseAlt },
                "Solid" => null,
                _ => new DesktopAcrylicBackdrop()
            };
        }
        catch
        {
            try
            {
                window.SystemBackdrop = new MicaBackdrop();
            }
            catch
            {
                window.SystemBackdrop = null;
            }
        }
    }

    private static void UpdateTitleBarColors(Window window, bool isDark)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);
            var titleBar = appWindow.TitleBar;

            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = isDark ? Colors.White : Colors.Black;
            titleBar.ButtonHoverForegroundColor = isDark ? Colors.White : Colors.Black;
            titleBar.ButtonHoverBackgroundColor = isDark
                ? Color.FromArgb(30, 255, 255, 255)
                : Color.FromArgb(20, 0, 0, 0);
        }
        catch
        {
            // Title bar customization may not be supported on older Windows builds.
        }
    }
}
