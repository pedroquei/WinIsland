using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using WinIsland.Models;

namespace WinIsland.Helpers;

/// <summary>
/// Builds consistent dark autocomplete location rows shared by WeatherView in the pill and SettingsWindow.
/// </summary>
internal static class WeatherLocationUiHelper
{
    internal static readonly FontFamily UiFontFamily = new("Segoe UI");
    private static readonly FontFamily PhosphorFontFamily = new("ms-appx:///Assets/Fonts/Phosphor.ttf#Phosphor");
    private static readonly SolidColorBrush AccentPinBrush = new(Color.FromArgb(0xFF, 0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush PrimaryTextBrush = new(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SecondaryTextBrush = new(Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA));
    private static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);

    public static Button CreateSuggestionButton(
        LocationSuggestion suggestion,
        FontFamily? primaryFont,
        Action<LocationSuggestion> onClick)
    {
        var rowGrid = new Grid { ColumnSpacing = 8 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pin = new TextBlock
        {
            Text = "\uE316",
            FontFamily = PhosphorFontFamily,
            FontSize = 13,
            Padding = new Thickness(0, 2, 0, 2),
            Foreground = AccentPinBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            UseLayoutRounding = true,
            IsHitTestVisible = false
        };
        Grid.SetColumn(pin, 0);

        var nameText = new TextBlock
        {
            Text = suggestion.Name,
            FontSize = 12,
            Foreground = PrimaryTextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (primaryFont is not null)
        {
            nameText.FontFamily = primaryFont;
        }
        Grid.SetColumn(nameText, 1);

        var subText = new TextBlock
        {
            Text = suggestion.SecondaryLabel,
            FontSize = 12,
            Foreground = SecondaryTextBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (primaryFont is not null)
        {
            subText.FontFamily = primaryFont;
        }
        Grid.SetColumn(subText, 2);

        rowGrid.Children.Add(pin);
        rowGrid.Children.Add(nameText);
        rowGrid.Children.Add(subText);

        var button = new Button
        {
            Content = rowGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = TransparentBrush,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 6, 8, 6)
        };
        button.Click += (_, _) => onClick(suggestion);
        return button;
    }
}
