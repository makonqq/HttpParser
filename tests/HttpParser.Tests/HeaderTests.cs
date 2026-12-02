using static HttpParser.Tests.TestHelpers;

namespace HttpParser.Tests;

public class HeaderTests
{
    [Fact]
    public void LookupIgnoresCaseButKeepsOriginalName()
    {
        HttpRequest request = ParseRequestOk(
            "GET / HTTP/1.1\r\nHOST: example.com\r\ncontent-type: text/plain\r\n\r\n");

        Assert.Equal("example.com", request.Headers.GetFirstValue("host"));
        Assert.Equal("example.com", request.Headers.GetFirstValue("Host"));
        Assert.Equal("text/plain", request.Headers.GetFirstValue("Content-Type"));
        Assert.True(request.Headers.Contains("CONTENT-TYPE"));
        Assert.Equal("HOST", request.Headers[0].Name);
        Assert.Equal("content-type", request.Headers[1].Name);
    }

    [Theory]
    [InlineData("Content-Length")]
    [InlineData("content-length")]
    [InlineData("CONTENT-LENGTH")]
    [InlineData("cOnTeNt-LeNgTh")]
    public void ContentLengthNameIsCaseInsensitive(string headerName)
    {
        HttpRequest request = ParseRequestOk($"POST / HTTP/1.1\r\n{headerName}: 5\r\n\r\nhello");

        Assert.Equal("hello", request.GetBodyAsString());
        Assert.Equal(BodyFraming.ContentLength, request.BodyFraming);
    }

    [Theory]
    [InlineData("Transfer-Encoding: chunked")]
    [InlineData("transfer-encoding: Chunked")]
    [InlineData("TRANSFER-ENCODING: CHUNKED")]
    public void TransferEncodingNameAndValueAreCaseInsensitive(string headerLine)
    {
        HttpRequest request = ParseRequestOk($"POST / HTTP/1.1\r\n{headerLine}\r\n\r\n2\r\nok\r\n0\r\n\r\n");

        Assert.Equal("ok", request.GetBodyAsString());
        Assert.Equal(BodyFraming.Chunked, request.BodyFraming);
    }

    [Fact]
    public void RepeatedHeadersAreKeptInOrder()
    {
        HttpResponse response = ParseResponseOk(
            "HTTP/1.1 200 OK\r\n" +
            "Set-Cookie: a=1\r\n" +
            "Content-Length: 0\r\n" +
            "Set-Cookie: b=2\r\n" +
            "set-cookie: c=3\r\n" +
            "\r\n");

        Assert.Equal(4, response.Headers.Count);
        Assert.Equal(new[] { "a=1", "b=2", "c=3" }, response.Headers.GetValues("Set-Cookie").ToArray());
        Assert.Equal("a=1", response.Headers.GetFirstValue("SET-COOKIE"));
    }

    [Fact]
    public void RepeatedHeadersCanBeCombined()
    {
        HttpRequest request = ParseRequestOk(
            "GET / HTTP/1.1\r\nAccept: text/html\r\naccept: application/json\r\n\r\n");

        Assert.Equal("text/html, application/json", request.Headers.GetCombinedValue("Accept"));
    }

    [Fact]
    public void TrimsWhitespaceAroundValue()
    {
        HttpRequest request = ParseRequestOk("GET / HTTP/1.1\r\nX-Test: \t  value with spaces \t\r\n\r\n");

        Assert.Equal("value with spaces", request.Headers.GetFirstValue("X-Test"));
    }

    [Fact]
    public void ValueMayBeEmptyOrContainColons()
    {
        HttpRequest request = ParseRequestOk(
            "GET / HTTP/1.1\r\nX-Empty:\r\nHost: example.com:8080\r\n\r\n");

        Assert.Equal(string.Empty, request.Headers.GetFirstValue("X-Empty"));
        Assert.Equal("example.com:8080", request.Headers.GetFirstValue("Host"));
    }

    [Fact]
    public void MissingHeader()
    {
        HttpRequest request = ParseRequestOk("GET / HTTP/1.1\r\nHost: example.com\r\n\r\n");

        Assert.False(request.Headers.Contains("Authorization"));
        Assert.Null(request.Headers.GetFirstValue("Authorization"));
        Assert.Null(request.Headers.GetCombinedValue("Authorization"));
        Assert.Empty(request.Headers.GetValues("Authorization"));
    }

    [Fact]
    public void MessageWithoutHeaders()
    {
        HttpRequest request = ParseRequestOk("GET / HTTP/1.1\r\n\r\n");

        Assert.Empty(request.Headers);
    }
}
