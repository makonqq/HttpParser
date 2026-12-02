namespace HttpParser.Internal;

/// <summary>
/// Внутреннее исключение: позволяет прервать разбор из любой глубины.
/// Наружу никогда не выходит — HttpMessageParser превращает его в HttpParseResult с ошибкой.
/// </summary>
internal sealed class HttpParseException : Exception
{
    public HttpParseException(HttpParseErrorCode code, string message, int position)
        : base(message)
    {
        Error = new HttpParseError(code, message, position);
    }

    public HttpParseError Error { get; }
}
