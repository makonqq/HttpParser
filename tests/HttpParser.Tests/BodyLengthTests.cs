using System.Text;
using static HttpParser.Tests.TestHelpers;

namespace HttpParser.Tests;

public class BodyLengthTests
{
    [Fact]
    public void RequestWithoutLengthHeadersHasEmptyBody()
    {
        const string raw = "GET / HTTP/1.1\r\nHost: example.com\r\n\r\n";
        HttpParseResult<HttpRequest> result = HttpMessageParser.ParseRequest(raw);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Message!.Body);
        Assert.Equal(BodyFraming.None, result.Message.BodyFraming);
        Assert.Equal(raw.Length, result.BytesConsumed);
    }

    [Fact]
    public void ContentLengthZeroMeansEmptyBody()
    {
        HttpRequest request = ParseRequestOk("POST /form HTTP/1.1\r\nContent-Length: 0\r\n\r\n");

        Assert.Empty(request.Body);
        Assert.Equal(BodyFraming.ContentLength, request.BodyFraming);
    }

    [Fact]
    public void ContentLengthReadsExactlyThatManyBytes()
    {
        const string message = "POST / HTTP/1.1\r\nContent-Length: 3\r\n\r\nabc";
        HttpParseResult<HttpRequest> result = HttpMessageParser.ParseRequest(message + "GET / HTTP/1.1\r\n\r\n");

        Assert.True(result.IsSuccess);
        Assert.Equal("abc", result.Message!.GetBodyAsString());
        Assert.Equal(message.Length, result.BytesConsumed); // остаток — следующее сообщение
    }

    [Fact]
    public void ContentLengthCountsBytesNotCharacters()
    {
        // «привет» в UTF-8 — 12 байт.
        HttpRequest request = ParseRequestOk("POST / HTTP/1.1\r\nContent-Length: 12\r\n\r\nпривет");

        Assert.Equal(12, request.Body.Length);
        Assert.Equal("привет", request.GetBodyAsString());
    }

    [Theory]
    [InlineData("Content-Length: 5\r\nContent-Length: 5\r\n")]
    [InlineData("Content-Length: 5, 5\r\n")]
    public void IdenticalRepeatedContentLengthIsAccepted(string headers)
    {
        HttpRequest request = ParseRequestOk($"POST / HTTP/1.1\r\n{headers}\r\nhello");

        Assert.Equal("hello", request.GetBodyAsString());
    }

    [Fact]
    public void BinaryBodyIsPreserved()
    {
        byte[] head = Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nContent-Length: 4\r\n\r\n");
        byte[] payload = { 0x00, 0xFF, 0x0D, 0x0A };

        HttpParseResult<HttpRequest> result = HttpMessageParser.ParseRequest(head.Concat(payload).ToArray());

        Assert.True(result.IsSuccess);
        Assert.Equal(payload, result.Message!.Body);
    }

    [Fact]
    public void ResponseWithoutLengthReadsUntilEndOfData()
    {
        HttpResponse response = ParseResponseOk("HTTP/1.0 200 OK\r\nContent-Type: text/plain\r\n\r\nsome data");

        Assert.Equal("some data", response.GetBodyAsString());
        Assert.Equal(BodyFraming.UntilEndOfData, response.BodyFraming);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(204)]
    [InlineData(304)]
    public void SomeStatusCodesNeverHaveBody(int statusCode)
    {
        // У 304 Content-Length часто описывает размер ресурса, но тела нет.
        HttpResponse response = ParseResponseOk($"HTTP/1.1 {statusCode} X\r\nContent-Length: 10\r\n\r\n");

        Assert.Empty(response.Body);
        Assert.Equal(BodyFraming.None, response.BodyFraming);
    }

    [Fact]
    public void ResponseToHeadHasNoBody()
    {
        HttpResponse response = ParseResponseOk(
            "HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\n", isResponseToHead: true);

        Assert.Empty(response.Body);
        Assert.Equal(BodyFraming.None, response.BodyFraming);
        Assert.Equal("1000", response.Headers.GetFirstValue("Content-Length"));
    }
}
