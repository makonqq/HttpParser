# Парсер HTTP-сообщений (C# / .NET 8)

Библиотека и консольная утилита для разбора «сырых» HTTP/1.x-сообщений (запросов и ответов) по RFC 9112:
стартовая строка, заголовки (в том числе повторяющиеся), тело с определением длины по `Content-Length`
или по фреймингу `Transfer-Encoding: chunked`. На некорректном вводе парсер не падает, а возвращает ошибку
с кодом, понятным сообщением и позицией в байтах.

## Структура репозитория

```
HttpMessageParser.sln
src/
  HttpParser/                 библиотека
    HttpMessageParser.cs      точка входа: Parse / ParseRequest / ParseResponse, вся логика разбора
    HttpMessage.cs            модели: HttpMessage → HttpRequest, HttpResponse; BodyFraming
    HttpHeaders.cs            коллекция заголовков с поиском без учёта регистра
    HttpParseResult.cs        результат разбора, HttpParseError, HttpParseErrorCode
    Internal/ByteReader.cs    курсор по байтам: чтение строк до CRLF, чтение N байт
    Internal/HttpParseException.cs  внутреннее исключение (наружу не выходит)
  HttpParser.Cli/             консольная утилита поверх библиотеки
tests/
  HttpParser.Tests/           юнит-тесты xUnit
samples/                      примеры сообщений (с CRLF) для утилиты
```

## Архитектура

```
 байты ──► ByteReader ──► HttpMessageParser ──────────────────────────► HttpParseResult<T>
            (строки до CRLF,   1. стартовая строка → запрос или ответ       IsSuccess
             N байт)           2. заголовки → HttpHeaders                   Message (HttpRequest/HttpResponse)
                               3. длина тела → Content-Length / chunked /   Error (код, сообщение, позиция)
                                  до конца данных / тела нет                BytesConsumed
```

- **Работа с байтами, а не со строками.** Вход — `byte[]` (есть перегрузки для `string`, она кодируется в UTF-8).
  `Content-Length` и размеры чанков считаются в байтах, поэтому тело с кириллицей или двоичными данными
  разбирается правильно. Тело возвращается как `byte[]`, а `GetBodyAsString()` декодирует его в текст.
- **Тип сообщения.** Если первая строка начинается с `HTTP/`, это ответ, иначе запрос.
  Можно явно вызвать `ParseRequest` или `ParseResponse`.
- **Заголовки** хранятся списком в исходном порядке и с исходным регистром имён, повторы не склеиваются.
  Поиск по имени (`GetFirstValue`, `GetValues`, `Contains`) не учитывает регистр.
  `GetCombinedValue` склеивает повторы через «, », но для `Set-Cookie` нужно использовать `GetValues`.
- **Ошибки.** Внутри разбора при ошибке бросается приватное `HttpParseException`: так проще выйти из любой глубины.
  Единственное место перехвата — метод `Run`, который превращает исключение в `HttpParseResult` с `Error`.
  Публичные методы исключений не бросают, даже если на вход передан `null`.
- **Модель «результат вместо исключения»**: `result.IsSuccess`, затем `result.Message` или `result.Error`.

### Как определяется длина тела (RFC 9112, §6.3)

Правила проверяются по порядку, срабатывает первое подходящее:

1. Ответ на HEAD-запрос (`ParseResponse(..., isResponseToHeadRequest: true)`) и ответы `1xx`, `204`, `304` —
   **тела нет**, даже если указан `Content-Length`.
2. Есть `Transfer-Encoding`:
   - одновременно с ним указан `Content-Length` — **ошибка**, потому что длина неоднозначна (защита от HTTP request smuggling);
   - последнее кодирование `chunked` (регистр не важен, например `chunked` или `gzip, chunked`) — тело **собирается из чанков**;
   - `chunked` указан не последним или дважды — ошибка;
   - другое кодирование в запросе — ошибка, в ответе тело читается до конца данных.
3. Есть `Content-Length` — читается ровно столько байт. Повторы одного и того же значения (`5, 5` или два
   заголовка `5`) допустимы, разные значения дают ошибку. Если данных меньше, чем заявлено, это ошибка.
4. Длина не указана: у запроса **тела нет**, у ответа тело — **всё до конца данных**.

Формат chunked: `размер-в-hex[;расширения]CRLF данные CRLF … 0CRLF [трейлеры] CRLF`.
Расширения чанков пропускаются, трейлеры разбираются как заголовки и доступны в `message.Trailers`.
Распаковка `gzip` и других кодирований не выполняется: снимается только chunked-фрейминг.

`BytesConsumed` — сколько байт заняло сообщение. Если после него остались данные (например, второе сообщение
в том же соединении), они не считаются ошибкой.

### Что считается ошибкой

