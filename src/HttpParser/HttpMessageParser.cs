using System.Globalization;
using System.Text;
using HttpParser.Internal;
using static HttpParser.HttpParseErrorCode;

namespace HttpParser;

/// <summary>
/// Парсер HTTP/1.x-сообщений (RFC 9112). Точка входа библиотеки.
/// Ни один метод не бросает исключений на некорректных данных — ошибка возвращается в результате.
/// </summary>
public static class HttpMessageParser
{
    private const string TokenSymbols = "!#$%&'*+-.^_`|~";

    /// <summary>Разбирает запрос или ответ: если сообщение начинается с «HTTP/», это ответ.</summary>
    public static HttpParseResult<HttpMessage> Parse(byte[]? data) => Run(data, ParseAnyMessage);

    /// <summary>То же для строки (кодируется в UTF-8).</summary>
    public static HttpParseResult<HttpMessage> Parse(string? text) => Parse(ToBytes(text));

    public static HttpParseResult<HttpRequest> ParseRequest(byte[]? data) => Run(data, ParseRequestMessage);

    public static HttpParseResult<HttpRequest> ParseRequest(string? text) => ParseRequest(ToBytes(text));

    /// <param name="data">Сырые байты ответа.</param>
    /// <param name="isResponseToHeadRequest">
    /// true, если это ответ на HEAD-запрос: у такого ответа тела нет, даже если есть Content-Length.
    /// </param>
    public static HttpParseResult<HttpResponse> ParseResponse(byte[]? data, bool isResponseToHeadRequest = false) =>
        Run(data, reader => ParseResponseMessage(reader, isResponseToHeadRequest));

    public static HttpParseResult<HttpResponse> ParseResponse(string? text, bool isResponseToHeadRequest = false) =>
        ParseResponse(ToBytes(text), isResponseToHeadRequest);

    // ------------------------------------------------------------------ общий каркас

    private static HttpParseResult<T> Run<T>(byte[]? data, Func<ByteReader, T> parse) where T : HttpMessage
    {
        if (data is null || data.Length == 0)
        {
            return HttpParseResult<T>.Failure(new HttpParseError(EmptyInput, "Входные данные пусты.", 0));
        }

        var reader = new ByteReader(data);
        try
        {
            T message = parse(reader);
            return HttpParseResult<T>.Success(message, reader.Position);
        }
        catch (HttpParseException ex)
        {
            return HttpParseResult<T>.Failure(ex.Error);
        }
    }

    private static byte[]? ToBytes(string? text) => text is null ? null : Encoding.UTF8.GetBytes(text);

    private static HttpMessage ParseAnyMessage(ByteReader reader)
    {
        reader.SkipEmptyLines();
        return reader.StartsWith("HTTP/"u8)
            ? ParseResponseMessage(reader, isResponseToHead: false)
            : ParseRequestMessage(reader);
    }

    // ------------------------------------------------------------------ стартовая строка

    private static HttpRequest ParseRequestMessage(ByteReader reader)
    {
        string line = ReadStartLine(reader, out int start);

        if (line.StartsWith("HTTP/", StringComparison.Ordinal))
        {
            throw Error(InvalidStartLine,
                $"Ожидался запрос, но «{Show(line)}» похоже на статусную строку ответа.", start);
        }

        string[] parts = line.Split(' ');
        if (parts.Length != 3 || parts.Any(p => p.Length == 0))
        {
            throw Error(InvalidStartLine,
                $"Строка запроса «{Show(line)}» должна иметь вид «МЕТОД ЦЕЛЬ HTTP/x.y» с одним пробелом между частями.",
                start);
        }

        string method = parts[0];
        string target = parts[1];
        string version = parts[2];

        if (!IsToken(method))
        {
            throw Error(InvalidMethod, $"Недопустимое имя метода «{Show(method)}».", start);
        }

        if (target.Any(c => c <= ' ' || c >= (char)0x7F))
        {
            throw Error(InvalidRequestTarget,
                $"Цель запроса «{Show(target)}» содержит недопустимые символы.", start);
        }

        ValidateVersion(version, start);

        HttpHeaders headers = ParseFieldLines(reader, isTrailer: false);
        BodyResult body = ReadBody(reader, headers, isRequest: true, statusCode: 0, isResponseToHead: false);
        return new HttpRequest(method, target, version, headers, body.Body, body.Framing, body.Trailers);
    }

