using System.Text.Json;
using System.Text.Json.Serialization;
using OneScript.Core;

namespace OneScript.Api;

public static class ErrorCodes
{
    public const string InvalidSchema = "INVALID_SCHEMA";
    public const string RoslynCompileError = "ROSLYN_COMPILE_ERROR";
    public const string EntityNotFound = "ENTITY_NOT_FOUND";
    public const string AssetNotFound = "ASSET_NOT_FOUND";
    public const string DispatchTimeout = "DISPATCH_TIMEOUT";
    public const string UnknownRoute = "UNKNOWN_ROUTE";
    public const string MethodNotAllowed = "METHOD_NOT_ALLOWED";
    public const string InvalidState = "INVALID_STATE";
    public const string NotAvailable = "NOT_AVAILABLE";
    public const string Forbidden = "FORBIDDEN";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string ShuttingDown = "ENGINE_SHUTTING_DOWN";
    public const string EngineError = "ENGINE_ERROR";
}

public sealed record ApiDiagnostic(
    [property: JsonPropertyName("file")] string? File,
    [property: JsonPropertyName("line")] int? Line,
    [property: JsonPropertyName("column")] int? Column,
    [property: JsonPropertyName("diagnosticId")] string DiagnosticId,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("severity")] string Severity = "error",
    [property: JsonPropertyName("param"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Param = null);

public sealed class ApiError : Exception
{
    public ApiError(int status, string code, string message, Exception? inner = null) : base(message, inner)
    {
        Status = status;
        Code = code;
    }

    public int Status { get; }
    public string Code { get; }
    public ApiDiagnostic[] Diagnostics { get; init; } = Array.Empty<ApiDiagnostic>();
    public CommandSpec? Command { get; init; }
    public object? ExpectedSchema { get; init; }
    public object? Example { get; init; }
    public object? Details { get; init; }
    public object? Batch { get; init; }
    public bool DoNotRetry { get; init; } = true;

    public ApiError With(string prefix, CommandSpec? command, object context) => new(Status, Code, prefix + Message, InnerException ?? this)
    {
        Diagnostics = Diagnostics,
        Command = Command ?? command,
        ExpectedSchema = ExpectedSchema,
        Example = Example,
        Details = Details,
        Batch = context,
        DoNotRetry = DoNotRetry
    };

    public static ApiError From(Exception ex) => ex switch
    {
        ApiError a => a,
        DispatchTimeoutException t => new ApiError(504, ErrorCodes.DispatchTimeout, t.Message, t) { Details = new { timeoutMs = t.TimeoutMs, started = t.Started } },
        ApiException a => new ApiError(a.Status, a.Status switch
        {
            404 => ErrorCodes.UnknownRoute,
            405 => ErrorCodes.MethodNotAllowed,
            403 => ErrorCodes.Forbidden,
            413 => ErrorCodes.PayloadTooLarge,
            503 => ErrorCodes.ShuttingDown,
            >= 400 and < 500 => ErrorCodes.InvalidSchema,
            _ => ErrorCodes.EngineError
        }, a.Message, a) { DoNotRetry = a.Status != 503 },
        ObjectDisposedException => new ApiError(503, ErrorCodes.ShuttingDown, "Motor cerrandose", ex) { DoNotRetry = false },
        NotImplementedException => new ApiError(501, ErrorCodes.NotAvailable, ex.Message, ex),
        KeyNotFoundException => new ApiError(404, ErrorCodes.EntityNotFound, ex.Message, ex),
        FileNotFoundException or DirectoryNotFoundException => new ApiError(404, ErrorCodes.AssetNotFound, ex.Message, ex),
        UnauthorizedAccessException => new ApiError(403, ErrorCodes.Forbidden, ex.Message, ex),
        JsonException => new ApiError(400, ErrorCodes.InvalidSchema, "JSON invalido: " + ex.Message, ex),
        ArgumentException or FormatException or InvalidCastException => new ApiError(400, ErrorCodes.InvalidSchema, ex.Message, ex),
        InvalidOperationException or InvalidDataException => new ApiError(409, ErrorCodes.InvalidState, ex.Message, ex),
        _ => new ApiError(500, ErrorCodes.EngineError, $"{ex.GetType().Name}: {ex.Message}", ex)
    };

    public Dictionary<string, object?> ToPayload(CommandSpec? fallback)
    {
        var cmd = Command ?? fallback;
        var d = new Dictionary<string, object?>
        {
            ["ok"] = false,
            ["status"] = Status,
            ["errorCode"] = Code,
            ["message"] = Message,
            ["error"] = Message,
            ["diagnostics"] = Diagnostics
        };
        if (cmd != null) d["command"] = cmd.Name;
        if ((ExpectedSchema ?? cmd?.Schema()) is { } schema) d["expectedSchema"] = schema;
        if ((Example ?? cmd?.Example) is { } example) d["examplePayload"] = example;
        if (Details != null) d["details"] = Details;
        if (Batch != null) d["batch"] = Batch;
        d["doNotRetrySamePayload"] = DoNotRetry;
        d["hint"] = Code == ErrorCodes.DispatchTimeout
            ? "Comprueba GET /scene/state antes de repetir; para comandos largos usa ?timeoutMs=30000"
            : DoNotRetry
            ? "No repitas el mismo payload: corrige segun expectedSchema/examplePayload o consulta GET /commands"
            : "Error transitorio: puedes reintentar";
        return d;
    }
}
