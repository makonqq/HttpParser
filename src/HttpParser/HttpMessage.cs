using System.Text;

namespace HttpParser;

/// <summary>Каким способом определена длина тела.</summary>
public enum BodyFraming
{
    /// <summary>Тела нет по правилам протокола (запрос без Content-Length/Transfer-Encoding, ответы 1xx/204/304, ответ на HEAD).</summary>
    None,

    /// <summary>Длина задана заголовком Content-Length.</summary>
    ContentLength,

    /// <summary>Тело передано чанками (Transfer-Encoding: chunked).</summary>
    Chunked,

    /// <summary>Ответ без указания длины: тело — всё до конца данных (до закрытия соединения).</summary>
    UntilEndOfData,
}

/// <summary>Общая часть запроса и ответа.</summary>
public abstract class HttpMessage
{
    private protected HttpMessage(
        string version, HttpHeaders headers, byte[] body, BodyFraming framing, HttpHeaders trailers)
    {
        Version = version;
        Headers = headers;
        Body = body;
        BodyFraming = framing;
        Trailers = trailers;
    }

    /// <summary>Версия протокола, например «HTTP/1.1».</summary>
    public string Version { get; }

    public HttpHeaders Headers { get; }

    /// <summary>Тело в байтах. Для chunked — уже собранное из чанков (без размеров и CRLF).</summary>
    public byte[] Body { get; }

    public BodyFraming BodyFraming { get; }

    /// <summary>Трейлеры после последнего чанка (пусто, если их нет или тело не chunked).</summary>
    public HttpHeaders Trailers { get; }

    /// <summary>Тело как текст (по умолчанию UTF-8).</summary>
    public string GetBodyAsString(Encoding? encoding = null) => (encoding ?? Encoding.UTF8).GetString(Body);
}

/// <summary>HTTP-запрос: «МЕТОД ЦЕЛЬ ВЕРСИЯ».</summary>
public sealed class HttpRequest : HttpMessage
{
    internal HttpRequest(
        string method, string target, string version,
        HttpHeaders headers, byte[] body, BodyFraming framing, HttpHeaders trailers)
        : base(version, headers, body, framing, trailers)
    {
        Method = method;
        Target = target;
    }

    public string Method { get; }

    /// <summary>Цель запроса (request-target), например «/index.html?page=2».</summary>
    public string Target { get; }

    public override string ToString() => $"{Method} {Target} {Version}";
}

/// <summary>HTTP-ответ: «ВЕРСИЯ КОД ПОЯСНЕНИЕ».</summary>
public sealed class HttpResponse : HttpMessage
{
    internal HttpResponse(
        int statusCode, string reasonPhrase, string version,
        HttpHeaders headers, byte[] body, BodyFraming framing, HttpHeaders trailers)
        : base(version, headers, body, framing, trailers)
    {
        StatusCode = statusCode;
        ReasonPhrase = reasonPhrase;
    }

    public int StatusCode { get; }

    /// <summary>Текстовое пояснение («OK», «Not Found»); может быть пустым.</summary>
    public string ReasonPhrase { get; }

    public override string ToString() => $"{Version} {StatusCode} {ReasonPhrase}".TrimEnd();
}