    private static HttpResponse ParseResponseMessage(ByteReader reader, bool isResponseToHead)
    {
        string line = ReadStartLine(reader, out int start);

        int firstSpace = line.IndexOf(' ');
        if (!line.StartsWith("HTTP/", StringComparison.Ordinal) || firstSpace < 0)
        {
            throw Error(InvalidStartLine,
                $"Статусная строка «{Show(line)}» должна иметь вид «HTTP/x.y КОД [ПОЯСНЕНИЕ]».", start);
        }

        string version = line[..firstSpace];
        ValidateVersion(version, start);

        string rest = line[(firstSpace + 1)..];
        int secondSpace = rest.IndexOf(' ');
        string codeText = secondSpace < 0 ? rest : rest[..secondSpace];
        string reason = secondSpace < 0 ? string.Empty : rest[(secondSpace + 1)..];

        if (codeText.Length != 3 || !codeText.All(char.IsAsciiDigit))
        {
            throw Error(InvalidStatusCode,
                $"Код статуса «{Show(codeText)}» должен состоять ровно из трёх цифр.", start);
        }

        int statusCode = int.Parse(codeText, NumberStyles.None, CultureInfo.InvariantCulture);
        if (statusCode < 100 || statusCode > 599)
        {
            throw Error(InvalidStatusCode, $"Код статуса {statusCode} вне диапазона 100–599.", start);
        }

        if (reason.Any(IsForbiddenControl))
        {
            throw Error(InvalidStartLine, "Пояснение к статусу содержит управляющие символы.", start);
        }

        HttpHeaders headers = ParseFieldLines(reader, isTrailer: false);
        BodyResult body = ReadBody(reader, headers, isRequest: false, statusCode, isResponseToHead);
        return new HttpResponse(statusCode, reason, version, headers, body.Body, body.Framing, body.Trailers);
    }

    private static string ReadStartLine(ByteReader reader, out int start)
    {
        reader.SkipEmptyLines();
        start = reader.Position;
        if (reader.IsAtEnd)
        {
            throw Error(EmptyInput, "Сообщение состоит только из пустых строк.", start);
        }

        return reader.ReadLine()
            ?? throw Error(IncompleteHeaders, "Стартовая строка не завершена CRLF (сообщение оборвано).", start);
    }

    private static void ValidateVersion(string version, int position)
    {
        bool valid = version.Length == 8
                     && version.StartsWith("HTTP/", StringComparison.Ordinal)
                     && char.IsAsciiDigit(version[5])
                     && version[6] == '.'
                     && char.IsAsciiDigit(version[7]);
        if (!valid)
        {
            throw Error(InvalidVersion,
                $"Некорректная версия протокола «{Show(version)}», ожидается HTTP/x.y (например, HTTP/1.1).",
                position);
        }
    }

    // ------------------------------------------------------------------ заголовки и трейлеры

    /// <summary>Читает строки «Имя: значение» до пустой строки. Тот же формат у трейлеров chunked-тела.</summary>
    private static HttpHeaders ParseFieldLines(ByteReader reader, bool isTrailer)
    {
        var fields = new HttpHeaders();
        while (true)
        {
            int lineStart = reader.Position;
            string? line = reader.ReadLine();
            if (line is null)
            {
                throw isTrailer
                    ? Error(IncompleteBody,
                        "Не найдена пустая строка, завершающая chunked-тело (после последнего чанка и трейлеров).",
                        lineStart)
                    : Error(IncompleteHeaders, "Не найдена пустая строка, завершающая заголовки.", lineStart);
            }

            if (line.Length == 0)
            {
                return fields;
            }

            if (line[0] is ' ' or '\t')
            {
                throw Error(ObsoleteLineFolding,
                    "Строка начинается с пробела: перенос значения заголовка (obs-fold) запрещён RFC 9112.",
                    lineStart);
            }

            int colon = line.IndexOf(':');
            if (colon < 0)
            {
                throw Error(InvalidHeader, $"В строке заголовка «{Show(line)}» нет двоеточия.", lineStart);
            }

            string name = line[..colon];
            if (name.Length == 0)
            {
                throw Error(InvalidHeader, $"Пустое имя заголовка в строке «{Show(line)}».", lineStart);
            }

            if (name[^1] is ' ' or '\t')
            {
                throw Error(InvalidHeader,
                    $"Пробел между именем заголовка «{Show(name.TrimEnd(' ', '\t'))}» и двоеточием недопустим.",
                    lineStart);
            }

            if (!IsToken(name))
            {
                throw Error(InvalidHeader, $"Недопустимые символы в имени заголовка «{Show(name)}».", lineStart);
            }

            string value = line[(colon + 1)..].Trim(' ', '\t');
            foreach (char c in value)
            {
                if (IsForbiddenControl(c))
                {
                    throw Error(InvalidHeader,
                        $"Значение заголовка «{name}» содержит управляющий символ (код {(int)c}).", lineStart);
                }
            }

            fields.Add(name, value);
        }
    }

