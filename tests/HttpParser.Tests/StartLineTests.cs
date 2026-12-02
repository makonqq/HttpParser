using static HttpParser.Tests.TestHelpers;

namespace HttpParser.Tests;

public class StartLineTests
{
    [Fact]
    public void ParsesRequestLine()
    {
        HttpRequest request = ParseRequestOk("GET /index.html?page=2 HTTP/1.1\r\nHost: example.com\r\n\r\n");

        Assert.Equal("GET", request.Method);
        Assert.Equal("/index.html?page=2", request.Target);
        Assert.Equal("HTTP/1.1", request.Version);
        Assert.Single(request.Headers);
        Assert.Empty(request.Body);
        Assert.Equal(BodyFraming.None, request.BodyFraming);
    }

    [Fact]
    public void ParsesStatusLine()
    {
        HttpResponse response = ParseResponseOk("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n");

        Assert.Equal("HTTP/1.1", response.Version);
        Assert.Equal(404, response.StatusCode);
        Assert.Equal("Not Found", response.ReasonPhrase);
    }

    [Theory]
    [InlineData("HTTP/1.1 200\r\nContent-Length: 0\r\n\r\n")]
    [InlineData("HTTP/1.1 200 \r\nContent-Length: 0\r\n\r\n")]
    public void ReasonPhraseMayBeEmpty(string raw)
    {
        HttpResponse response = ParseResponseOk(raw);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(string.Empty, response.ReasonPhrase);
    }

    [Fact]
    public void AutoDetectsRequestAndResponse()
    {
        HttpParseResult<HttpMessage> request = HttpMessageParser.Parse("DELETE /items/7 HTTP/1.0\r\n\r\n");
        HttpParseResult<HttpMessage> response = HttpMessageParser.Parse("HTTP/1.0 204 No Content\r\n\r\n");

        HttpRequest parsedRequest = Assert.IsType<HttpRequest>(request.Message);
        HttpResponse parsedResponse = Assert.IsType<HttpResponse>(response.Message);
        Assert.Equal("DELETE", parsedRequest.Method);
        Assert.Equal(204, parsedResponse.StatusCode);
    }

    [Fact]
    public void IgnoresEmptyLinesBeforeRequestLine()
    {
        HttpRequest request = ParseRequestOk("\r\n\r\nGET / HTTP/1.1\r\n\r\n");

        Assert.Equal("/", request.Target);
    }

    [Fact]
    public void ParseRequestRejectsResponse()
    {
        HttpParseResult<HttpRequest> result = HttpMessageParser.ParseRequest("HTTP/1.1 200 OK\r\n\r\n");

        Assert.False(result.IsSuccess);
        Assert.Equal(HttpParseErrorCode.InvalidStartLine, result.Error!.Code);
    }

    [Fact]
    public void ParseResponseRejectsRequest()
    {
        HttpParseResult<HttpResponse> result = HttpMessageParser.ParseResponse("GET / HTTP/1.1\r\n\r\n");

        Assert.False(result.IsSuccess);
        Assert.Equal(HttpParseErrorCode.InvalidStartLine, result.Error!.Code);
    }
}
