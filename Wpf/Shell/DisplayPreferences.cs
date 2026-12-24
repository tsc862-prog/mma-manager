using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using MmaManager.Wpf.Mvvm;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf.Shell;

/// <summary>Presentation settings are machine-local and never change a career save.</summary>
public sealed class DisplayPreferences : ObservableObject
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MmaManager", "display.json");
    public static DisplayPreferences Current { get; } = new();
    public int[] TextSizes { get; } = [100, 115, 130];
    public string[] Densities { get; } = ["Comfortable", "Compact"];
    private int _textSize = 100;
    private string _density = "Comfortable";
    public int TextSize
    {
        get => _textSize;
        set
        {
            if (!TextSizes.Contains(value) || !Set(ref _textSize, value)) return;
            Apply();
            Save();
            OnPropertyChanged(nameof(IsText100));
            OnPropertyChanged(nameof(IsText115));
            OnPropertyChanged(nameof(IsText130));
        }
    }
    // Which size is in use, for the start menu's choice row.
    public bool IsText100 => _textSize == 100;
    public bool IsText115 => _textSize == 115;
    public bool IsText130 => _textSize == 130;
    public string Density
    {
        get => _density;
        set { if (Densities.Contains(value) && Set(ref _density, value)) { Apply(); Save(); } }
    }
    private bool _quietBriefing = true;
    /// <summary>Open the briefing even when the clock stopped with nothing needing you (else a toast offers it).</summary>
    public bool BriefingOnQuietWeeks
    {
        get => _quietBriefing;
        set { if (Set(ref _quietBriefing, value)) Save(); }
    }
    public void Initialize()
    {
        bool chosen = false;
        if (!MainViewModel.HeadlessAutoBoot)
            try
            {
                if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) is { } s)
                {
                    if (TextSizes.Contains(s.TextSize)) { _textSize = s.TextSize; chosen = true; }
                    if (Densities.Contains(s.Density)) _density = s.Density;
                    _quietBriefing = s.QuietBriefing ?? true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        // Nothing chosen on this machine: size to the screen. (Harness renders stay at 100% unless
        // they say which screen they are drawing, so every other review render is unchanged.)
        if (!chosen && (!MainViewModel.HeadlessAutoBoot || ScreenArea.Override is not null))
            _textSize = DefaultFor(ScreenArea.Work);
        Apply();
    }

    /// <summary>
    /// The out-of-the-box size for a screen's work area (in device-independent pixels, so Windows'
    /// own scaling is already in it): 130% on a 1440p-class desk, 115% on a 1080p one, 100% below
    /// (a 1366 x 768 laptop, or 1080p already scaled up by Windows).
    /// </summary>
    public static int DefaultFor(Rect work) => work.Height >= 1300 && work.Width >= 2200 ? 130
        : work.Height >= 980 && work.Width >= 1700 ? 115
        : 100;
    private void Apply()
    {
        if (Application.Current is not { } app) return;
        double scale = TextSize / 100.0;
        // The size is a zoom on the whole window's content (main desk, fight night, the Table):
        // every screen sizes its text with literal values, so scaling the content is what makes
        // all of it - text, the pictures beside it, the spacing between - grow together, as
        // Windows' own display scaling would. Windows and the desk are measured inside the zoom.
        var zoom = new ScaleTransform(scale, scale);
        zoom.Freeze();
        app.Resources["UiScale"] = zoom;
        app.Resources["BodyFontSize"] = 13.0;
        app.Resources["TableRowHeight"] = Density == "Compact" ? 25.0 : 33.0;
        app.Resources["FightRowHeight"] = Density == "Compact" ? 54.0 : 68.0;
        app.Resources["ItemPadding"] = new Thickness(6, Density == "Compact" ? 3 : 7, 6, Density == "Compact" ? 3 : 7);
    }

    /// <summary>Pick a text size (the start menu's Text size row).</summary>
    public System.Windows.Input.ICommand SetTextSizeCommand => _setTextSize ??= new RelayCommand<object>(o =>
    {
        if (int.TryParse(o?.ToString(), out int size)) TextSize = size;
    });
    private System.Windows.Input.ICommand? _setTextSize;

    /// <summary>Make a window's content follow the text size (its root element zooms with it).</summary>
    public static void Zoom(FrameworkElement root) => root.SetResourceReference(FrameworkElement.LayoutTransformProperty, "UiScale");

    private sealed record Settings(int TextSize, string Density, bool? QuietBriefing = null);
    private void Save()
    {
        if (MainViewModel.HeadlessAutoBoot) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings(TextSize, Density, BriefingOnQuietWeeks)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