    // ------------------------------------------------------------------ длина тела (RFC 9112, §6.3)

    private readonly record struct BodyResult(byte[] Body, BodyFraming Framing, HttpHeaders Trailers);

    private static BodyResult NoBody() => new(Array.Empty<byte>(), BodyFraming.None, new HttpHeaders());

    private static BodyResult ReadBody(
        ByteReader reader, HttpHeaders headers, bool isRequest, int statusCode, bool isResponseToHead)
    {
        // 1. У ответов на HEAD и ответов 1xx, 204, 304 тела не бывает, что бы ни было в заголовках.
        if (!isRequest && (isResponseToHead || statusCode < 200 || statusCode == 204 || statusCode == 304))
        {
            return NoBody();
        }

        IReadOnlyList<string> transferEncoding = headers.GetValues("Transfer-Encoding");
        IReadOnlyList<string> contentLength = headers.GetValues("Content-Length");
        int position = reader.Position;

        // 2. Transfer-Encoding имеет приоритет; вместе с Content-Length — отклоняем (защита от smuggling).
        if (transferEncoding.Count > 0)
        {
            if (contentLength.Count > 0)
            {
                throw Error(ContentLengthWithTransferEncoding,
                    "Одновременно указаны Content-Length и Transfer-Encoding: длина тела неоднозначна.", position);
            }

            List<string> codings = SplitList(transferEncoding);
            if (codings.Count == 0)
            {
                throw Error(UnsupportedTransferEncoding, "Пустое значение Transfer-Encoding.", position);
            }

            int chunkedCount = codings.Count(IsChunked);
            if (chunkedCount == 1 && IsChunked(codings[^1]))
            {
                return ReadChunkedBody(reader);
            }

            if (chunkedCount > 0)
            {
                throw Error(UnsupportedTransferEncoding,
                    $"Кодирование chunked должно быть указано один раз и последним (указано: {string.Join(", ", codings)}).",
                    position);
            }

            if (isRequest)
            {
                throw Error(UnsupportedTransferEncoding,
                    $"В запросе последним кодированием Transfer-Encoding должно быть chunked (указано: {string.Join(", ", codings)}).",
                    position);
            }

            return new BodyResult(reader.ReadToEnd(), BodyFraming.UntilEndOfData, new HttpHeaders());
        }

        // 3. Content-Length.
        if (contentLength.Count > 0)
        {
            int length = ParseContentLength(contentLength, reader);
            return new BodyResult(reader.ReadBytes(length), BodyFraming.ContentLength, new HttpHeaders());
        }

        // 4. Длина не указана: у запроса тела нет, у ответа тело — всё до конца данных.
        return isRequest
            ? NoBody()
            : new BodyResult(reader.ReadToEnd(), BodyFraming.UntilEndOfData, new HttpHeaders());
    }

    private static int ParseContentLength(IReadOnlyList<string> values, ByteReader reader)
    {
        int position = reader.Position;
        long? length = null;

        // Допускаются повторы одного и того же значения: «5, 5» или два заголовка «5».
        foreach (string item in SplitList(values))
        {
            if (!item.All(char.IsAsciiDigit)
                || !long.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out long parsed))
            {
                throw Error(InvalidContentLength,
                    $"Некорректное значение Content-Length «{Show(item)}»: ожидается неотрицательное целое число.",
                    position);
            }

            if (length is not null && length.Value != parsed)
            {
                throw Error(ConflictingContentLength,
                    $"Указаны разные значения Content-Length: {string.Join(", ", values)}.", position);
            }

            length = parsed;
        }

        if (length is null)
        {
            throw Error(InvalidContentLength, "Пустое значение Content-Length.", position);
        }

        if (length.Value > reader.Remaining)
        {
            throw Error(IncompleteBody,
                $"По Content-Length ожидается {length.Value} байт тела, а доступно только {reader.Remaining}.",
                position);
        }

