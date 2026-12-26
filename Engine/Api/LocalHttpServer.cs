using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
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
        var error = ApiError.From(ex);
        if (error.Status == 500) Log.Exception($"API {Method} {Path}", ex);
        else Log.Warn($"API {Method} {Path}: {error.Message}");
        Completion.TrySetResult(ToResponse(error));
    }

    internal ApiResponse ToResponse(ApiError error) => new(error.Status, error.ToPayload(CommandCatalog.Find(Method, Path, Body)));
}

public sealed class LocalHttpServer : IEngineLayer, IDisposable
{
    const long MaxBody = 4 * 1024 * 1024;
    static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly HttpListener _http = new();
    readonly int _port;
    readonly Func<Engine, ApiRouter> _routerFactory;
    ApiRouter? _router;
    MainThreadDispatcher? _dispatcher;
    bool _running;

    public LocalHttpServer(int port, Func<Engine, ApiRouter> routerFactory)
    {
        _port = port;
        _routerFactory = routerFactory;
    }

    public int Port => _port;
    public bool Running => _running;

    public void OnAttach(Engine engine)
    {
        _router = _routerFactory(engine);
        _dispatcher = engine.Dispatcher;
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
            var error = ApiError.From(ex);
            response = new ApiResponse(error.Status, error.ToPayload(null));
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
        string path = "/" + (req.Url?.AbsolutePath ?? "/").Trim('/').ToLowerInvariant();
        ApiResponse Error(int status, string message)
        {
            var error = ApiError.From(new ApiException(status, message));
            return new ApiResponse(status, error.ToPayload(CommandCatalog.Find(req.HttpMethod, path, default)));
        }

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
            Path = path,
            Query = req.QueryString,
            Body = body
        };
        if (_router is not { } router || _dispatcher is not { } dispatcher || !_running) return Error(503, "Motor cerrandose");

        var clock = Stopwatch.StartNew();
        try
        {
            int timeout = TimeoutFor(request, dispatcher.DefaultTimeoutMs);
            await dispatcher.InvokeAsync(() =>
            {
                try { router.Handle(request); }
                catch (Exception ex) { request.Fail(ex); }
            }, timeout);
            var left = TimeSpan.FromMilliseconds(Math.Max(1, timeout - clock.ElapsedMilliseconds));
            try
            {
                var response = await request.Completion.Task.WaitAsync(left);
                if (request.Method == "POST" && response.Status < 400)
                    Log.Write(LogLevel.Mcp, $"{request.Path} {request.Body.Str("action")} ({clock.ElapsedMilliseconds} ms)");
                return response;
            }

            catch (TimeoutException) { throw new DispatchTimeoutException(timeout, true); }
        }
        catch (Exception ex)
        {
            var error = ApiError.From(ex);
            Log.Warn($"API {request.Method} {request.Path}: {error.Message}");
            return request.ToResponse(error);
        }
    }

    static int TimeoutFor(ApiRequest r, int fallback)
    {
        int value = fallback;
        if (r.Q("timeoutMs") is { Length: > 0 } text)
        {
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) throw JsonUtil.Bad("timeoutMs", "entero entre 50 y 120000");
        }
        else value = r.Body.Int("timeoutMs", fallback);
        if (value is < 50 or > 120000) throw JsonUtil.Bad("timeoutMs", "entero entre 50 y 120000");
        return value;
    }

    public void OnFrameBegin(float dt) => _router?.ArmCaptures();

    public void OnPostDraw() => _router?.FlushCaptures();

    public void OnShutdown() => Dispose();

    public void Dispose()
    {
        if (!_running) return;
        _running = false;
        try { _http.Stop(); _http.Close(); } catch { }
        _dispatcher?.CancelAll(new ApiException(503, "Motor cerrandose"));
        _router?.FailCaptures();
    }
}
