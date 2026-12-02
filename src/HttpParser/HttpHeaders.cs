using System.Collections;

namespace HttpParser;

/// <summary>Одна строка заголовка: имя (в исходном регистре) и значение без окружающих пробелов.</summary>
public sealed record HttpHeader(string Name, string Value);

/// <summary>
/// Коллекция заголовков (или трейлеров) в порядке появления в сообщении.
/// Повторяющиеся имена сохраняются отдельными записями. Поиск по имени — без учёта регистра.
/// </summary>
public sealed class HttpHeaders : IReadOnlyList<HttpHeader>
{
    private readonly List<HttpHeader> _fields = new();

    public int Count => _fields.Count;

    public HttpHeader this[int index] => _fields[index];

    internal void Add(string name, string value) => _fields.Add(new HttpHeader(name, value));

    /// <summary>Есть ли хотя бы один заголовок с таким именем.</summary>
    public bool Contains(string name) => _fields.Exists(f => NameEquals(f.Name, name));

    /// <summary>Все значения заголовка в порядке появления (пустой список, если заголовка нет).</summary>
    public IReadOnlyList<string> GetValues(string name) =>
        _fields.Where(f => NameEquals(f.Name, name)).Select(f => f.Value).ToList();

    /// <summary>Значение первого заголовка с таким именем или null.</summary>
    public string? GetFirstValue(string name) => _fields.Find(f => NameEquals(f.Name, name))?.Value;

    /// <summary>
    /// Все значения, объединённые через «, » (так их можно объединять по RFC 9110),
    /// или null, если заголовка нет. Не подходит для Set-Cookie — для него используйте GetValues.
    /// </summary>
    public string? GetCombinedValue(string name)
    {
        IReadOnlyList<string> values = GetValues(name);
        return values.Count == 0 ? null : string.Join(", ", values);
    }

    public IEnumerator<HttpHeader> GetEnumerator() => _fields.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static bool NameEquals(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
