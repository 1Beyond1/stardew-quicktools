using StardewModdingAPI;

namespace QuickTools;

/// <summary>存在本机模组目录的 config.json，不会同步给别人。开关状态故意不保存：每次进游戏默认全关。</summary>
internal sealed class Config
{
    public SButton MenuKey { get; set; } = SButton.Insert;
    /// <summary>左上角列出开着的功能。</summary>
    public bool ShowActive { get; set; } = true;
    public bool BlockMyBroadcasts { get; set; } = true;
    /// <summary>-1 表示用默认位置（屏幕左侧居中）。</summary>
    public int WindowX { get; set; } = -1;
    public int WindowY { get; set; } = -1;
    public int WindowWidth { get; set; } = 680;
    public int WindowHeight { get; set; } = 620;
    /// <summary>手柄上开关小窗的键。</summary>
    public SButton PadKey { get; set; } = SButton.LeftStick;
    /// <summary>一键操作的范围，见 <see cref="Reach"/>。</summary>
    public int RangeMode { get; set; }
    public int RangeWidth { get; set; } = 5;
    public int RangeHeight { get; set; } = 5;
    public bool RangeAlways { get; set; }
    public HashSet<string> ShipCategories { get; set; } = new();
    public List<string> Favorites { get; set; } = new();
    public List<string> Recent { get; set; } = new();
    public Dictionary<string, SButton> Hotkeys { get; set; } = new();
    public Dictionary<string, double> Numbers { get; set; } = new();
    public Dictionary<string, List<SavedPoint>> Points { get; set; } = new();
}

internal sealed class SavedPoint
{
    public string Location { get; set; } = "";
    public string Label { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
}
