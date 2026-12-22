using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Tools;

namespace QuickTools;

/// <summary>
/// 修改器小窗本身：画和操作。平时用鼠标点，游戏不停手；
/// 打字和手柄操作时由 <see cref="Host"/> 套一层菜单外壳。
/// </summary>
internal sealed class Panel
{
    private const int TitleHeight = 58;
    private const int TabWidth = 122;
    private const int RowHeight = 48;
    private const int FooterHeight = 118;
    private const int Pad = 18;
    private const int MinWidth = 600;
    private const int MinHeight = 520;

    private sealed record ItemEntry(string Id, string Name, string Type, string English, string Initials);

    private static readonly (string Label, string? Type)[] Categories =
    {
        ("全部", null), ("收藏", "fav"), ("最近", "recent"), ("物品", "(O)"), ("大型制品", "(BC)"), ("家具", "(F)"),
        ("武器", "(W)"), ("帽子", "(H)"), ("上衣", "(S)"), ("裤子", "(P)"), ("鞋", "(B)"), ("工具", "(T)"), ("饰品", "(TR)")
    };
    private static readonly string[] QualityNames = { "普通", "银星", "金星", "铱星" };
    private static readonly int[] QualityValues = { 0, 1, 2, 4 };
    private static readonly string[] ToolLevels = { "初始", "铜", "钢", "金", "铱" };
    // 捡起来会触发全服广播或全队进度的东西，不放进列表
    private static readonly HashSet<string> Excluded = new() { "(O)73", "(O)858", "(O)GoldCoin", "(O)102", "(O)434" };
    private static List<ItemEntry>? allItems;

    private readonly Pages pages;
    private readonly Config config;
    private readonly Action save;
    private readonly TextBox input;
    private readonly List<(Rectangle Area, Action Click, Action? RightClick)> hits = new();

    private int page;
    private int selected;
    private int scroll;

    private NumberParam? editing;
    private bool searching;
    private string query = "";
    private List<ItemEntry> shown = new();
    private int category;
    private int quality;
    private int quantity = 1;
    private readonly NumberParam quantityParam;
    private Item? deleteItem;
    private long deleteAt;
    private Point? dragOffset;
    private bool resizing;

    /// <summary>正在等用户按键来绑定的行。</summary>
    public Row? Binding { get; private set; }

    public Action Close = () => { };
    /// <summary>要打字时先让游戏停手，免得 WASD 跑到角色身上。</summary>
    public Action NeedKeyboard = () => { };

    public Panel(Pages pages, Config config, Action save)
    {
        this.pages = pages;
        this.config = config;
        this.save = save;
        input = new TextBox(Game1.content.Load<Texture2D>("LooseSprites\\textBox"), null, Game1.smallFont, Game1.textColor)
        {
            limitWidth = false,
            textLimit = 30
        };
        quantityParam = new NumberParam { Get = () => quantity, Set = v => quantity = (int)v, Min = 1, Max = 999 };
    }

    private Page Current => pages.All[page];
    public PageKind Kind => Current.Kind;
    public bool Typing => editing != null || searching;

    public Rectangle Bounds
    {
        get
        {
            int screenWidth = Game1.uiViewport.Width;
            int screenHeight = Game1.uiViewport.Height;
            int width = Math.Clamp(config.WindowWidth, MinWidth, Math.Max(MinWidth, screenWidth));
            int height = Math.Clamp(config.WindowHeight, MinHeight, Math.Max(MinHeight, screenHeight));
            int x = config.WindowX < 0 ? 24 : config.WindowX;
            int y = config.WindowY < 0 ? (screenHeight - height) / 2 : config.WindowY;
            x = Math.Clamp(x, 0, Math.Max(0, screenWidth - width));
            y = Math.Clamp(y, 0, Math.Max(0, screenHeight - height));
            return new Rectangle(x, y, width, height);
        }
    }

    private Rectangle Body
    {
        get
        {
            var b = Bounds;
            return new Rectangle(b.X + TabWidth, b.Y + TitleHeight, b.Width - TabWidth - Pad, b.Height - TitleHeight - FooterHeight - Pad);
        }
    }

    private int ListTop => Body.Y + (Current.Kind == PageKind.Rows ? 0 : 108);
    private int VisibleRows => Math.Max(1, (Body.Bottom - ListTop) / RowHeight);
    private int Count => Current.Kind switch
    {
        PageKind.Items => shown.Count,
        PageKind.Backpack => BackpackSlots().Count,
        _ => Current.Rows.Count
    };

    /// <summary>现在停在要画范围框的页。</summary>
    public bool ShowsRange => Current.ShowsRange;
    /// <summary>最近一次是用手柄操作的（底下的提示换成手柄的）。</summary>
    public bool UsingPad;

