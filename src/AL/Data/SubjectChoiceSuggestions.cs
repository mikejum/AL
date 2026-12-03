namespace AL.Data;

/// <summary>Замкнутый список субъектов для ссылочных свойств операций и фаз.</summary>
public sealed class SubjectChoiceSuggestions : List<string>
{
    public SubjectChoiceSuggestions(IEnumerable<string> names)
        : base(new[] { string.Empty }.Concat(names.Where(n => n.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))) { }
}
