using System.Text.Json.Serialization;

namespace Arsenal.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ToolStatus>))]
public enum ToolStatus { Ok, Error }

/// <summary>Răspunsul comun al tools-urilor. Erorile ajung la model ca date, nu ca excepții.</summary>
public sealed record ToolResult<T>
{
    private ToolResult() { }

    public ToolStatus Status { get; private init; }
    public T? Data { get; private init; }
    public string? ErrorCode { get; private init; }
    public string? Message { get; private init; }
    public bool Retryable { get; private init; }

    public static ToolResult<T> Ok(T data) => new() { Status = ToolStatus.Ok, Data = data };

    public static ToolResult<T> Fail(string errorCode, string message, bool retryable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new() { Status = ToolStatus.Error, ErrorCode = errorCode, Message = message, Retryable = retryable };
    }
}
