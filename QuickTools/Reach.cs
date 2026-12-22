using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace QuickTools;

/// <summary>一键操作作用的范围：算格子、框选、在自己屏幕上画出来。</summary>
internal static class Reach
{
    public const int Around = 0, Facing = 1, Cursor = 2, Picked = 3, WholeMap = 4;
    public const int MaxSize = 41;
    public static readonly string[] Modes = { "自己周围", "面朝方向", "鼠标位置", "框选区域", "整张地图" };

    private static (string Location, Rectangle Area)? picked;
    private static Point cursor;
    private static long flashUntil;

    /// <summary>正在等用户在地上拖出一个框。</summary>
    public static bool Picking { get; private set; }
    public static Point? DragStart { get; private set; }
    private static Point dragEnd;

    public static void Reset()
    {
        picked = null;
        Picking = false;
        DragStart = null;
        flashUntil = 0;
    }

    /// <summary>记住鼠标最后停在哪一格（点菜单时鼠标在菜单上，不能现取）。</summary>
    public static void TrackCursor(Vector2 tile) => cursor = tile.ToPoint();

    public static Rectangle Area(Config config)
    {
        int width = Math.Clamp(config.RangeWidth, 1, MaxSize);
        int height = Math.Clamp(config.RangeHeight, 1, MaxSize);
        Point me = Game1.player.TilePoint;
        switch (config.RangeMode)
        {
            case Facing:
                // 宽是左右，高是往前多远
                return Game1.player.FacingDirection switch
                {
                    0 => new Rectangle(me.X - width / 2, me.Y - height, width, height),
                    1 => new Rectangle(me.X + 1, me.Y - width / 2, height, width),
                    3 => new Rectangle(me.X - height, me.Y - width / 2, height, width),
                    _ => new Rectangle(me.X - width / 2, me.Y + 1, width, height)
                };
            case Cursor:
                return new Rectangle(cursor.X - width / 2, cursor.Y - height / 2, width, height);
            case Picked:
                return picked is { } chosen && chosen.Location == Game1.currentLocation.NameOrUniqueName ? chosen.Area : Rectangle.Empty;
            case WholeMap:
                return new Rectangle(-1000, -1000, 100000, 100000);
            default:
                return new Rectangle(me.X - width / 2, me.Y - height / 2, width, height);
        }
    }

    /// <summary>执行一键操作前取范围；没框选过就提示并返回 false。</summary>
    public static bool TryUse(Config config, out Func<Vector2, bool> inside)
    {
        Rectangle area = Area(config);
        inside = tile => area.Contains((int)tile.X, (int)tile.Y);
        if (area.IsEmpty)
        {
            Runner.Say("这张地图还没框选范围");
            return false;
        }
        flashUntil = Environment.TickCount64 + 700;
        return true;
    }

    public static bool Flashing => Environment.TickCount64 < flashUntil;

    public static void StartPicking()
    {
        Picking = true;
        DragStart = null;
    }

    public static void CancelPicking()
    {
        Picking = false;
        DragStart = null;
    }

    public static void BeginDrag(Vector2 tile) => DragStart = dragEnd = tile.ToPoint();

    public static void Drag(Vector2 tile) => dragEnd = tile.ToPoint();

    public static void EndDrag(Config config, Action save)
    {
        if (DragStart == null)
            return;
        Rectangle area = DragArea();
        picked = (Game1.currentLocation.NameOrUniqueName, area);
        config.RangeMode = Picked;
        save();
        CancelPicking();
        Runner.Say($"框好了 {area.Width}×{area.Height}");
    }

    private static Rectangle DragArea()
    {
        Point start = DragStart ?? dragEnd;
        int x = Math.Min(start.X, dragEnd.X);
        int y = Math.Min(start.Y, dragEnd.Y);
        return new Rectangle(x, y, Math.Abs(start.X - dragEnd.X) + 1, Math.Abs(start.Y - dragEnd.Y) + 1);
    }

    /// <summary>画在本机屏幕的地面上。</summary>
    public static void Draw(SpriteBatch b, Config config)
    {
        Rectangle area;
        if (Picking)
        {
            if (DragStart == null)
                return;
            area = DragArea();
        }
        else if (config.RangeMode == WholeMap)
            return;
        else
            area = Area(config);
        if (area.IsEmpty)
            return;

        Vector2 corner = Game1.GlobalToLocal(Game1.viewport, new Vector2(area.X * 64, area.Y * 64));
        var box = new Rectangle((int)corner.X, (int)corner.Y, area.Width * 64, area.Height * 64);
        b.Draw(Game1.staminaRect, box, Color.Lime * 0.16f);
        const int line = 4;
        Color edge = Color.LimeGreen * 0.8f;
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y, box.Width, line), edge);
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Bottom - line, box.Width, line), edge);
        b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y, line, box.Height), edge);
        b.Draw(Game1.staminaRect, new Rectangle(box.Right - line, box.Y, line, box.Height), edge);
    }
}