    public void OnOpen()
    {
        pages.Refresh();
        if (Current.Kind == PageKind.Items)
            Filter(keepSelection: true);
        Select(selected);
    }

    public void StopTyping()
    {
        editing = null;
        searching = false;
        input.Selected = false;
        if (Game1.keyboardDispatcher.Subscriber == input)
            Game1.keyboardDispatcher.Subscriber = null;
    }

    public void Reset()
    {
        StopTyping();
        Binding = null;
        dragOffset = null;
        resizing = false;
        deleteItem = null;
    }

    private void SetPage(int index)
    {
        Reset();
        page = (index + pages.All.Count) % pages.All.Count;
        selected = 0;
        scroll = 0;
        pages.Refresh();
        if (Current.Kind == PageKind.Items)
            Filter(keepSelection: false);
        Game1.playSound("smallSelect");
    }

    private void Select(int index)
    {
        if (Count == 0)
        {
            selected = scroll = 0;
            return;
        }
        selected = Math.Clamp(index, 0, Count - 1);
        if (selected < scroll)
            scroll = selected;
        if (selected >= scroll + VisibleRows)
            scroll = selected - VisibleRows + 1;
        scroll = Math.Clamp(scroll, 0, Math.Max(0, Count - VisibleRows));
    }

    // ---------------- 绑定快捷键 ----------------

    private void StartBinding(Row row)
    {
        StopTyping();
        Binding = row;
        Game1.playSound("smallSelect");
    }

    /// <summary>把下一个按键交过来。</summary>
    public void Bind(SButton button)
    {
        var row = Binding;
        Binding = null;
        if (row == null || button == SButton.Escape)
            return;
        if (button is SButton.MouseLeft or SButton.MouseRight)
        {
            Runner.Say("取消绑定");
            return;
        }
        if (row == pages.PadKeyRow)
        {
            if (!button.TryGetController(out _))
                return;
            config.PadKey = button;
        }
        else if (row == pages.MenuKeyRow)
        {
            config.MenuKey = button;
        }
        else
        {
            if (button == config.MenuKey || button == config.PadKey)
            {
                Runner.Say("这个键不能用");
                return;
            }
            foreach (string id in config.Hotkeys.Where(pair => pair.Value == button).Select(pair => pair.Key).ToList())
                config.Hotkeys.Remove(id);
            config.Hotkeys[row.Id] = button;
        }
        save();
        Runner.Say("绑好了：" + button);
    }

    // ---------------- 输入框 ----------------

    private void EditNumber(NumberParam number)
    {
        StopTyping();
        NeedKeyboard();
        editing = number;
        input.Text = "";
        input.numbersOnly = true;
        Focus();
    }

    private void Search()
    {
        StopTyping();
        NeedKeyboard();
        searching = true;
        input.numbersOnly = false;
        input.Text = query;
        Focus();
    }

    private void Focus()
    {
        input.Selected = true;
        Game1.keyboardDispatcher.Subscriber = input;
    }

    private void CommitTyping()
    {
        if (editing != null && double.TryParse(input.Text, out double value))
            editing.Change(editing.FromTyped(value));
        StopTyping();
    }

    public void Update()
    {
        if (searching && input.Text != query)
        {
            query = input.Text;
            Filter(keepSelection: false);
        }
    }

    // ---------------- 物品 ----------------

    private static List<ItemEntry> LoadItems()
    {
        var list = new List<ItemEntry>();
        foreach (var type in ItemRegistry.ItemTypes)
        {
            foreach (string id in type.GetAllIds())
            {
                string qualified = type.Identifier + id;
                var data = type.GetData(id);
                if (data != null && !Excluded.Contains(qualified))
                {
                    list.Add(new ItemEntry(qualified, data.DisplayName, type.Identifier,
                        (data.InternalName ?? "").ToLowerInvariant(), ItemSearch.Initials(data.DisplayName)));
                }
            }
        }
        return list;
    }

    private void Filter(bool keepSelection)
    {
        allItems ??= LoadItems();
        string? type = Categories[category].Type;
        IEnumerable<ItemEntry> pool = type switch
        {
            null => allItems,
            "fav" => FromIds(config.Favorites),
            "recent" => FromIds(config.Recent),
            _ => allItems.Where(item => item.Type == type)
        };

        if (query.Trim().Length == 0)
        {
            // 不搜索时收藏排最前
            var favorites = config.Favorites.ToHashSet();
            shown = type == "recent" ? pool.ToList() : pool.OrderByDescending(item => favorites.Contains(item.Id)).ToList();
        }
        else
        {
            shown = pool
                .Select(item => (item, score: ItemSearch.Score(query, item.Name.ToLowerInvariant(), item.English, item.Id.ToLowerInvariant(), item.Initials)))
                .Where(hit => hit.score > 0)
                .OrderByDescending(hit => hit.score)
                .ThenByDescending(hit => config.Favorites.Contains(hit.item.Id))
                .ThenBy(hit => hit.item.Name.Length)
                .Select(hit => hit.item)
                .ToList();
        }

        if (!keepSelection)
            selected = scroll = 0;
    }

