using StardewModdingAPI;
using StardewValley;

namespace QuickTools;

/// <summary>开关状态，以及“这一行能不能执行、要不要再按一次”的判断。</summary>
internal static class Runner
{
    private const long ConfirmWindowMs = 1000;

    private static readonly HashSet<string> Active = new();
    private static string? pendingId;
    private static long pendingAt;
    private static string message = "";
    private static long messageAt;

    public static bool On(string id) => Active.Contains(id);

    public static void Reset()
    {
        if (Context.IsWorldReady && Active.Contains("noclip"))
            Game1.player.ignoreCollisions = false;
        Active.Clear();
        pendingId = null;
    }

    public static bool Multiplayer => Context.IsWorldReady && Context.IsMultiplayer;

    public static bool Waiting(Row row) => pendingId == row.Id && Environment.TickCount64 - pendingAt <= ConfirmWindowMs;

    public static void Say(string text)
    {
        message = text;
        messageAt = Environment.TickCount64;
    }

    public static string Message => Environment.TickCount64 - messageAt <= 2500 ? message : "";

    public static string? Blocked(Row row) => row.HostOnly && !Context.IsMainPlayer ? "只有房主能改" : null;

    public static void Trigger(Row row)
    {
        if (row.Info)
            return;
        string? blocked = Blocked(row);
        if (blocked != null)
        {
            Say(blocked);
            Game1.playSound("cancel");
            return;
        }

        bool turningOff = row.IsToggle && On(row.Id);
        if (!turningOff && Multiplayer && row.Shared())
        {
            if (!Waiting(row))
            {
                pendingId = row.Id;
                pendingAt = Environment.TickCount64;
                Say("对方看得到，再按一次确认");
                Game1.playSound("tinyWhip");
                return;
            }
            pendingId = null;
        }

        if (row.IsToggle)
        {
            if (turningOff)
            {
                Active.Remove(row.Id);
                if (row.Id == "noclip")
                    Game1.player.ignoreCollisions = false;
            }
            else
                Active.Add(row.Id);
            Say("");
            // Game1.playSound 只在本机出声，不会传给别人
            Game1.playSound(turningOff ? "bigDeSelect" : "bigSelect");
        }
        else
        {
            Say("已执行");
            Game1.playSound("smallSelect");
            row.Run();
        }
    }
}
