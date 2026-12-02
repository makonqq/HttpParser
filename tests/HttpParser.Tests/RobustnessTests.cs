using System.Text;

namespace HttpParser.Tests;

/// <summary>Парсер не должен бросать исключения ни на каком входе.</summary>
public class RobustnessTests
{
    [Fact]
    public void EveryTruncatedPrefixFailsGracefully()
    {
        byte[] full = Encoding.ASCII.GetBytes(
            "POST /upload HTTP/1.1\r\nHost: example.com\r\nTransfer-Encoding: chunked\r\n\r\n" +
            "5\r\nhello\r\n6\r\n world\r\n0\r\nX-Trailer: 1\r\n\r\n");

        for (int length = 0; length < full.Length; length++)
        {
            HttpParseResult<HttpMessage> result = HttpMessageParser.Parse(full[..length]);

            Assert.False(result.IsSuccess, $"Обрезанное до {length} байт сообщение не должно разбираться.");
            Assert.False(string.IsNullOrWhiteSpace(result.Error!.Message));
            Assert.InRange(result.Error.Position, 0, length);
        }

        HttpParseResult<HttpMessage> complete = HttpMessageParser.Parse(full);
        Assert.True(complete.IsSuccess);
        Assert.Equal("hello world", complete.Message!.GetBodyAsString());
    }

    [Fact]
    public void RandomBytesNeverThrow()
    {
        var random = new Random(12345);
        for (int i = 0; i < 2000; i++)
        {
            var data = new byte[random.Next(0, 200)];
            random.NextBytes(data);

            AssertConsistent(HttpMessageParser.Parse(data), data.Length);
        }
    }

    [Fact]
    public void RandomHttpLikeFragmentsNeverThrow()
    {
        // Случайные комбинации «почти правильных» кусков доходят до глубоких веток парсера.
        string[] fragments =
        {
            "GET", "POST", "HTTP/1.1", "HTTP/1.0", " ", "/", "200", "OK", "\r\n", "\r", "\n", ":", ";", ",",
            "Content-Length", "Transfer-Encoding", "chunked", "gzip", "0", "5", "A", "FFFFFFFF", "-1",
            "hello", "\t", "\0",
        };

        var random = new Random(54321);
        for (int i = 0; i < 5000; i++)
        {
            var sb = new StringBuilder();
            int parts = random.Next(1, 40);
            for (int p = 0; p < parts; p++)
            {
                sb.Append(fragments[random.Next(fragments.Length)]);
            }

            byte[] data = Encoding.UTF8.GetBytes(sb.ToString());
            AssertConsistent(HttpMessageParser.Parse(data), data.Length);
        }
    }

    private static void AssertConsistent(HttpParseResult<HttpMessage> result, int inputLength)
    {
        if (result.IsSuccess)
        {
            Assert.NotNull(result.Message);
            Assert.Null(result.Error);
            Assert.InRange(result.BytesConsumed, 1, inputLength);
        }
        else
        {
            Assert.Null(result.Message);
            Assert.False(string.IsNullOrWhiteSpace(result.Error!.Message));
        }
    }
}
