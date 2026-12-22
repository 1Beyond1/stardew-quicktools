using System.Globalization;
using System.Text;

namespace QuickTools;

/// <summary>物品的模糊搜索。只依赖 .NET 本身，可以脱离游戏单独测试。</summary>
internal static class ItemSearch
{
    // 按拼音排序时，每个声母段的第一个字
    private const string Boundaries = "阿八嚓哒妸发旮哈讥咔垃妈拏噢妑七呥仨他屲夕丫帀";
    private const string Letters = "abcdefghjklmnopqrstwxyz";

    private static readonly CompareInfo Pinyin = CultureInfo.GetCultureInfo("zh-CN").CompareInfo;
    private static readonly Dictionary<char, char> Cache = new();

    private static bool IsHan(char c) => c >= 0x3400 && c <= 0x9FFF;

    /// <summary>拼音首字母串，例如“防风草种子”得到 ffczz。非汉字原样保留。</summary>
    public static string Initials(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (!IsHan(c))
            {
                if (char.IsLetterOrDigit(c))
                    result.Append(char.ToLowerInvariant(c));
                continue;
            }
            if (!Cache.TryGetValue(c, out char letter))
            {
                string one = c.ToString();
                int index = Boundaries.Length - 1;
                while (index > 0 && Pinyin.Compare(one, Boundaries[index].ToString()) < 0)
                    index--;
                Cache[c] = letter = Letters[index];
            }
            result.Append(letter);
        }
        return result.ToString();
    }

    /// <summary>字按顺序出现即可（中间可以隔字）。返回跳过的字数，不匹配返回 -1。</summary>
    private static int Gaps(string text, string term)
    {
        int found = 0, first = -1, last = -1;
        for (int i = 0; i < text.Length && found < term.Length; i++)
        {
            if (text[i] != term[found])
                continue;
            if (first < 0)
                first = i;
            last = i;
            found++;
        }
        return found == term.Length ? last - first + 1 - term.Length : -1;
    }

    private static int ScoreTerm(string term, string name, string english, string id, string initials)
    {
        if (name == term) return 1000;
        if (name.StartsWith(term, StringComparison.Ordinal)) return 900;
        if (name.Contains(term, StringComparison.Ordinal)) return 800;
        if (initials == term) return 750;
        if (initials.StartsWith(term, StringComparison.Ordinal)) return 700;
        if (english.StartsWith(term, StringComparison.Ordinal)) return 650;
        if (english.Contains(term, StringComparison.Ordinal)) return 600;
        if (id == term) return 580;
        if (term.Length < 2) return 0;
        if (initials.Contains(term, StringComparison.Ordinal)) return 500;

        int gaps = Gaps(name, term);
        if (gaps >= 0) return 400 - Math.Min(gaps, 90);
        if (term.Length >= 3)
        {
            gaps = Gaps(english.Replace(" ", ""), term);
            // 英文太长时字母凑巧按顺序出现很常见，隔得远的不算
            if (gaps >= 0 && gaps <= term.Length) return 300 - gaps;
        }
        // 中文词序打反了，例如“种子草莓”
        if (term.All(IsHan) && term.All(c => name.Contains(c)))
            return 200;
        return 0;
    }

    /// <summary>空格分开的每个词都要匹配。返回 0 表示不匹配，越大越靠前。</summary>
    public static int Score(string query, string name, string english, string id, string initials)
    {
        int total = 0;
        foreach (string term in query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int score = ScoreTerm(term, name, english, id, initials);
            if (score == 0)
                return 0;
            total += score;
        }
        return total;
    }
}
