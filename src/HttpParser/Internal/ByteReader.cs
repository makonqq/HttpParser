using System.Text;

namespace HttpParser.Internal;

/// <summary>Курсор по массиву байт с чтением строк, завершённых строго CRLF.</summary>
internal sealed class ByteReader
{
    private const byte Cr = (byte)'\r';
    private const byte Lf = (byte)'\n';

    private readonly byte[] _data;

    public ByteReader(byte[] data) => _data = data;

    public int Position { get; private set; }

    public int Remaining => _data.Length - Position;

    public bool IsAtEnd => Position >= _data.Length;

    public bool StartsWith(ReadOnlySpan<byte> prefix) => _data.AsSpan(Position).StartsWith(prefix);

    /// <summary>Пропускает пустые строки (CRLF) — допустимы перед строкой запроса.</summary>
    public void SkipEmptyLines()
    {
        while (Remaining >= 2 && _data[Position] == Cr && _data[Position + 1] == Lf)
        {
            Position += 2;
        }
    }

    /// <summary>
    /// Читает строку до CRLF и возвращает её без CRLF (байты → символы 1:1, Latin-1).
    /// Возвращает null, если перевода строки нет (данные оборваны) — позиция не меняется.
    /// Бросает HttpParseException на одиночном LF или одиночном CR внутри строки.
    /// </summary>
    public string? ReadLine()
    {
        int start = Position;
        int lf = Array.IndexOf(_data, Lf, start);
        if (lf < 0)
        {
            return null;
        }

        if (lf == start || _data[lf - 1] != Cr)
        {
            throw new HttpParseException(HttpParseErrorCode.InvalidLineEnding,
                "Строка завершается одиночным LF, а по протоколу нужен CRLF (\\r\\n).", lf);
        }

        int contentLength = lf - 1 - start;
        int strayCr = Array.IndexOf(_data, Cr, start, contentLength);
        if (strayCr >= 0)
        {
            throw new HttpParseException(HttpParseErrorCode.InvalidLineEnding,
                "Одиночный символ CR (\\r) внутри строки.", strayCr);
        }

        Position = lf + 1;
        return Encoding.Latin1.GetString(_data, start, contentLength);
    }

    /// <summary>Читает ровно count байт. Вызывающий обязан проверить, что count ≤ Remaining.</summary>
    public byte[] ReadBytes(int count)
    {
        byte[] result = _data.AsSpan(Position, count).ToArray();
        Position += count;
        return result;
    }

    public byte[] ReadToEnd() => ReadBytes(Remaining);

    /// <summary>Если дальше идёт CRLF — пропускает его и возвращает true.</summary>
    public bool TryReadCrlf()
    {
        if (Remaining >= 2 && _data[Position] == Cr && _data[Position + 1] == Lf)
        {
            Position += 2;
            return true;
        }

        return false;
    }
}
