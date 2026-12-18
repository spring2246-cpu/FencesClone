using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;

namespace FencesClone.Core;

/// <summary>
/// 局域网搜索服务：在本机开一个轻量 HTTP 服务，局域网内的设备用浏览器访问
/// http://本机IP:端口/ 即可搜索本机已建立的索引（对应 Everything 的 HTTP 服务器功能）。
/// 使用 TcpListener 实现，无需管理员权限。
/// </summary>
public sealed class LanSearchServer : IDisposable
{
    private readonly FileIndex _index;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    public int Port { get; private set; }
    public bool IsRunning { get; private set; }

    public LanSearchServer(FileIndex index) => _index = index;

    /// <summary>列出本机局域网 IPv4 地址。</summary>
    public static IEnumerable<string> LocalIPv4()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString())
                .Distinct()
                .ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    public void Start(int port)
    {
        Stop();
        try
        {
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
            Port = port;
            IsRunning = true;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => AcceptLoop(token), token);
            Diag.Write($"局域网搜索服务已启动，端口 {port}");
        }
        catch (Exception ex)
        {
            Diag.Write("局域网搜索启动失败: " + ex.Message);
            IsRunning = false;
        }
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
            _listener?.Stop();
        }
        catch { }
        _listener = null;
        _cts = null;
        IsRunning = false;
    }

    private async Task AcceptLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener is not null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(token);
                _ = Task.Run(() => HandleClient(client), token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) break;
                Diag.Write("局域网搜索 accept 异常: " + ex.Message);
            }
        }
    }

    private async Task HandleClient(TcpClient client)
    {
        try
        {
            using var _ = client;
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);

            string? requestLine = await reader.ReadLineAsync();
            if (string.IsNullOrWhiteSpace(requestLine)) return;
            // 请求行: GET /api/search?q=xxx HTTP/1.1
            var parts = requestLine.Split(' ');
            if (parts.Length < 2) return;
            string path = parts[1];

            // 读掉请求头
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }

            string pathOnly = path;
            string query = "";
            int qIndex = path.IndexOf('?');
            if (qIndex >= 0)
            {
                pathOnly = path[..qIndex];
                query = path[(qIndex + 1)..];
            }

            if (pathOnly == "/" || pathOnly == "/index.html")
            {
                await WriteResponse(stream, "text/html; charset=utf-8", BuildHtmlPage());
            }
            else if (pathOnly == "/api/search")
            {
                var qs = ParseQuery(query);
                qs.TryGetValue("q", out var q);
                int max = 200;
                if (qs.TryGetValue("max", out var maxStr) && int.TryParse(maxStr, out var m))
                    max = Math.Clamp(m, 1, 1000);

                var results = _index.Search(q ?? "", max);
                var rows = results.Select(e => new
                {
                    name = e.Name,
                    path = e.Path,
                    dir = e.IsDirectory,
                    size = e.Size,
                    ext = e.Extension,
                    modified = e.Modified.ToString("yyyy-MM-dd HH:mm"),
                });
                var json = JsonSerializer.Serialize(new { ready = _index.IsReady, count = _index.Count, results = rows });
                await WriteResponse(stream, "application/json; charset=utf-8", json);
            }
            else if (pathOnly == "/api/status")
            {
                var json = JsonSerializer.Serialize(new { ready = _index.IsReady, count = _index.Count, port = Port });
                await WriteResponse(stream, "application/json; charset=utf-8", json);
            }
            else
            {
                await WriteResponse(stream, "text/plain; charset=utf-8", "Not Found", "404 Not Found");
            }
        }
        catch { /* 客户端异常忽略 */ }
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = kv.IndexOf('=');
            if (idx < 0) continue;
            string k = Uri.UnescapeDataString(kv[..idx]);
            string v = Uri.UnescapeDataString(kv[(idx + 1)..]);
            dict[k] = v;
        }
        return dict;
    }

    private static async Task WriteResponse(Stream stream, string contentType, string body, string status = "200 OK")
    {
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        string header =
            $"HTTP/1.1 {status}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n" +
            "\r\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes);
        await stream.WriteAsync(bodyBytes);
        await stream.FlushAsync();
    }

    private static string BuildHtmlPage()
    {
        return """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>FencesClone 局域网搜索</title>
<style>
  body { margin:0; font-family: 'Segoe UI','Microsoft YaHei',sans-serif; background:#1e1f24; color:#e8e9ee; }
  header { padding:16px 20px 8px; font-size:18px; font-weight:600; }
  .search { display:flex; gap:8px; padding:0 20px 12px; }
  input { flex:1; padding:10px 12px; border-radius:8px; border:1px solid #3a3c44;
          background:#2a2c33; color:#e8e9ee; font-size:15px; outline:none; }
  input:focus { border-color:#4a8fe2; }
  button { padding:10px 18px; border-radius:8px; border:none; background:#3b7dd8; color:#fff; font-size:15px; cursor:pointer; }
  button:hover { background:#4a8fe2; }
  .status { padding:0 20px 10px; color:#8f96a6; font-size:12px; }
  .list { padding:0 20px 40px; }
  .row { padding:10px 12px; border-radius:8px; margin-bottom:6px; background:#262830; }
  .row:hover { background:#2e313b; }
  .name { font-weight:600; font-size:14px; }
  .path { color:#9aa1b2; font-size:12px; word-break:break-all; margin-top:3px; }
  .meta { color:#7d8494; font-size:11px; margin-top:3px; }
  .empty { padding:20px; color:#7d8494; }
</style>
</head>
<body>
<header>FencesClone 局域网搜索</header>
<div class="search">
  <input id="q" placeholder="输入文件名，如 *.pdf / ext:docx / 工程" autofocus />
  <button id="go">搜索</button>
</div>
<div class="status" id="status">加载中…</div>
<div class="list" id="list"></div>
<script>
  const input = document.getElementById('q');
  const list = document.getElementById('list');
  const statusEl = document.getElementById('status');
  let timer = null;

  async function refreshStatus() {
    try {
      const r = await fetch('/api/status');
      const s = await r.json();
      statusEl.textContent = s.ready
        ? `已索引 ${s.count.toLocaleString()} 个文件/文件夹`
        : '本机仍在建立索引，请稍候…';
    } catch { statusEl.textContent = '无法连接本机搜索服务'; }
  }

  function esc(s) {
    return s.replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
  }

  function fmtSize(n) {
    if (n <= 0) return '';
    if (n < 1024) return n + ' B';
    if (n < 1048576) return (n/1024).toFixed(1) + ' KB';
    if (n < 1073741824) return (n/1048576).toFixed(1) + ' MB';
    return (n/1073741824).toFixed(2) + ' GB';
  }

  async function doSearch() {
    const q = input.value.trim();
    if (!q) { list.innerHTML = ''; return; }
    try {
      const r = await fetch('/api/search?q=' + encodeURIComponent(q));
      const data = await r.json();
      if (!data.results.length) { list.innerHTML = '<div class="empty">没有找到匹配结果</div>'; return; }
      list.innerHTML = data.results.map(e => `
        <div class="row">
          <div class="name">${esc(e.name)}</div>
          <div class="path">${esc(e.path)}</div>
          <div class="meta">${e.dir ? '文件夹' : fmtSize(e.size)} ${e.modified ? ' · ' + e.modified : ''}</div>
        </div>`).join('');
    } catch { list.innerHTML = '<div class="empty">搜索失败</div>'; }
  }

  input.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(doSearch, 150); });
  document.getElementById('go').addEventListener('click', doSearch);
  input.addEventListener('keydown', e => { if (e.key === 'Enter') doSearch(); });
  refreshStatus();
  setInterval(refreshStatus, 5000);
</script>
</body>
</html>
""";
    }

    public void Dispose() => Stop();
}