    private static IEnumerable<ItemEntry> FromIds(List<string> ids)
    {
        var byId = allItems!.ToDictionary(item => item.Id);
        foreach (string id in ids)
        {
            if (byId.TryGetValue(id, out var item))
                yield return item;
        }
    }

    private void GiveSelected()
    {
        if (selected < 0 || selected >= shown.Count)
            return;
        var item = shown[selected];
        bool ok = Cheats.Give(item.Id, quantity, QualityValues[quality]);
        Runner.Say(ok ? $"拿到 {item.Name} ×{quantity}" : "背包满了");
        Game1.playSound(ok ? "coin" : "cancel");
        if (!ok)
            return;
        config.Recent.Remove(item.Id);
        config.Recent.Insert(0, item.Id);
        if (config.Recent.Count > 30)
            config.Recent.RemoveRange(30, config.Recent.Count - 30);
        save();
    }

    private void ToggleFavorite()
    {
        if (selected < 0 || selected >= shown.Count)
            return;
        var item = shown[selected];
        if (!config.Favorites.Remove(item.Id))
        {
            config.Favorites.Add(item.Id);
            Runner.Say($"收藏了 {item.Name}");
        }
        else
            Runner.Say($"取消收藏 {item.Name}");
        save();
        Game1.playSound("smallSelect");
        // 列表顺序不跟着跳，只有“收藏”分类需要把取消掉的拿走
        if (Categories[category].Type == "fav")
        {
            Filter(keepSelection: true);
            Select(selected);
        }
    }

    private void ChangeQuantity(int direction)
    {
        int step = quantity + direction > 10 && quantity >= 10 ? 10 : 1;
        quantity = Math.Clamp(quantity + direction * step, 1, 999);
    }

    private void ChangeCategory(int direction)
    {
        category = (category + direction + Categories.Length) % Categories.Length;
        Filter(keepSelection: false);
    }

    // ---------------- 背包 ----------------

    private static List<int> BackpackSlots()
    {
        var items = Game1.player.Items;
        return Enumerable.Range(0, items.Count).Where(i => items[i] != null).ToList();
    }

    private (int Slot, Item Item)? SelectedItem()
    {
        var slots = BackpackSlots();
        if (slots.Count == 0)
            return null;
        int slot = slots[Math.Clamp(selected, 0, slots.Count - 1)];
        return (slot, Game1.player.Items[slot]);
    }

    private static bool HasQuality(Item item) => item is StardewValley.Object && item.TypeDefinitionId == "(O)";

    private static bool Upgradable(Item item) => item is Tool tool && item is not MeleeWeapon
        && Game1.toolData.Any(pair => pair.Value.ConventionalUpgradeFrom == tool.QualifiedItemId);

    private NumberParam StackParam(Item item) => new()
    {
        Get = () => item.Stack,
        Set = v => item.Stack = (int)v,
        Min = 1,
        Max = Math.Max(1, item.maximumStackSize())
    };

    private void ChangeStack(int direction)
    {
        if (SelectedItem() is not { } chosen)
            return;
        var number = StackParam(chosen.Item);
        int step = chosen.Item.Stack + direction > 10 && chosen.Item.Stack >= 10 ? 10 : 1;
        number.Change(chosen.Item.Stack + direction * step);
    }

    /// <summary>物品改品质；工具升一级。</summary>
    private void Improve()
    {
        if (SelectedItem() is not { } chosen)
            return;
        var (slot, item) = chosen;
        if (HasQuality(item))
        {
            int index = Array.IndexOf(QualityValues, item.Quality);
            item.Quality = QualityValues[(index + 1) % QualityValues.Length];
            Game1.playSound("smallSelect");
            return;
        }
        if (item is Tool old && Upgradable(item))
        {
            var next = Game1.toolData.First(pair => pair.Value.ConventionalUpgradeFrom == old.QualifiedItemId);
            if (ItemRegistry.Create("(T)" + next.Key, 1, 0, allowNull: true) is not Tool upgraded)
                return;
            // 和铁匠升级一样带走附魔，但不走铁匠铺，所以没有广播
            upgraded.UpgradeFrom(old);
            upgraded.HasBeenInInventory = true;
            Game1.player.Items[slot] = upgraded;
            Runner.Say("升级成 " + upgraded.DisplayName);
            Game1.playSound("parry");
            return;
        }
        Runner.Say("这个没有品质，也不能升级");
    }

