using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OneScript.Core;

namespace OneScript.Api;

public sealed class ApiException : Exception
{
    public ApiException(int status, string message) : base(message) => Status = status;
    public int Status { get; }
}

public readonly record struct ApiResponse(int Status, object Payload);

public sealed class ApiRequest
{
    public required string Method { get; init; }
    public required string Path { get; init; }
    public required NameValueCollection Query { get; init; }
    public JsonElement Body { get; init; }

    internal TaskCompletionSource<ApiResponse> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string? Q(string key) => Query[key];

    public bool QFlag(string key) => Query[key] is { } v && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));

    public void Ok(object? data) => Completion.TrySetResult(new ApiResponse(200, new { ok = true, data }));

    public void Fail(Exception ex)
    {
        var (status, message) = Map(ex);
        if (status >= 500 && status != 501) Log.Exception($"API {Method} {Path}", ex);
        else Log.Warn($"API {Method} {Path}: {message}");
        Completion.TrySetResult(new ApiResponse(status, new { ok = false, status, error = message }));
    }

    static (int, string) Map(Exception ex) => ex switch
    {
        ApiException a => (a.Status, a.Message),
        NotImplementedException => (501, ex.Message),
        KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException => (404, ex.Message),
        UnauthorizedAccessException => (403, ex.Message),
        JsonException => (400, "JSON invalido: " + ex.Message),
        ArgumentException or FormatException or InvalidOperationException or InvalidDataException or InvalidCastException => (400, ex.Message),
        _ => (500, $"{ex.GetType().Name}: {ex.Message}")
    };
}

public sealed class LocalHttpServer : IEngineLayer, IDisposable
{
    const long MaxBody = 4 * 1024 * 1024;
    static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly ConcurrentQueue<ApiRequest> _queue = new();
    readonly HttpListener _http = new();
    readonly int _port;
    readonly Func<Engine, ApiRouter> _routerFactory;
    ApiRouter? _router;
    bool _running;

    public LocalHttpServer(int port, Func<Engine, ApiRouter> routerFactory)
    {
        _port = port;
        _routerFactory = routerFactory;
    }

    public int Port => _port;
    public bool Running => _running;
    public double BudgetMs = 4;

    public void OnAttach(Engine engine)
    {
        _router = _routerFactory(engine);
        Start();
    }

    void Start()
    {
        try
        {
            _http.Prefixes.Add($"http://localhost:{_port}/");
            _http.Start();
            _running = true;
        }
        catch (HttpListenerException ex)
        {
            Log.Error($"No se pudo abrir el servidor en el puerto {_port}: {ex.Message}");
            return;
        }
        try { _http.Prefixes.Add($"http://127.0.0.1:{_port}/"); }
        catch (HttpListenerException) { }
        Log.Info($"API local en http://localhost:{_port}");
        _ = Task.Run(AcceptLoop);
    }

    async Task AcceptLoop()
    {
        while (_http.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _http.GetContextAsync(); }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    async Task Handle(HttpListenerContext ctx)
    {
        ApiResponse response;
        try
        {
            response = await Process(ctx.Request);
        }
        catch (Exception ex)
        {
            response = new ApiResponse(500, new { ok = false, status = 500, error = ex.Message });
        }

        try
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(response.Payload, JsonOptions);
            ctx.Response.StatusCode = response.Status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }
        catch (Exception ex)
        {
            Log.Warn("API: cliente desconectado (" + ex.Message + ")");
            try { ctx.Response.Abort(); } catch { }
        }
    }

    async Task<ApiResponse> Process(HttpListenerRequest req)
    {
        static ApiResponse Error(int status, string message) => new(status, new { ok = false, status, error = message });

        if (req.Headers["Origin"] != null) return Error(403, "Peticiones desde navegador no permitidas");
        if (req.ContentLength64 > MaxBody) return Error(413, "Cuerpo demasiado grande");

        JsonElement body = default;
        if (req.HttpMethod == "POST")
        {
            string text;
            using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
                text = await reader.ReadToEndAsync();
            if (text.Length > MaxBody) return Error(413, "Cuerpo demasiado grande");
            if (string.IsNullOrWhiteSpace(text)) text = "{}";
            try
            {
                using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                body = doc.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                return Error(400, "JSON invalido: " + ex.Message);
            }
        }
        else if (req.HttpMethod != "GET")
        {
            return Error(405, "Metodo no permitido");
        }

        var request = new ApiRequest
        {
            Method = req.HttpMethod,
            Path = "/" + (req.Url?.AbsolutePath ?? "/").Trim('/').ToLowerInvariant(),
            Query = req.QueryString,
            Body = body
        };
        _queue.Enqueue(request);
        try
        {
            return await request.Completion.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (TimeoutException)
        {
            return Error(504, "El motor no respondio a tiempo");
        }
    }

    public void OnFrameBegin(float dt)
    {
        if (_router == null) return;
        var sw = Stopwatch.StartNew();
        while (_queue.TryDequeue(out var req))
        {
            try { _router.Handle(req); }
            catch (Exception ex) { req.Fail(ex); }
            if (sw.Elapsed.TotalMilliseconds > BudgetMs) break;
        }
    }

    public void OnPostDraw() => _router?.FlushCaptures();

    public void OnShutdown() => Dispose();

    public void Dispose()
    {
        if (!_running) return;
        _running = false;
        try { _http.Stop(); _http.Close(); } catch { }
        while (_queue.TryDequeue(out var req)) req.Fail(new ApiException(503, "Motor cerrandose"));
        _router?.FailCaptures();
    }
}
