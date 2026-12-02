using System.Text;
using HttpParser;

namespace HttpParser.Cli;

/// <summary>
/// Консольная утилита: читает сырое HTTP-сообщение из файла (или stdin) и печатает результат разбора.
/// </summary>
internal static class Program
{
    private const int ExitOk = 0;
    private const int ExitUsage = 1;
    private const int ExitFileError = 2;
    private const int ExitParseError = 3;
    private const int MaxBodyPreviewChars = 2000;
    private const int MaxHexPreviewBytes = 256;

    private enum Mode { Auto, Request, Response }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        string? path = null;
        var mode = Mode.Auto;
        bool headResponse = false;
        bool fixLineEndings = false;

        foreach (string arg in args)
        {
            switch (arg)
            {
                case "-h" or "--help" or "/?":
                    PrintUsage(Console.Out);
                    return ExitOk;
                case "--request":
                    mode = Mode.Request;
                    break;
                case "--response":
                    mode = Mode.Response;
                    break;
                case "--head":
                    headResponse = true;
                    break;
                case "--fix-line-endings":
                    fixLineEndings = true;
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal) || path is not null)
                    {
                        Console.Error.WriteLine($"Ошибка: неожиданный аргумент «{arg}».");
                        PrintUsage(Console.Error);
                        return ExitUsage;
                    }

                    path = arg;
                    break;
            }
        }

        if (path is null)
        {
            Console.Error.WriteLine("Ошибка: не указан файл с HTTP-сообщением.");
            PrintUsage(Console.Error);
            return ExitUsage;
        }

        byte[] data;
        try
        {
            data = path == "-" ? ReadStdin() : File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"Ошибка: не удалось прочитать «{path}»: {ex.Message}");
            return ExitFileError;
        }

        if (fixLineEndings)
        {
            data = FixLineEndings(data);
        }

        return mode switch
        {
            Mode.Request => Report(HttpMessageParser.ParseRequest(data), data.Length),
            Mode.Response => Report(HttpMessageParser.ParseResponse(data, headResponse), data.Length),
            _ => Report(HttpMessageParser.Parse(data), data.Length),
        };
    }

    private static int Report<T>(HttpParseResult<T> result, int inputLength) where T : HttpMessage
    {
        if (!result.IsSuccess)
        {
            Console.Error.WriteLine($"Ошибка разбора [{result.Error.Code}] на позиции {result.Error.Position}:");
            Console.Error.WriteLine($"  {result.Error.Message}");
            return ExitParseError;
        }

        HttpMessage message = result.Message;
        switch (message)
        {
            case HttpRequest request:
                Console.WriteLine("Тип:      запрос");
                Console.WriteLine($"Метод:    {request.Method}");
                Console.WriteLine($"Цель:     {request.Target}");
                break;
            case HttpResponse response:
                Console.WriteLine("Тип:      ответ");
                Console.WriteLine($"Статус:   {response.StatusCode}");
                Console.WriteLine($"Пояснение: {response.ReasonPhrase}");
                break;
        }

        Console.WriteLine($"Версия:   {message.Version}");

        PrintFields("Заголовки", message.Headers);
        Console.WriteLine();
        Console.WriteLine($"Тело: {message.Body.Length} байт, длина определена: {Describe(message.BodyFraming)}");
        PrintBody(message.Body);

        if (message.Trailers.Count > 0)
        {
            PrintFields("Трейлеры", message.Trailers);
        }

        int extra = inputLength - result.BytesConsumed;
        if (extra > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"Внимание: после сообщения осталось ещё {extra} байт (например, следующее сообщение).");
        }

        return ExitOk;
    }

    private static void PrintFields(string title, HttpHeaders fields)
    {
        Console.WriteLine();
        Console.WriteLine($"{title} ({fields.Count}):");
        foreach (HttpHeader field in fields)
        {
            Console.WriteLine($"  {field.Name}: {field.Value}");
        }
    }

    private static void PrintBody(byte[] body)
    {
        if (body.Length == 0)
        {
            return;
        }

        Console.WriteLine("----- начало тела -----");
        if (TryDecodeText(body, out string? text))
        {
            Console.WriteLine(text.Length > MaxBodyPreviewChars
                ? text[..MaxBodyPreviewChars] + $"\n… (показано {MaxBodyPreviewChars} символов из {text.Length})"
                : text);
        }
        else
        {
            int shown = Math.Min(body.Length, MaxHexPreviewBytes);
            Console.WriteLine("(двоичные данные, шестнадцатеричный вид)");
            for (int offset = 0; offset < shown; offset += 16)
            {
                int count = Math.Min(16, shown - offset);
                Console.WriteLine($"{offset:X4}  {Convert.ToHexString(body, offset, count)}");
            }

            if (shown < body.Length)
            {
                Console.WriteLine($"… (показано {shown} байт из {body.Length})");
            }
        }

        Console.WriteLine("----- конец тела -----");
    }

    /// <summary>Тело считается текстом, если это корректный UTF-8 без управляющих символов (кроме \r \n \t).</summary>
    private static bool TryDecodeText(byte[] body, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? text)
    {
        text = null;
        try
        {
            string decoded = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(body);
            if (decoded.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            {
                return false;
            }

            text = decoded;
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string Describe(BodyFraming framing) => framing switch
    {
        BodyFraming.None => "тела нет по правилам протокола",
        BodyFraming.ContentLength => "по заголовку Content-Length",
        BodyFraming.Chunked => "по фреймингу chunked",
        BodyFraming.UntilEndOfData => "до конца данных (длина не указана)",
        _ => framing.ToString(),
    };

    /// <summary>Заменяет одиночные LF на CRLF — для файлов, сохранённых с Unix-переводами строк.</summary>
    private static byte[] FixLineEndings(byte[] data)
    {
        var result = new List<byte>(data.Length + 64);
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] == (byte)'\n' && (i == 0 || data[i - 1] != (byte)'\r'))
            {
                result.Add((byte)'\r');
            }

            result.Add(data[i]);
        }

        return result.ToArray();
    }

    private static byte[] ReadStdin()
    {
        using Stream stdin = Console.OpenStandardInput();
        using var buffer = new MemoryStream();
        stdin.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void PrintUsage(TextWriter writer)
    {
        writer.WriteLine("Использование: HttpParser.Cli <файл | -> [параметры]");
        writer.WriteLine("  <файл>                файл с сырым HTTP-сообщением; «-» — читать из стандартного ввода");
        writer.WriteLine("  --request             разбирать как запрос (по умолчанию тип определяется автоматически)");
        writer.WriteLine("  --response            разбирать как ответ");
        writer.WriteLine("  --head                ответ на HEAD-запрос (у него нет тела); вместе с --response");
        writer.WriteLine("  --fix-line-endings    заменить одиночные LF на CRLF перед разбором");
        writer.WriteLine("Коды выхода: 0 — успех, 1 — неверные аргументы, 2 — ошибка чтения файла, 3 — ошибка разбора.");
    }
}
