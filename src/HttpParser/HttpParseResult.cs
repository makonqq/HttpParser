using System.Diagnostics.CodeAnalysis;

namespace HttpParser;

/// <summary>Вид ошибки разбора — удобно проверять в коде и тестах.</summary>
public enum HttpParseErrorCode
{
    EmptyInput,
    InvalidLineEnding,
    InvalidStartLine,
    InvalidMethod,
    InvalidRequestTarget,
    InvalidVersion,
    InvalidStatusCode,
    IncompleteHeaders,
    InvalidHeader,
    ObsoleteLineFolding,
    InvalidContentLength,
    ConflictingContentLength,
    ContentLengthWithTransferEncoding,
    UnsupportedTransferEncoding,
    InvalidChunkSize,
    InvalidChunk,
    IncompleteBody,
}

/// <summary>Описание ошибки: код, понятное сообщение и смещение в байтах, где обнаружена проблема.</summary>
public sealed record HttpParseError(HttpParseErrorCode Code, string Message, int Position)
{
    public override string ToString() => $"{Code} (позиция {Position}): {Message}";
}

/// <summary>
/// Результат разбора. Парсер не бросает исключений на некорректном вводе —
/// вместо этого возвращается результат с <see cref="Error"/>.
/// </summary>
public sealed class HttpParseResult<T> where T : HttpMessage
{
    private HttpParseResult(bool isSuccess, T? message, HttpParseError? error, int bytesConsumed)
    {
        IsSuccess = isSuccess;
        Message = message;
        Error = error;
        BytesConsumed = bytesConsumed;
    }

    [MemberNotNullWhen(true, nameof(Message))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess { get; }

    public T? Message { get; }

    public HttpParseError? Error { get; }

    /// <summary>
    /// Сколько байт занимает разобранное сообщение. Если меньше длины входа —
    /// после сообщения есть ещё данные (например, следующее сообщение в том же соединении).
    /// </summary>
    public int BytesConsumed { get; }

    internal static HttpParseResult<T> Success(T message, int bytesConsumed) =>
        new(true, message, null, bytesConsumed);

    internal static HttpParseResult<T> Failure(HttpParseError error) =>
        new(false, null, error, 0);
}