        return (int)length.Value;
    }

    // ------------------------------------------------------------------ chunked

    /// <summary>
    /// Формат: (размер-в-hex [;расширения] CRLF  данные CRLF)*  0 [;расширения] CRLF  трейлеры  CRLF.
    /// </summary>
    private static BodyResult ReadChunkedBody(ByteReader reader)
    {
        using var body = new MemoryStream();
        int chunkNumber = 0;

        while (true)
        {
            chunkNumber++;
            int lineStart = reader.Position;
            string? sizeLine = reader.ReadLine()
                ?? throw Error(IncompleteBody,
                    $"Не найдена строка размера чанка №{chunkNumber}: chunked-тело оборвано.", lineStart);

            int size = ParseChunkSize(sizeLine, chunkNumber, lineStart);
            if (size == 0)
            {
                break; // последний чанк
            }

            if (size > reader.Remaining)
            {
                throw Error(IncompleteBody,
                    $"Чанк №{chunkNumber} заявляет {size} байт, а доступно только {reader.Remaining}.",
                    reader.Position);
            }

            byte[] data = reader.ReadBytes(size);
            body.Write(data, 0, data.Length);

            int afterData = reader.Position;
            if (!reader.TryReadCrlf())
            {
                throw reader.Remaining < 2
                    ? Error(IncompleteBody, $"После данных чанка №{chunkNumber} данные оборваны.", afterData)
                    : Error(InvalidChunk,
                        $"После данных чанка №{chunkNumber} ожидался CRLF — вероятно, размер чанка указан неверно.",
                        afterData);
            }
        }

        HttpHeaders trailers = ParseFieldLines(reader, isTrailer: true);
        return new BodyResult(body.ToArray(), BodyFraming.Chunked, trailers);
    }

    private static int ParseChunkSize(string line, int chunkNumber, int position)
    {
        int semicolon = line.IndexOf(';');
        string sizeText = (semicolon >= 0 ? line[..semicolon] : line).TrimEnd(' ', '\t');

        if (sizeText.Length == 0)
        {
            throw Error(InvalidChunkSize, $"Не указан размер чанка №{chunkNumber}.", position);
        }

        long size = 0;
        foreach (char c in sizeText)
        {
            int digit = HexValue(c);
            if (digit < 0)
            {
                throw Error(InvalidChunkSize,
                    $"Размер чанка №{chunkNumber} «{Show(sizeText)}» не является шестнадцатеричным числом.",
                    position);
            }

            size = size * 16 + digit;
            if (size > int.MaxValue)
            {
                throw Error(InvalidChunkSize, $"Размер чанка №{chunkNumber} слишком велик.", position);
            }
        }

        return (int)size;
    }

    // ------------------------------------------------------------------ вспомогательное

    private static HttpParseException Error(HttpParseErrorCode code, string message, int position) =>
        new(code, message, position);

    /// <summary>token из RFC 9110: латиница, цифры и символы !#$%&amp;'*+-.^_`|~.</summary>
    private static bool IsToken(string text) =>
        text.Length > 0 && text.All(c => char.IsAsciiLetterOrDigit(c) || TokenSymbols.Contains(c));

    /// <summary>Управляющие символы, кроме табуляции, недопустимы в значениях заголовков и пояснении статуса.</summary>
    private static bool IsForbiddenControl(char c) => (c < ' ' && c != '\t') || c == (char)0x7F;

    private static bool IsChunked(string coding) =>
        string.Equals(coding, "chunked", StringComparison.OrdinalIgnoreCase);

    /// <summary>Разбивает значения вида «a, b» на элементы, убирая пробелы и пустые элементы.</summary>
    private static List<string> SplitList(IEnumerable<string> values) =>
        values.SelectMany(v => v.Split(','))
              .Select(s => s.Trim(' ', '\t'))
              .Where(s => s.Length > 0)
              .ToList();

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    /// <summary>Безопасный для вывода фрагмент входа: без управляющих символов, не длиннее 60 символов.</summary>
    private static string Show(string text)
    {
        const int maxLength = 60;
        var sb = new StringBuilder();
        foreach (char c in text.Length > maxLength ? text[..maxLength] : text)
        {
            sb.Append(char.IsControl(c) ? '?' : c);
        }

        if (text.Length > maxLength)
        {
            sb.Append('…');
        }

        return sb.ToString();
    }
}
