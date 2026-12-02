using static HttpParser.Tests.TestHelpers;

namespace HttpParser.Tests;

public class ChunkedTests
{
    private const string ChunkedRequestHead = "POST /upload HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n";

    [Fact]
    public void AssemblesSeveralChunks()
    {
        HttpResponse response = ParseResponseOk(
            "HTTP/1.1 200 OK\r\n" +
            "Transfer-Encoding: chunked\r\n" +
            "\r\n" +
            "4\r\nWiki\r\n" +
            "5\r\npedia\r\n" +
            "E\r\n in\r\n\r\nchunks.\r\n" +
            "0\r\n" +
            "\r\n");

        Assert.Equal("Wikipedia in\r\n\r\nchunks.", response.GetBodyAsString());
        Assert.Equal(BodyFraming.Chunked, response.BodyFraming);
        Assert.Empty(response.Trailers);
    }

    [Fact]
    public void ChunkedRequest()
    {
        HttpRequest request = ParseRequestOk(ChunkedRequestHead + "3\r\nabc\r\n3\r\ndef\r\n1\r\ng\r\n0\r\n\r\n");

        Assert.Equal("abcdefg", request.GetBodyAsString());
    }

    [Fact]
    public void ChunkSizeIsHexInAnyCase()
    {
        HttpRequest request = ParseRequestOk(
            ChunkedRequestHead + "a\r\n0123456789\r\nA\r\nabcdefghij\r\n0\r\n\r\n");

        Assert.Equal("0123456789abcdefghij", request.GetBodyAsString());
    }

    [Fact]
    public void ChunkExtensionsAreIgnored()
    {
        HttpRequest request = ParseRequestOk(ChunkedRequestHead + "5;name=value\r\nhello\r\n0;last\r\n\r\n");

        Assert.Equal("hello", request.GetBodyAsString());
    }

    [Fact]
    public void ChunkDataMayContainCrlf()
    {
        HttpRequest request = ParseRequestOk(ChunkedRequestHead + "4\r\n\r\n\r\n\r\n0\r\n\r\n");

        Assert.Equal("\r\n\r\n", request.GetBodyAsString());
    }

    [Fact]
    public void OnlyLastChunkMeansEmptyBody()
    {
        HttpRequest request = ParseRequestOk(ChunkedRequestHead + "0\r\n\r\n");

        Assert.Empty(request.Body);
        Assert.Equal(BodyFraming.Chunked, request.BodyFraming);
    }

    [Fact]
    public void ParsesTrailers()
    {
        HttpRequest request = ParseRequestOk(
            ChunkedRequestHead + "2\r\nhi\r\n0\r\nX-Checksum: 42\r\nx-extra: yes\r\n\r\n");

        Assert.Equal("hi", request.GetBodyAsString());
        Assert.Equal(2, request.Trailers.Count);
        Assert.Equal("42", request.Trailers.GetFirstValue("x-checksum"));
        Assert.Equal("yes", request.Trailers.GetFirstValue("X-Extra"));
    }

    [Fact]
    public void StopsAfterChunkedBody()
    {
        const string message = ChunkedRequestHead + "2\r\nhi\r\n0\r\n\r\n";
        HttpParseResult<HttpRequest> result = HttpMessageParser.ParseRequest(message + "EXTRA");

        Assert.True(result.IsSuccess);
        Assert.Equal(message.Length, result.BytesConsumed);
    }

    [Fact]
    public void ChunkedAfterOtherCodingInResponse()
    {
        HttpResponse response = ParseResponseOk(
            "HTTP/1.1 200 OK\r\nTransfer-Encoding: gzip, chunked\r\n\r\n3\r\nxyz\r\n0\r\n\r\n");

        // Парсер снимает только chunked-фрейминг; распаковку gzip он не выполняет.
        Assert.Equal(BodyFraming.Chunked, response.BodyFraming);
        Assert.Equal("xyz", response.GetBodyAsString());
    }
}