| Код | Пример |
|---|---|
| `EmptyInput` | пустой ввод, `null`, только пустые строки |
| `InvalidLineEnding` | одиночный `\n` или `\r` вместо `\r\n` |
| `InvalidStartLine`, `InvalidMethod`, `InvalidRequestTarget`, `InvalidVersion`, `InvalidStatusCode` | `GET /`, двойной пробел, `HTTP/1.x`, код `2x0` |
| `IncompleteHeaders` | нет пустой строки, завершающей заголовки |
| `InvalidHeader` | нет двоеточия, пробел перед двоеточием, пустое имя, управляющие символы в значении |
| `ObsoleteLineFolding` | перенос значения заголовка на следующую строку (запрещён RFC 9112) |
| `InvalidContentLength`, `ConflictingContentLength` | `Content-Length: abc`, `-1`, разные значения |
| `ContentLengthWithTransferEncoding`, `UnsupportedTransferEncoding` | оба заголовка сразу; `gzip` без `chunked` в запросе |
| `InvalidChunkSize`, `InvalidChunk` | размер не hex или слишком большой; после данных чанка нет CRLF |
| `IncompleteBody` | данных меньше, чем заявлено; нет последнего чанка |

## Использование библиотеки

```csharp
using HttpParser;

var result = HttpMessageParser.Parse(File.ReadAllBytes("message.http"));

if (!result.IsSuccess)
{
    Console.WriteLine($"{result.Error.Code} на позиции {result.Error.Position}: {result.Error.Message}");
    return;
}

if (result.Message is HttpRequest request)
{
    Console.WriteLine($"{request.Method} {request.Target}");
    Console.WriteLine(request.Headers.GetFirstValue("host"));      // регистр имени не важен
}

Console.WriteLine(result.Message.GetBodyAsString());
```

## Требования

[.NET SDK 8.0](https://dotnet.microsoft.com/download) или новее (`dotnet --version`).
При первой сборке нужен интернет: будут скачаны пакеты xUnit.

## Сборка и запуск тестов

Все команды выполняются из корня репозитория, где лежит `HttpMessageParser.sln`.

```bash
dotnet build                 # собрать библиотеку, утилиту и тесты
dotnet test                  # запустить все тесты
```

Полезные варианты:

```bash
dotnet test --logger "console;verbosity=detailed"            # список всех тестов с результатами
dotnet test --filter "FullyQualifiedName~ChunkedTests"       # только один класс тестов
dotnet test --filter "FullyQualifiedName~MalformedInputTests.BrokenChunkedBody"
```

В Visual Studio или Rider откройте `HttpMessageParser.sln` и запустите тесты через Test Explorer.

### Что покрыто тестами

| Класс | Что проверяет |
|---|---|
| `StartLineTests` | строка запроса и статусная строка, пустое пояснение, автоопределение типа, пустые строки в начале |
| `HeaderTests` | **регистр имён заголовков** (поиск, `Content-Length` и `Transfer-Encoding` в любом регистре), повторяющиеся заголовки, пробелы вокруг значения, пустое значение, двоеточие в значении |
| `BodyLengthTests` | **пустое тело** (без заголовков длины, `Content-Length: 0`, 1xx/204/304, ответ на HEAD), точное чтение по `Content-Length`, длина в байтах (UTF-8), двоичное тело, чтение до конца данных |
| `ChunkedTests` | **несколько чанков**, hex в любом регистре, расширения чанков, CRLF внутри данных, трейлеры, `gzip, chunked` |
| `MalformedInputTests` | **битый ввод**: 45 случаев некорректной стартовой строки, заголовков, длины и chunked с проверкой кода ошибки и позиции |
| `RobustnessTests` | каждый обрезанный префикс корректного сообщения даёт ошибку, а не исключение; тысячи случайных и «почти HTTP» входов не роняют парсер |

## Консольная утилита

```bash
dotnet run --project src/HttpParser.Cli -- samples/response-chunked.http
dotnet run --project src/HttpParser.Cli -- samples/broken-cl-and-te.http     # пример ошибки
dotnet run --project src/HttpParser.Cli -- --help
```

Параметры: `--request` и `--response` задают тип сообщения явно, `--head` означает ответ на HEAD,
`--fix-line-endings` заменяет одиночные LF на CRLF (для файлов, сохранённых с Unix-переводами строк),
вместо имени файла можно указать `-`, тогда сообщение читается из стандартного ввода.
Коды выхода: 0 — успех, 1 — неверные аргументы, 2 — ошибка чтения файла, 3 — ошибка разбора.

Пример вывода для `samples/response-chunked.http`:

```
Тип:      ответ
Статус:   200
Пояснение: OK
Версия:   HTTP/1.1

Заголовки (4):
  Content-Type: text/plain; charset=utf-8
  Set-Cookie: session=abc123
  Set-Cookie: theme=dark
  Transfer-Encoding: chunked

Тело: 23 байт, длина определена: по фреймингу chunked
----- начало тела -----
Wikipedia in

chunks.
----- конец тела -----

Трейлеры (1):
  X-Checksum: 42
```

