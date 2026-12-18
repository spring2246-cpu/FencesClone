using FencesClone.Config;

namespace FencesClone.Core;

/// <summary>按规则把桌面项自动归入围栏。</summary>
public static class RuleEngine
{
    /// <summary>返回该条目命中的规则 Id 集合（按规则定义顺序）。</summary>
    public static List<string> Match(DesktopItem item, IEnumerable<ClassifyRule> rules)
    {
        var hits = new List<string>();
        foreach (var rule in rules.Where(r => r.Enabled))
        {
            foreach (var token in rule.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (IsMatch(item, rule.Field, token))
                {
                    hits.Add(rule.Id);
                    break;
                }
            }
        }
        return hits;
    }

    private static bool IsMatch(DesktopItem item, string field, string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;

        field = field.ToLowerInvariant();
        switch (field)
        {
            case "directory":
                return item.IsDirectory;
            case "file":
                return !item.IsDirectory;
            case "extension":
                return string.Equals(item.Extension, token, StringComparison.OrdinalIgnoreCase);
            case "name":
                return string.Equals(item.Name, token, StringComparison.OrdinalIgnoreCase);
            case "contains":
                return item.Name.Contains(token, StringComparison.OrdinalIgnoreCase);
            case "prefix":
                return item.Name.StartsWith(token, StringComparison.OrdinalIgnoreCase);
            case "suffix":
                return item.Name.EndsWith(token, StringComparison.OrdinalIgnoreCase);
            case "created":
                return MatchDate(item.Created, token);
            default:
                return false;
        }
    }

    /// <summary>时间规则：&gt;2024-01-01（之后）、&lt;2024-01-01（之前）、2024（年份）、today（今天）。</summary>
    private static bool MatchDate(DateTime created, string token)
    {
        if (created == DateTime.MinValue) return false;
        token = token.Trim();
        try
        {
            if (token.StartsWith(">") && DateTime.TryParse(token[1..], out var after))
                return created.Date > after.Date;
            if (token.StartsWith("<") && DateTime.TryParse(token[1..], out var before))
                return created.Date < before.Date;
            if (token.Equals("today", StringComparison.OrdinalIgnoreCase))
                return created.Date == DateTime.Today;
            if (token.Length == 4 && int.TryParse(token, out int year))
                return created.Year == year;
            if (DateTime.TryParse(token, out var exact))
                return created.Date == exact.Date;
        }
        catch { }
        return false;
    }
}
