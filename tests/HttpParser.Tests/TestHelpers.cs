namespace HttpParser.Tests;

/// <summary>Короткие обёртки: разобрать и сразу проверить успех/неуспех.</summary>
internal static class TestHelpers
{
    public static HttpRequest ParseRequestOk(string raw)
    {
        HttpParseResult<HttpRequest> result = HttpMessageParser.ParseRequest(raw);
        Assert.True(result.IsSuccess, $"Ожидался успешный разбор, получена ошибка: {result.Error}");
        return result.Message!;
    }

    public static HttpResponse ParseResponseOk(string raw, bool isResponseToHead = false)
    {
        HttpParseResult<HttpResponse> result = HttpMessageParser.ParseResponse(raw, isResponseToHead);
        Assert.True(result.IsSuccess, $"Ожидался успешный разбор, получена ошибка: {result.Error}");
        return result.Message!;
    }

    /// <summary>Проверяет, что разбор не удался, и что ошибка содержит понятное сообщение.</summary>
    public static HttpParseError ParseFails(string? raw)
    {
        HttpParseResult<HttpMessage> result = HttpMessageParser.Parse(raw);
        Assert.False(result.IsSuccess, "Ожидалась ошибка разбора, но разбор прошёл успешно.");
        Assert.NotNull(result.Error);
        Assert.False(string.IsNullOrWhiteSpace(result.Error!.Message));
        Assert.Null(result.Message);
        return result.Error;
    }
}
