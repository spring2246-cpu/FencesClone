using System.Collections.Concurrent;
using System.Threading;

namespace FencesClone.Core;

/// <summary>索引中的一条文件/文件夹记录（只保留搜索所需的最小字段，节省内存）。</summary>
public sealed class IndexEntry
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public bool IsDirectory { get; init; }
    public string Extension { get; init; } = "";
    public long Size { get; init; }
    public DateTime Modified { get; init; }
}

/// <summary>
/// Everything 风格的内存文件索引：后台一次性枚举所有固定盘符，全部常驻内存；
/// 搜索时对内存做匹配，达到键入即出的效果。
/// </summary>
public sealed class FileIndex
{
    private IndexEntry[] _entries = Array.Empty<IndexEntry>();
    private readonly object _sync = new();
    private const int MaxEntries = 150000;   // 索引上限，避免超大磁盘拖慢
    private const int MaxDepth = 8;          // 递归深度上限
    private int _collected;

    public int Count => _entries.Length;
    public bool IsReady { get; private set; }
    public event Action? BuildCompleted;

    private sealed class BuildContext
    {
        public readonly ConcurrentBag<IndexEntry> Sink = new();
        public readonly HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase);
        public readonly System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();
        public int BudgetMs = 8000;
        public int Collected;
        public bool Full => Volatile.Read(ref Collected) >= MaxEntries;
        public bool TimeUp => Watch.ElapsedMilliseconds >= BudgetMs;
        public bool Stop => Full || TimeUp;
    }

    /// <summary>
    /// 在后台线程构建索引。采用“时间预算 + 广度优先 + 常用目录优先”：
    /// 先索引桌面/文档/下载（秒级），再在 8 秒预算内尽量向外扩展，超时即用已有结果。
    /// </summary>
    public void BuildAsync()
    {
        IsReady = false;
        Volatile.Write(ref _collected, 0);
        Task.Run(() =>
        {
            Diag.Write("文件索引开始构建...");
            var ctx = new BuildContext();

            // ① 常用目录优先（用户实际最常搜的位置）
            var roots = new List<string>();
            void AddRoot(Environment.SpecialFolder kind)
            {
                try
                {
                    var p = Environment.GetFolderPath(kind);
                    if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) roots.Add(p);
                }
                catch { }
            }
            AddRoot(Environment.SpecialFolder.DesktopDirectory);
            AddRoot(Environment.SpecialFolder.MyDocuments);
            try
            {
                var dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Directory.Exists(dl)) roots.Add(dl);
            }
            catch { }
            AddRoot(Environment.SpecialFolder.UserProfile);
            AddRoot(Environment.SpecialFolder.CommonDocuments);

            // ② 各固定盘（浅层扩展）
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
                roots.Add(d.RootDirectory.FullName);

            var skipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "$RECYCLE.BIN", "System Volume Information", "Windows",
                "ProgramData", "AppData", "node_modules", ".git",
                "Program Files", "Program Files (x86)", "Users",
            };

            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (ctx.Stop) break;
                WalkBfs(root, skipDirs, ctx);
            }

            var snapshot = ctx.Sink.ToArray();
            lock (_sync) { _entries = snapshot; IsReady = true; }
            ctx.Watch.Stop();
            Diag.Write($"文件索引构建完成: {snapshot.Length} 项, 耗时 {ctx.Watch.ElapsedMilliseconds}ms" +
                       (ctx.TimeUp ? " (达到时间预算)" : ""));
            BuildCompleted?.Invoke();
        });
    }

    /// <summary>广度优先遍历，避免深层递归，且在时间/数量预算用尽时可及时停止。</summary>
    private static void WalkBfs(string root, HashSet<string> skip, BuildContext ctx)
    {
        var queue = new Queue<(string dir, int depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0 && !ctx.Stop)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if (ctx.Stop) return;
                    var name = Path.GetFileName(sub);
                    if (skip.Contains(name)) continue;
                    if (!ctx.Seen.Add(sub)) continue;
                    ctx.Sink.Add(new IndexEntry { Name = name, Path = sub, IsDirectory = true });
                    Interlocked.Increment(ref ctx.Collected);
                    if (depth + 1 <= MaxDepth) queue.Enqueue((sub, depth + 1));
                }
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    if (ctx.Stop) return;
                    if (!ctx.Seen.Add(file)) continue;
                    try
                    {
                        var info = new FileInfo(file);
                        ctx.Sink.Add(new IndexEntry
                        {
                            Name = info.Name, Path = file, IsDirectory = false,
                            Extension = info.Extension, Size = info.Length, Modified = info.LastWriteTime,
                        });
                        Interlocked.Increment(ref ctx.Collected);
                    }
                    catch { }
                }
            }
            catch { /* 无权限/不可访问目录跳过 */ }
        }
    }

    /// <summary>
    /// 搜索。支持 Everything 常用语法子集：
    /// 空格 = AND，| = OR，! = 排除，* ? 通配符，
    /// ext:xxx、path:xxx、size:&gt;10mb、file:、folder:。
    /// </summary>
    public List<IndexEntry> Search(string query, int maxResults = 500)
    {
        if (string.IsNullOrWhiteSpace(query)) return new List<IndexEntry>();
        IndexEntry[] snapshot;
        lock (_sync) snapshot = _entries;

        var tokens = Tokenize(query);
        if (tokens.Count == 0) return new List<IndexEntry>();

        var results = new List<IndexEntry>();
        foreach (var e in snapshot)
        {
            if (MatchesAll(e, tokens))
            {
                results.Add(e);
                if (results.Count >= maxResults) break;
            }
        }
        return results;
    }

    private static List<Token> Tokenize(string query)
    {
        var tokens = new List<Token>();
        // 支持引号包裹的短语
        var parts = System.Text.RegularExpressions.Regex.Matches(query, @"\""[^\""]+\""|\S+")
            .Select(m => m.Value.Trim('"')).ToList();

        bool orNext = false;
        foreach (var part in parts)
        {
            if (part == "|" || part.ToLower() == "or") { orNext = true; continue; }
            bool negate = false;
            string text = part;
            if (text.StartsWith("!")) { negate = true; text = text[1..]; }
            if (text.Length == 0) continue;
            tokens.Add(new Token { Text = text, Negate = negate, Or = orNext });
            orNext = false;
        }
        return tokens;
    }

    private sealed class Token
    {
        public string Text { get; init; } = "";
        public bool Negate { get; init; }
        public bool Or { get; init; }
    }

    private static bool MatchesAll(IndexEntry e, List<Token> tokens)
    {
        // 语义：AND 组之间全为真；带 Or 的 token 与前一个组成 OR。
        bool groupResult = true;
        bool hasPositive = false;

        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            bool m = MatchesOne(e, t.Text);
            if (t.Negate) m = !m;

            if (t.Or && i > 0)
                groupResult = groupResult || m;
            else
            {
                if (hasPositive) groupResult = groupResult && m;
                else groupResult = m;
            }
            hasPositive = true;
        }
        return groupResult;
    }

    private static bool MatchesOne(IndexEntry e, string token)
    {
        string low = token.ToLowerInvariant();

        if (low.StartsWith("ext:"))
        {
            var ext = low[4..].TrimStart('.');
            return e.Extension.TrimStart('.').Equals(ext, StringComparison.OrdinalIgnoreCase);
        }
        if (low.StartsWith("path:"))
            return e.Path.IndexOf(low[5..], StringComparison.OrdinalIgnoreCase) >= 0;
        if (low == "file:") return !e.IsDirectory;
        if (low == "folder:") return e.IsDirectory;
        if (low.StartsWith("size:"))
            return MatchSize(e, low[5..]);

        // 通配符
        if (low.Contains('*') || low.Contains('?'))
            return WildcardMatch(e.Name.ToLowerInvariant(), low);

        // 普通子串匹配（名称优先，路径兜底，接近 Everything 体验）
        return e.Name.IndexOf(low, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool MatchSize(IndexEntry e, string spec)
    {
        if (e.IsDirectory) return false;
        spec = spec.Trim();
        bool gt = spec.StartsWith(">");
        bool lt = spec.StartsWith("<");
        if (gt || lt) spec = spec[1..];
        double mb = 0;
        if (spec.EndsWith("mb", StringComparison.OrdinalIgnoreCase))
            double.TryParse(spec[..^2], out mb);
        else if (spec.EndsWith("kb", StringComparison.OrdinalIgnoreCase))
        {
            double.TryParse(spec[..^2], out var kb); mb = kb / 1024.0;
        }
        else if (spec.EndsWith("gb", StringComparison.OrdinalIgnoreCase))
        {
            double.TryParse(spec[..^2], out var gb); mb = gb * 1024;
        }
        else double.TryParse(spec, out mb);

        double actual = e.Size / 1024.0 / 1024.0;
        if (gt) return actual > mb;
        if (lt) return actual < mb;
        return Math.Abs(actual - mb) < 0.1;
    }

    private static bool WildcardMatch(string text, string pattern)
    {
        int ti = 0, pi = 0, star = -1, match = 0;
        while (ti < text.Length)
        {
            if (pi < pattern.Length && (pattern[pi] == '?' || pattern[pi] == text[ti]))
            { ti++; pi++; }
            else if (pi < pattern.Length && pattern[pi] == '*')
            { star = pi++; match = ti; }
            else if (star >= 0)
            { pi = star + 1; ti = ++match; }
            else return false;
        }
        while (pi < pattern.Length && pattern[pi] == '*') pi++;
        return pi == pattern.Length;
    }
}
