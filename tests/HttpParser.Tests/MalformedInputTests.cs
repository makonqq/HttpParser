using static HttpParser.HttpParseErrorCode;
using static HttpParser.Tests.TestHelpers;

namespace HttpParser.Tests;

public class MalformedInputTests
{
    private const string Chunked = "POST / HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n";

    [Fact]
    public void NullInputIsAnError()
    {
        Assert.Equal(EmptyInput, HttpMessageParser.Parse((byte[]?)null).Error!.Code);
        Assert.Equal(EmptyInput, HttpMessageParser.Parse((string?)null).Error!.Code);
    }

    [Theory]
    // Пустой ввод
    [InlineData("", EmptyInput)]
    [InlineData("\r\n\r\n", EmptyInput)]
    // Стартовая строка
    [InlineData("GET /\r\n\r\n", InvalidStartLine)]
    [InlineData("GET  / HTTP/1.1\r\n\r\n", InvalidStartLine)]
    [InlineData("GET / HTTP/1.1 extra\r\n\r\n", InvalidStartLine)]
    [InlineData("HTTP/1.1\r\n\r\n", InvalidStartLine)]
    [InlineData("G@T / HTTP/1.1\r\n\r\n", InvalidMethod)]
    [InlineData("GET / HTTP/1.x\r\n\r\n", InvalidVersion)]
    [InlineData("GET / HTTPS/1.1\r\n\r\n", InvalidVersion)]
    [InlineData("HTTP/11 200 OK\r\n\r\n", InvalidVersion)]
    [InlineData("HTTP/1.1 20 OK\r\n\r\n", InvalidStatusCode)]
    [InlineData("HTTP/1.1 2x0 OK\r\n\r\n", InvalidStatusCode)]
    [InlineData("HTTP/1.1 999 Weird\r\n\r\n", InvalidStatusCode)]
    // Переводы строк и обрыв заголовков
    [InlineData("GET / HTTP/1.1", IncompleteHeaders)]
    [InlineData("GET / HTTP/1.1\r\nHost: x\r\n", IncompleteHeaders)]
    [InlineData("GET / HTTP/1.1\nHost: x\n\n", InvalidLineEnding)]
    [InlineData("GET / HTTP/1.1\r\nHost: x\n\r\n", InvalidLineEnding)]
    [InlineData("GET / HTTP/1.1\r\nHost: a\rb\r\n\r\n", InvalidLineEnding)]
    // Заголовки
    [InlineData("GET / HTTP/1.1\r\nHost example.com\r\n\r\n", InvalidHeader)]
    [InlineData("GET / HTTP/1.1\r\nHost : example.com\r\n\r\n", InvalidHeader)]
    [InlineData("GET / HTTP/1.1\r\n: no-name\r\n\r\n", InvalidHeader)]
    [InlineData("GET / HTTP/1.1\r\nBad Name: x\r\n\r\n", InvalidHeader)]
    [InlineData("GET / HTTP/1.1\r\nX: a\0b\r\n\r\n", InvalidHeader)]
    [InlineData("GET / HTTP/1.1\r\nX: a\r\n  continued\r\n\r\n", ObsoleteLineFolding)]
    // Content-Length
    [InlineData("POST / HTTP/1.1\r\nContent-Length: abc\r\n\r\n", InvalidContentLength)]
    [InlineData("POST / HTTP/1.1\r\nContent-Length: -1\r\n\r\n", InvalidContentLength)]
    [InlineData("POST / HTTP/1.1\r\nContent-Length:\r\n\r\n", InvalidContentLength)]
    [InlineData("POST / HTTP/1.1\r\nContent-Length: 99999999999999999999\r\n\r\n", InvalidContentLength)]
    [InlineData("POST / HTTP/1.1\r\nContent-Length: 3\r\nContent-Length: 4\r\n\r\nabcd", ConflictingContentLength)]
    [InlineData("POST / HTTP/1.1\r\nContent-Length: 3, 4\r\n\r\nabcd", ConflictingContentLength)]
    [InlineData("POST / HTTP/1.1\r\nContent-Length: 10\r\n\r\nabc", IncompleteBody)]
    // Transfer-Encoding
    [InlineData("POST / HTTP/1.1\r\nContent-Length: 3\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n", ContentLengthWithTransferEncoding)]
    [InlineData("POST / HTTP/1.1\r\nTransfer-Encoding: gzip\r\n\r\nabc", UnsupportedTransferEncoding)]
    [InlineData("POST / HTTP/1.1\r\nTransfer-Encoding: chunked, gzip\r\n\r\n0\r\n\r\n", UnsupportedTransferEncoding)]
    [InlineData("POST / HTTP/1.1\r\nTransfer-Encoding: chunked\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n", UnsupportedTransferEncoding)]
    public void ReturnsErrorWithExpectedCode(string raw, HttpParseErrorCode expected)
    {
        HttpParseError error = ParseFails(raw);

        Assert.Equal(expected, error.Code);
    }

    [Theory]
    [InlineData("XYZ\r\nabc\r\n0\r\n\r\n", InvalidChunkSize)]       // не hex
    [InlineData("-1\r\nabc\r\n0\r\n\r\n", InvalidChunkSize)]        // отрицательный
    [InlineData("\r\nabc\r\n0\r\n\r\n", InvalidChunkSize)]          // пустой размер
    [InlineData("FFFFFFFFFF\r\nabc\r\n0\r\n\r\n", InvalidChunkSize)] // слишком большой
    [InlineData("3\r\nabcd\r\n0\r\n\r\n", InvalidChunk)]            // размер меньше данных
    [InlineData("14\r\nabc\r\n0\r\n\r\n", IncompleteBody)]          // размер больше данных
    [InlineData("3\r\nabc", IncompleteBody)]                        // нет CRLF после данных
    [InlineData("3\r\nabc\r\n", IncompleteBody)]                    // нет последнего чанка
    [InlineData("3\r\nabc\r\n0\r\n", IncompleteBody)]               // нет завершающей пустой строки
    [InlineData("0\r\nBad Trailer\r\n\r\n", InvalidHeader)]         // битый трейлер
    public void BrokenChunkedBody(string body, HttpParseErrorCode expected)
    {
        HttpParseError error = ParseFails(Chunked + body);

        Assert.Equal(expected, error.Code);
    }

    [Fact]
    public void ErrorPointsToProblemPosition()
    {
        // «GET / HTTP/1.1\r\n» — 16 байт, битая строка заголовка начинается сразу после неё.
        HttpParseError error = ParseFails("GET / HTTP/1.1\r\nHost example.com\r\n\r\n");

        Assert.Equal(16, error.Position);
        Assert.Contains("двоеточ", error.Message);
    }
}
