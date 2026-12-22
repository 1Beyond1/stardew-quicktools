using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace QuickTools;

/// <summary>游戏停手的外壳：只在打字和用手柄时套上。平时小窗直接画在画面上，键盘归游戏。</summary>
internal sealed class PanelMenu : IClickableMenu
{
    private readonly Panel panel;
    private readonly Action finishedTyping;

    /// <summary>只是为打字临时套上的，关掉后小窗留在画面上。</summary>
    public bool Temporary;
    public Action Closed = () => { };

    public PanelMenu(Panel panel, Action finishedTyping)
    {
        this.panel = panel;
        this.finishedTyping = finishedTyping;
    }

    public override bool readyToClose() => true;
    public override bool areGamePadControlsImplemented() => true;
    public override bool showWithoutTransparencyIfOptionIsSet() => false;
    protected override void cleanupBeforeExit()
    {
        panel.Reset();
        Closed();
    }
    public override void emergencyShutDown() => panel.Reset();

    public override bool isWithinBounds(int x, int y) => panel.Bounds.Contains(x, y);
    public override void receiveLeftClick(int x, int y, bool playSound = true) => panel.Click(x, y);
    public override void leftClickHeld(int x, int y) => panel.Drag(x, y);
    public override void releaseLeftClick(int x, int y) => panel.Release();
    public override void receiveRightClick(int x, int y, bool playSound = true) => panel.RightClick(x, y);
    public override void receiveScrollWheelAction(int direction) => panel.Scroll(direction);
    public override void receiveKeyPress(Keys key) => panel.Keyboard(key);

    public override void update(GameTime time)
    {
        base.update(time);
        panel.Update();
        if (Temporary && !panel.Typing && panel.Binding == null)
            finishedTyping();
    }

    public override void draw(SpriteBatch b)
    {
        panel.Draw(b);
        drawMouse(b);
    }
}

/// <summary>管小窗开关，以及画面上小窗的鼠标和滚轮。</summary>
internal sealed class Host
{
    private static Host? instance;

    private readonly IModHelper helper;
    private readonly Config config;
    private readonly Pages pages;
    private readonly Action save;
    private Panel? panel;
    /// <summary>画面上的小窗是否开着。</summary>
    private bool overlay;

    public Host(IModHelper helper, Config config, Pages pages, Action save, Harmony harmony)
    {
        this.helper = helper;
        this.config = config;
        this.pages = pages;
        this.save = save;
        instance = this;
        pages.PickRange = PickRange;
        // 鼠标停在小窗上时，滚轮只滚列表，不换手上的工具
        harmony.Patch(AccessTools.Method(typeof(Game1), nameof(Game1.pressSwitchToolButton)),
            prefix: new HarmonyMethod(typeof(Host), nameof(KeepTool)));
    }

    private static bool KeepTool() => instance is not { } host || !(host.MouseOverOverlay() || host.Resizing());

    /// <summary>范围框该不该画。</summary>
    private bool RangeVisible => Context.IsWorldReady && !Game1.eventUp && Game1.currentMinigame == null
        && (config.RangeAlways || Reach.Picking || Reach.Flashing
            || (panel is { ShowsRange: true } && IsOpen));

    private bool Resizing() => RangeVisible && Game1.activeClickableMenu == null
        && (helper.Input.IsDown(SButton.LeftControl) || helper.Input.IsDown(SButton.RightControl));

    private Panel Panel => panel ??= new Panel(pages, config, save)
    {
        Close = Close,
        NeedKeyboard = NeedKeyboard
    };

    private bool OverlayVisible => overlay && Context.IsWorldReady && Game1.activeClickableMenu == null
        && !Game1.eventUp && Game1.currentMinigame == null && Game1.displayHUD;