    private void DeleteSelected()
    {
        if (SelectedItem() is not { } chosen)
            return;
        var (slot, item) = chosen;
        if (deleteItem != item || Environment.TickCount64 - deleteAt > 1500)
        {
            deleteItem = item;
            deleteAt = Environment.TickCount64;
            Runner.Say($"再按一次删除 {item.DisplayName}（删了找不回来）");
            Game1.playSound("tinyWhip");
            return;
        }
        deleteItem = null;
        Game1.player.Items[slot] = null;
        Runner.Say("删掉了 " + item.DisplayName);
        Game1.playSound("trashcan");
        Select(selected);
    }

    // ---------------- 键盘和手柄 ----------------

    /// <summary>真键盘：只在打字时有用（外加 Esc 关掉手柄开的菜单），其余按键不控制小窗。</summary>
    public void Keyboard(Keys key)
    {
        if (Typing || key == Keys.Escape)
            Key(key);
    }

    /// <summary>手柄按键换算成的键。</summary>
    public void Key(Keys key)
    {
        if (Binding != null)
            return; // 按键由 Host 接走

        if (Typing)
        {
            if (key == Keys.Escape)
                StopTyping();
            else if (key == Keys.Enter)
            {
                CommitTyping();
                Select(selected);
            }
            return;
        }

        switch (key)
        {
            case Keys.Escape:
                Close();
                return;
            case Keys.Q:
                SetPage(page - 1);
                return;
            case Keys.E:
                SetPage(page + 1);
                return;
            case Keys.Up:
                Select(selected - 1);
                return;
            case Keys.Down:
                Select(selected + 1);
                return;
        }

        switch (Current.Kind)
        {
            case PageKind.Items:
                ItemsKey(key);
                break;
            case PageKind.Backpack:
                BackpackKey(key);
                break;
            default:
                RowsKey(key);
                break;
        }
    }

    private void ItemsKey(Keys key)
    {
        switch (key)
        {
            case Keys.Left: ChangeQuantity(-1); break;
            case Keys.Right: ChangeQuantity(1); break;
            case Keys.C: quality = (quality + 1) % QualityNames.Length; break;
            case Keys.V: ChangeCategory(1); break;
            case Keys.G: ToggleFavorite(); break;
            case Keys.Enter: GiveSelected(); break;
        }
    }

    private void TidyNow()
    {
        deleteItem = null;
        Extras.TidyBackpack();
        Game1.playSound("Ship");
        Select(selected);
    }

    private void ToggleAutoTidy()
    {
        if (pages.Find("autotidy") is not { } row)
            return;
        Runner.Trigger(row);
        // 刚打开就先整理一次，马上看得到效果
        if (Runner.On("autotidy"))
            TidyNow();
    }

    private void BackpackKey(Keys key)
    {
        switch (key)
        {
            case Keys.R: TidyNow(); break;
            case Keys.F: ToggleAutoTidy(); break;
            case Keys.Left: ChangeStack(-1); break;
            case Keys.Right: ChangeStack(1); break;
            case Keys.C or Keys.Enter: Improve(); break;
            case Keys.Delete: DeleteSelected(); break;
        }
    }

    private void RowsKey(Keys key)
    {
        if (selected >= Current.Rows.Count)
            return;
        var row = Current.Rows[selected];
        switch (key)
        {
            case Keys.Left:
                Adjust(row, -1);
                break;
            case Keys.Right:
                Adjust(row, 1);
                break;
            case Keys.Enter:
                Activate(row);
                break;
            case Keys.Delete:
                Unbind(row);
                break;
        }
    }

    private void Unbind(Row row)
    {
        if (config.Hotkeys.Remove(row.Id))
        {
            save();
            Runner.Say("解绑了");
        }
        else
            row.Remove?.Invoke();
        Select(selected);
    }

    private static void Adjust(Row row, int direction)
    {
        if (row.Number is { } number)
            number.Change(number.Get() + direction * number.Step);
        else if (row.Choice is { } choice)
        {
            choice.Move(direction);
            row.Changed?.Invoke();
        }
    }

    private void Activate(Row row)
    {
        if (row == pages.MenuKeyRow || row == pages.PadKeyRow)
            StartBinding(row);
        else
            Runner.Trigger(row);
    }

    // ---------------- 鼠标 ----------------

