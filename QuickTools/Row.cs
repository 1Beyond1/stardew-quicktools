namespace QuickTools;

/// <summary>可以左右调、也可以直接输入的数值。</summary>
internal sealed class NumberParam
{
    public Func<double> Get = () => 0;
    public Action<double> Set = _ => { };
    public double Min, Max, Step = 1;
    public Func<double, string> Format = v => v.ToString("0");
    /// <summary>把输入的文字换算成数值（时间那种 1430 的写法用得到）。</summary>
    public Func<double, double> FromTyped = v => v;

    public void Change(double value) => Set(Math.Round(Math.Clamp(value, Min, Max), 2));
}

/// <summary>在几个选项里左右切换。</summary>
internal sealed class ChoiceParam
{
    public Func<IReadOnlyList<string>> Options = () => Array.Empty<string>();
    public int Index;

    public string Current
    {
        get
        {
            var options = Options();
            if (options.Count == 0)
                return "-";
            Index = Math.Clamp(Index, 0, options.Count - 1);
            return options[Index];
        }
    }

    public void Move(int direction)
    {
        int count = Options().Count;
        if (count > 0)
            Index = ((Index + direction) % count + count) % count;
    }
}

internal sealed class Row
{
    public string Id = "";
    public Func<string> Label = () => "";
    public string Hint = "";
    public bool IsToggle;
    /// <summary>改的是两人共享的东西：联机时要连按两次。</summary>
    public Func<bool> Shared = () => false;
    /// <summary>只改自己，但对方能从游戏画面里看出来。仅做标记。</summary>
    public bool Visible;
    public bool HostOnly;
    public Action Run = () => { };
    public NumberParam? Number;
    public ChoiceParam? Choice;
    /// <summary>只显示信息，按了没反应。</summary>
    public bool Info;
    /// <summary>行首画的物品图标。</summary>
    public string? Icon;
    /// <summary>左右调过选项之后。</summary>
    public Action? Changed;
    /// <summary>点 × 删除这一行（传送记录点）。</summary>
    public Action? Remove;
}