    private static Point Mouse => new(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));

    private bool MouseOverOverlay() => OverlayVisible && Panel.Bounds.Contains(Mouse);

    public bool IsOpen => overlay || Game1.activeClickableMenu is PanelMenu;

    private PanelMenu ShowMenu()
    {
        overlay = false;
        var menu = new PanelMenu(Panel, FinishedTyping);
        // 打完字顺手点了传送、商店之类会把外壳关掉，小窗要留着
        menu.Closed = () => { if (menu.Temporary) overlay = true; };
        Game1.activeClickableMenu = menu;
        return menu;
    }

    public void Open(bool gamepad = false)
    {
        // 手柄点不了画面上的小窗，呼出时套上外壳
        if (gamepad)
            ShowMenu();
        else
            overlay = true;
        Panel.UsingPad = gamepad;
        Panel.OnOpen();
    }

    /// <summary>让开小窗，在地上拖一个框。</summary>
    public void PickRange()
    {
        if (Game1.activeClickableMenu is PanelMenu)
            Close();
        Reach.StartPicking();
        Runner.Say("按住左键拖出范围，右键取消");
    }

    public void Close()
    {
        overlay = false;
        panel?.Reset();
        if (Game1.activeClickableMenu is PanelMenu menu)
        {
            menu.Temporary = false;
            menu.exitThisMenuNoSound();
        }
    }

    private void NeedKeyboard()
    {
        if (overlay)
            ShowMenu().Temporary = true;
    }

    private void FinishedTyping()
    {
        if (Game1.activeClickableMenu is PanelMenu menu)
        {
            menu.exitThisMenuNoSound();
            overlay = true;
        }
    }

    // ---------------- SMAPI 事件 ----------------

    public void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        if (Reach.Picking && Game1.activeClickableMenu == null && e.Button is SButton.MouseLeft or SButton.MouseRight
            && !(OverlayVisible && Panel.Bounds.Contains(Mouse)))
        {
            helper.Input.Suppress(e.Button);
            if (e.Button == SButton.MouseRight)
                Reach.CancelPicking();
            else
                Reach.BeginDrag(e.Cursor.Tile);
            return;
        }
        var menu = Game1.activeClickableMenu as PanelMenu;
        bool visible = menu != null || OverlayVisible;

        if (visible && Panel.Binding != null)
        {
            helper.Input.Suppress(e.Button);
            Panel.Bind(e.Button);
            return;
        }

        if (menu != null && PadKey(e.Button) is { } key)
        {
            helper.Input.Suppress(e.Button);
            Panel.UsingPad = true;
            Panel.Key(key);
            return;
        }

        if (e.Button == config.PadKey)
        {
            if (visible)
            {
                helper.Input.Suppress(e.Button);
                Close();
            }
            else if (Context.IsPlayerFree)
            {
                helper.Input.Suppress(e.Button);
                Open(gamepad: true);
            }
            return;
        }

        if (e.Button == config.MenuKey)
        {
            if (visible)
            {
                helper.Input.Suppress(e.Button);
                Close();
            }
            else if (Context.IsPlayerFree)
            {
                helper.Input.Suppress(e.Button);
                Open();
            }
            return;
        }

        if (menu != null)
            return;

        if (OverlayVisible && e.Button is SButton.MouseLeft or SButton.MouseRight)
        {
            var mouse = Mouse;
            if (Panel.Bounds.Contains(mouse))
            {
                helper.Input.Suppress(e.Button);
                if (e.Button == SButton.MouseLeft)
                    Panel.Click(mouse.X, mouse.Y);
                else
                    Panel.RightClick(mouse.X, mouse.Y);
                return;
            }
        }

        // 快捷键：聊天框或别的输入框开着时不响应
        if (Game1.keyboardDispatcher.Subscriber != null)
            return;
        if (e.Button == SButton.Escape)
            Reach.CancelPicking();
        foreach (var (id, button) in config.Hotkeys)
        {
            if (button != e.Button || pages.Find(id) is not { } row)
                continue;
            // 执行类功能要在能自由行动时才用；开关随时可以切（比如钓鱼途中）
            if (row.IsToggle || Context.IsPlayerFree)
                Runner.Trigger(row);
            return;
        }
    }

    /// <summary>手柄按键在小窗里等同于哪个键。</summary>
    private Keys? PadKey(SButton button)
    {
        var kind = panel?.Kind ?? PageKind.Rows;
        return button switch
        {
            SButton.DPadUp or SButton.LeftThumbstickUp => Keys.Up,
            SButton.DPadDown or SButton.LeftThumbstickDown => Keys.Down,
            SButton.DPadLeft or SButton.LeftThumbstickLeft => Keys.Left,
            SButton.DPadRight or SButton.LeftThumbstickRight => Keys.Right,
            SButton.ControllerA => Keys.Enter,
            SButton.ControllerB or SButton.ControllerStart => Keys.Escape,
            SButton.LeftShoulder => Keys.Q,
            SButton.RightShoulder => Keys.E,
            SButton.ControllerX => kind == PageKind.Items ? Keys.V : Keys.Delete,
            SButton.ControllerY => Keys.C,
            SButton.RightTrigger => kind == PageKind.Backpack ? Keys.R : Keys.G,
            SButton.LeftTrigger => kind == PageKind.Backpack ? Keys.F : null,
            _ => null
        };
    }

    public void OnUpdateTicked()
    {
        pages.Extras.Update();
        var cursor = helper.Input.GetCursorPosition();
        if (Game1.activeClickableMenu == null && !MouseOverOverlay())
            Reach.TrackCursor(cursor.Tile);
        if (Reach.DragStart != null)
        {
            if (helper.Input.IsDown(SButton.MouseLeft) || helper.Input.IsSuppressed(SButton.MouseLeft))
                Reach.Drag(cursor.Tile);
            else
                Reach.EndDrag(config, save);
        }
        if (!OverlayVisible)
            return;
        Panel.Update();
        if (!Panel.Dragging)
            return;
        if (helper.Input.IsDown(SButton.MouseLeft) || helper.Input.IsSuppressed(SButton.MouseLeft))
            Panel.Drag(Mouse.X, Mouse.Y);
        else
            Panel.Release();
    }

    public void OnMouseWheelScrolled(object? sender, MouseWheelScrolledEventArgs e)
    {
        if (MouseOverOverlay())
            Panel.Scroll(e.Delta);
        else if (Resizing())
        {
            int step = Math.Sign(e.Delta);
            config.RangeWidth = Math.Clamp(config.RangeWidth + step, 1, Reach.MaxSize);
            config.RangeHeight = Math.Clamp(config.RangeHeight + step, 1, Reach.MaxSize);
            save();
            Runner.Say($"范围 {config.RangeWidth}×{config.RangeHeight}");
        }
    }

    public void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
    {
        if (!Context.IsWorldReady || Game1.eventUp || Game1.currentMinigame != null)
            return;
        if (Runner.On("xray"))
            Info.DrawXray(e.SpriteBatch);
        if (RangeVisible)
            Reach.Draw(e.SpriteBatch, config);
    }

    public void OnRenderedHud(object? sender, RenderedHudEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        if (config.ShowActive)
            DrawActive(e.SpriteBatch);
        if (OverlayVisible)
            Panel.Draw(e.SpriteBatch);
        else if (Game1.activeClickableMenu == null)
        {
            if (Runner.On("countdown") && Context.IsPlayerFree)
                Info.DrawCountdown(e.SpriteBatch, helper.Input.GetCursorPosition().Tile);
            // 用快捷键操作时小窗没开，结果提示在屏幕下方
            if (Runner.Message.Length > 0)
                DrawToast(e.SpriteBatch, Runner.Message);
        }
    }

    private static void DrawToast(SpriteBatch b, string text)
    {
        var size = Game1.smallFont.MeasureString(text);
        var at = new Vector2((Game1.uiViewport.Width - size.X) / 2, Game1.uiViewport.Height - 160);
        b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 14, (int)at.Y - 4, (int)size.X + 28, 38), Color.Black * 0.5f);
        b.DrawString(Game1.smallFont, text, at, Color.White);
    }

    /// <summary>左上角列出开着的开关。只画在本机屏幕上。</summary>
    private void DrawActive(SpriteBatch b)
    {
        int y = 72;
        foreach (var row in pages.All.SelectMany(page => page.Rows))
        {
            if (!row.IsToggle || !Runner.On(row.Id))
                continue;
            string text = row.Label() + (row.Number is { } number ? " " + number.Format(number.Get()) : "");
            var size = Game1.smallFont.MeasureString(text);
            b.Draw(Game1.staminaRect, new Rectangle(12, y, (int)size.X + 20, 34), Color.Black * 0.45f);
            b.DrawString(Game1.smallFont, text, new Vector2(22, y + 3), Color.White);
            y += 38;
        }
    }

    /// <summary>小窗常驻画面，换天换地图时内容要跟着更新。</summary>
    public void Refresh()
    {
        if (IsOpen)
            Panel.OnOpen();
    }

    public void Reset()
    {
        Reach.Reset();
        Info.Forget();
        pages.Extras.Forget();
        overlay = false;
        panel?.Reset();
    }
}