    public void Click(int x, int y)
    {
        if (Binding != null)
            return;
        if (Typing)
        {
            if (editing != null)
                CommitTyping();
            else
                StopTyping();
        }
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            if (hits[i].Area.Contains(x, y))
            {
                hits[i].Click();
                return;
            }
        }
        // 没点到按钮：右下角改大小，标题栏拖动
        var bounds = Bounds;
        if (new Rectangle(bounds.Right - 40, bounds.Bottom - 40, 40, 40).Contains(x, y))
            resizing = true;
        else if (new Rectangle(bounds.X, bounds.Y, bounds.Width, TitleHeight).Contains(x, y))
            dragOffset = new Point(x - bounds.X, y - bounds.Y);
    }

    public void Drag(int x, int y)
    {
        var bounds = Bounds;
        if (dragOffset is { } offset)
        {
            config.WindowX = Math.Max(0, x - offset.X);
            config.WindowY = Math.Max(0, y - offset.Y);
        }
        else if (resizing)
        {
            // 左上角固定住
            config.WindowX = bounds.X;
            config.WindowY = bounds.Y;
            config.WindowWidth = Math.Max(MinWidth, x - bounds.X + 8);
            config.WindowHeight = Math.Max(MinHeight, y - bounds.Y + 8);
        }
    }

    public void Release()
    {
        if (dragOffset == null && !resizing)
            return;
        dragOffset = null;
        resizing = false;
        var bounds = Bounds;
        (config.WindowX, config.WindowY, config.WindowWidth, config.WindowHeight) = (bounds.X, bounds.Y, bounds.Width, bounds.Height);
        save();
        Select(selected);
    }

    public bool Dragging => dragOffset != null || resizing;

    public void RightClick(int x, int y)
    {
        if (Binding != null || Typing)
            return;
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            if (hits[i].Area.Contains(x, y) && hits[i].RightClick is { } action)
            {
                action();
                return;
            }
        }
    }

    public void Scroll(int direction)
    {
        int max = Math.Max(0, Count - VisibleRows);
        scroll = Math.Clamp(scroll - Math.Sign(direction) * 3, 0, max);
        selected = Math.Clamp(selected, scroll, Math.Max(scroll, Math.Min(Count - 1, scroll + VisibleRows - 1)));
    }

    // ---------------- 绘制 ----------------

    private static void Box(SpriteBatch b, Rectangle area, Color color) =>
        IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), area.X, area.Y, area.Width, area.Height, color, 1f, drawShadow: false);

    private static int TextWidth(string text) => (int)Game1.smallFont.MeasureString(text).X;

    /// <summary>超出给定宽度就缩小。</summary>
    private static void Text(SpriteBatch b, string text, int x, int y, Color? color = null, int maxWidth = int.MaxValue)
    {
        int width = TextWidth(text);
        if (width <= maxWidth)
            Utility.drawTextWithShadow(b, text, Game1.smallFont, new Vector2(x, y), color ?? Game1.textColor);
        else
        {
            float scale = Math.Max(0.55f, maxWidth / (float)width);
            b.DrawString(Game1.smallFont, text, new Vector2(x, y + (1f - scale) * 14f), color ?? Game1.textColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 1f);
        }
    }

    private void Button(SpriteBatch b, Rectangle area, string text, Action click, bool lit = false)
    {
        Box(b, area, lit ? Color.Wheat : Color.White);
        Text(b, text, area.X + Math.Max(8, (area.Width - TextWidth(text)) / 2), area.Y + 8, lit ? Color.DarkGreen : null, area.Width - 16);
        hits.Add((area, click, null));
    }

    private void Arrow(SpriteBatch b, int x, int y, bool left, Action click)
    {
        var source = left ? new Rectangle(352, 495, 12, 11) : new Rectangle(365, 495, 12, 11);
        b.Draw(Game1.mouseCursors, new Vector2(x, y), source, Color.White, 0f, Vector2.Zero, 2.5f, SpriteEffects.None, 1f);
        hits.Add((new Rectangle(x - 6, y - 6, 42, 40), click, null));
    }

    /// <summary>◀ 数值 ▶，点数值可以直接打字。返回占用宽度。</summary>
    private int Stepper(SpriteBatch b, int right, int y, string value, NumberParam? number, Action<int> move)
    {
        int valueWidth = Math.Max(64, TextWidth(value) + 14);
        int x = right - 34;
        Arrow(b, x, y + 10, false, () => move(1));
        x -= valueWidth;
        bool active = number != null && editing == number;
        Text(b, value, x + (valueWidth - TextWidth(value)) / 2, y + 10, active ? Color.DarkGreen : Game1.textColor);
        if (number != null)
            hits.Add((new Rectangle(x, y, valueWidth, RowHeight - 4), () => EditNumber(number), null));
        x -= 34;
        Arrow(b, x, y + 10, true, () => move(-1));
        return right - x + 8;
    }

    private string Shown(NumberParam number, Func<double, string> format) =>
        editing == number ? input.Text + "_" : format(number.Get());

    public void Draw(SpriteBatch b)
    {
        hits.Clear();
        var bounds = Bounds;
        if (selected >= Count)
            Select(Count - 1);
        IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), bounds.X, bounds.Y, bounds.Width, bounds.Height, Color.White);

        DrawTitle(b, bounds);
        DrawTabs(b, bounds);
        switch (Current.Kind)
        {
            case PageKind.Items:
                DrawItems(b);
                break;
            case PageKind.Backpack:
                DrawBackpack(b);
                break;
            default:
                DrawRows(b);
                break;
        }
        DrawFooter(b, bounds);
        // 右下角的缩放记号
        for (int i = 0; i < 3; i++)
            b.Draw(Game1.staminaRect, new Rectangle(bounds.Right - 16 - i * 8, bounds.Bottom - 16, 4, 4), Game1.textColor * 0.6f);
    }

    private void DrawTitle(SpriteBatch b, Rectangle bounds)
    {
        Text(b, Current.Title, bounds.X + 26, bounds.Y + 20);
        Button(b, new Rectangle(bounds.Right - 60, bounds.Y + 12, 44, 44), "×", Close);
    }

    private void DrawTabs(SpriteBatch b, Rectangle bounds)
    {
        int step = Math.Min(52, (bounds.Height - TitleHeight - Pad) / pages.All.Count);
        for (int i = 0; i < pages.All.Count; i++)
        {
            int index = i;
            var area = new Rectangle(bounds.X + 14, bounds.Y + TitleHeight + i * step, TabWidth - 24, step - 4);
            Box(b, area, i == page ? Color.White : Color.White * 0.4f);
            Text(b, pages.All[i].Title, area.X + 16, area.Y + (area.Height - 28) / 2, i == page ? Game1.textColor : Game1.textColor * 0.7f, area.Width - 22);
            hits.Add((area, () => SetPage(index), null));
        }
    }

    private void Highlight(SpriteBatch b, Rectangle area) => b.Draw(Game1.staminaRect, area, Color.SandyBrown * 0.45f);

    private Point lastMouse;

    private void DrawRows(SpriteBatch b)
    {
        var body = Body;
        var mouse = new Point(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        bool moved = mouse != lastMouse;
        lastMouse = mouse;
        for (int i = scroll; i < Current.Rows.Count && i < scroll + VisibleRows; i++)
        {
            int index = i;
            var row = Current.Rows[i];
            var area = new Rectangle(body.X, ListTop + (i - scroll) * RowHeight, body.Width, RowHeight - 4);
            bool blocked = Runner.Blocked(row) != null;
            if (i == selected)
                Highlight(b, area);
            hits.Add((area, () => { selected = index; Activate(row); }, () => { selected = index; StartBinding(row); }));

            int x = area.X + 8;
            if (row.IsToggle)
            {
                var box = Runner.On(row.Id) ? OptionsCheckbox.sourceRectChecked : OptionsCheckbox.sourceRectUnchecked;
                b.Draw(Game1.mouseCursors, new Vector2(x, area.Y + 4), box, blocked ? Color.White * 0.4f : Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
            }
            x += 44;
            if (row.Icon != null && ItemRegistry.GetData(row.Icon) is { } icon)
            {
                var source = icon.GetSourceRect();
                b.Draw(icon.GetTexture(), new Vector2(x - 40, area.Y + 4), source, Color.White, 0f, Vector2.Zero,
                    36f / Math.Max(source.Width, source.Height), SpriteEffects.None, 1f);
            }

            // 从右往左排：快捷键、标记、数值
            int right = area.Right - 6;
            if (moved && area.Contains(mouse))
                selected = index;
            if (row.Remove != null)
            {
                right -= 28;
                Text(b, "×", right + 6, area.Y + 8, Color.Firebrick);
                hits.Add((new Rectangle(right, area.Y, 30, area.Height), () =>
                {
                    row.Remove();
                    Select(selected);
                }, null));
                right -= 8;
            }
            if (config.Hotkeys.TryGetValue(row.Id, out var key))
            {
                string name = "[" + key + "]";
                right -= TextWidth(name);
                Text(b, name, right, area.Y + 8, Game1.textColor * 0.7f);
                hits.Add((new Rectangle(right, area.Y, TextWidth(name), area.Height), () => Unbind(row), null));
                right -= 10;
            }
            if (Runner.Multiplayer)
            {
                string mark = blocked ? "仅房主" : row.Shared() ? "按两次" : row.Visible ? "对方可见" : "";
                if (mark.Length > 0)
                {
                    right -= TextWidth(mark);
                    Text(b, mark, right, area.Y + 8, blocked ? Color.Gray : row.Shared() ? Color.Firebrick : Color.DarkSlateBlue);
                    right -= 10;
                }
            }
            if (row.Number is { } number)
                right -= Stepper(b, right, area.Y, Shown(number, number.Format), number, d => { selected = index; Adjust(row, d); });
            else if (row.Choice is { } choice)
                right -= Stepper(b, right, area.Y, choice.Current, null, d => { selected = index; Adjust(row, d); });

            Text(b, row.Label(), x, area.Y + 8, blocked ? Game1.textColor * 0.4f : null, right - x - 4);
        }
        DrawScrollHint(b);
    }

    private void DrawItems(SpriteBatch b)
    {
        var body = Body;
        // 搜索框
        input.X = body.X + 4;
        input.Y = body.Y;
        input.Width = body.Width - 110;
        var field = new Rectangle(input.X, input.Y, input.Width, 48);
        if (searching)
            input.Draw(b);
        else
        {
            Box(b, field, Color.White);
            Text(b, query.Length == 0 ? "搜索：名字、拼音首字母、英文" : query, field.X + 14, field.Y + 10,
                query.Length == 0 ? Game1.textColor * 0.55f : null, field.Width - 28);
        }
        hits.Add((field, Search, null));
        Button(b, new Rectangle(body.Right - 100, body.Y, 96, 48), "清空", () =>
        {
            query = "";
            Filter(keepSelection: false);
        });

        // 分类、数量、品质
        int y = body.Y + 56;
        Arrow(b, body.X + 6, y + 10, true, () => ChangeCategory(-1));
        Text(b, Categories[category].Label, body.X + 40, y + 10, maxWidth: 104);
        Arrow(b, body.X + 148, y + 10, false, () => ChangeCategory(1));
        Button(b, new Rectangle(body.Right - 106, y, 102, 46), QualityNames[quality], () => quality = (quality + 1) % QualityNames.Length);
        Stepper(b, body.Right - 116, y, Shown(quantityParam, v => "×" + v.ToString("0")), quantityParam, ChangeQuantity);

        for (int i = scroll; i < shown.Count && i < scroll + VisibleRows; i++)
        {
            int index = i;
            var item = shown[i];
            var area = new Rectangle(body.X, ListTop + (i - scroll) * RowHeight, body.Width, RowHeight - 4);
            if (i == selected)
                Highlight(b, area);
            var data = ItemRegistry.GetData(item.Id);
            if (data != null)
            {
                var source = data.GetSourceRect();
                float scale = 40f / Math.Max(source.Width, source.Height);
                b.Draw(data.GetTexture(), new Vector2(area.X + 8, area.Y + 2), source, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 1f);
            }
            Text(b, item.Name, area.X + 60, area.Y + 8, maxWidth: area.Width - 110);
            bool favorite = config.Favorites.Contains(item.Id);
            var star = new Rectangle(area.Right - 40, area.Y + 4, 36, 36);
            b.Draw(Game1.mouseCursors, new Vector2(star.X + 6, star.Y + 6), new Rectangle(346, 400, 8, 8),
                favorite ? Color.White : Color.Black * 0.2f, 0f, Vector2.Zero, 3f, SpriteEffects.None, 1f);
            hits.Add((area, () => { selected = index; GiveSelected(); }, () => { selected = index; ToggleFavorite(); }));
            hits.Add((star, () => { selected = index; ToggleFavorite(); }, null));
        }
        if (shown.Count == 0)
        {
            string empty = query.Length > 0 ? "没搜到" : Categories[category].Type == "fav" ? "还没有收藏，点物品右边的星" : "还没有拿过东西";
            Text(b, empty, body.X + 16, ListTop + 8, Game1.textColor * 0.6f, body.Width - 24);
        }
        DrawScrollHint(b);
    }

    private void DrawBackpack(SpriteBatch b)
    {
        var body = Body;
        var slots = BackpackSlots();
        bool auto = Runner.On("autotidy");
        Button(b, new Rectangle(body.Right - 96, body.Y, 92, 44), "整理", TidyNow);
        Button(b, new Rectangle(body.Right - 232, body.Y, 130, 44), auto ? "自动：开" : "自动：关", ToggleAutoTidy, auto);
        if (SelectedItem() is { } chosen)
        {
            var item = chosen.Item;
            Text(b, item.DisplayName, body.X + 8, body.Y + 8, maxWidth: body.Width - 248);
            var number = StackParam(item);
            int y = body.Y + 52;
            // 数量用当前物品临时生成的参数，编辑中时按“正在编辑”显示
            string value = editing != null ? input.Text + "_" : "×" + item.Stack;
            Arrow(b, body.X + 6, y + 10, true, () => ChangeStack(-1));
            Text(b, value, body.X + 44, y + 10, editing != null ? Color.DarkGreen : null);
            hits.Add((new Rectangle(body.X + 40, y, 84, 44), () => EditNumber(number), null));
            Arrow(b, body.X + 130, y + 10, false, () => ChangeStack(1));
            string improve = HasQuality(item) ? "换品质" : Upgradable(item) ? "工具升一级" : "—";
            Button(b, new Rectangle(body.Right - 270, y, 160, 46), improve, Improve);
            Button(b, new Rectangle(body.Right - 100, y, 96, 46), "删除", DeleteSelected);
        }

        for (int i = scroll; i < slots.Count && i < scroll + VisibleRows; i++)
        {
            int index = i;
            var item = Game1.player.Items[slots[i]];
            var area = new Rectangle(body.X, ListTop + (i - scroll) * RowHeight, body.Width, RowHeight - 4);
            if (i == selected)
                Highlight(b, area);
            var data = ItemRegistry.GetData(item.QualifiedItemId);
            if (data != null)
            {
                var source = data.GetSourceRect();
                float scale = 40f / Math.Max(source.Width, source.Height);
                b.Draw(data.GetTexture(), new Vector2(area.X + 8, area.Y + 2), source, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 1f);
            }
            string detail = item is Tool tool && item is not MeleeWeapon && tool.UpgradeLevel >= 0 && tool.UpgradeLevel < ToolLevels.Length
                ? ToolLevels[tool.UpgradeLevel]
                : "×" + item.Stack + (item.Quality > 0 ? " " + QualityNames[Math.Max(0, Array.IndexOf(QualityValues, item.Quality))] : "");
            int right = area.Right - 8 - TextWidth(detail);
            Text(b, detail, right, area.Y + 8, Game1.textColor * 0.75f);
            Text(b, item.DisplayName, area.X + 60, area.Y + 8, maxWidth: right - area.X - 68);
            hits.Add((area, () => { selected = index; deleteItem = null; }, null));
        }
        DrawScrollHint(b);
    }

    private void DrawScrollHint(SpriteBatch b)
    {
        if (Count <= VisibleRows)
            return;
        string text = $"{selected + 1}/{Count}";
        Text(b, text, Body.Right - TextWidth(text), Body.Bottom - 2, Game1.textColor * 0.6f);
    }

    private void DrawFooter(SpriteBatch b, Rectangle bounds)
    {
        int x = bounds.X + TabWidth + 4;
        int y = bounds.Bottom - FooterHeight - 4;
        int room = bounds.Width - TabWidth - Pad - 8;
        Row? row = Current.Kind == PageKind.Rows && selected < Current.Rows.Count ? Current.Rows[selected] : null;

        string first;
        Color color = Game1.textColor;
        if (Binding != null)
        {
            first = "按下要绑定的键（点一下鼠标取消）";
            color = Color.DarkGreen;
        }
        else if (row != null && Runner.Waiting(row))
        {
            first = "对方看得到，再按一次确认";
            color = Color.Firebrick;
        }
        else if (Runner.Message.Length > 0)
            first = Runner.Message;
        else
        {
            first = Current.Kind switch
            {
                PageKind.Items => "点物品拿到背包",
                PageKind.Backpack => "点一件东西，再改数量、品质或删除",
                _ => row?.Hint ?? ""
            };
        }

        var lines = Game1.parseText(first, Game1.smallFont, room).Split('\n').Take(2);
        Text(b, string.Join("\n", lines), x, y, color);

        var (line1, line2) = Current.Kind switch
        {
            PageKind.Items => ("右键或点星收藏，点数字改数量", "滚轮翻列表"),
            PageKind.Backpack => ("点一件东西，再用上面的按钮", "滚轮翻列表"),
            _ => ("左键执行，右键绑快捷键，点[键]解绑", "滚轮翻列表")
        };
        line2 += $"　{config.MenuKey} 关闭　键盘照常玩";
        if (UsingPad)
            (line1, line2) = ("手柄：十字键选/调 A确认 B关 LB/RB换页", Current.Kind == PageKind.Backpack ? "X删除 Y升级 RT整理 LT自动整理" : "X分类 Y品质 RT收藏");
        Text(b, line1, x, y + 66, Game1.textColor * 0.6f, room - 26);
        Text(b, line2, x, y + 90, Game1.textColor * 0.6f, room - 26);
    }
}
