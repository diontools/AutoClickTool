using System.Text.Json;
using System.Text.Json.Serialization;

namespace AutoClickTool;

internal enum MouseButton { Left, Right, Middle }

internal sealed class Settings
{
    public const int MinInterval = 10;
    public const int MaxInterval = 3_600_000;
    public const int MaxCount = 999_999_999;
    public const int MaxFunctionKey = 11; // F12 はデバッガー用に予約されている

    public int IntervalMs { get; set; } = 100;
    public MouseButton Button { get; set; }
    public bool DoubleClick { get; set; }
    public bool UseFixedPosition { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public bool LimitCount { get; set; }
    public int Count { get; set; } = 100;
    public int HotkeyFunction { get; set; } = 6;
    public bool HotkeyCtrl { get; set; }
    public bool HotkeyShift { get; set; }
    public bool HotkeyAlt { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AutoClickTool", "settings.json");

    public static Settings Load()
    {
        Settings s;
        try
        {
            s = JsonSerializer.Deserialize(File.ReadAllBytes(FilePath), SettingsContext.Default.Settings) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            s = new();
        }

        // 手で編集された値も安全な範囲に収める。
        s.IntervalMs = Math.Clamp(s.IntervalMs, MinInterval, MaxInterval);
        s.Count = Math.Clamp(s.Count, 1, MaxCount);
        s.HotkeyFunction = Math.Clamp(s.HotkeyFunction, 1, MaxFunctionKey);
        if (!Enum.IsDefined(s.Button)) s.Button = MouseButton.Left;
        return s;
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(this, SettingsContext.Default.Settings));
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsContext : JsonSerializerContext;
