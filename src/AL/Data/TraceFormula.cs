using System.Globalization;

namespace AL.Data;

/// <summary>Что сравнивает формула: измеритель (вписан текстом) либо числовое поле дерева.</summary>
public enum TraceOperandKind
{
    /// <summary>Количество, масса, номинал, объём, длина, площадь – в доле узла, в единице окна «Данные».</summary>
    Measure,

    /// <summary>Стоимость (Ст): параметр 1 – по современной цене, 2 – по исторической; 0 – как в окне «Данные».</summary>
    Cost,

    /// <summary>Отработанное время (Ов): параметр 1 – общая величина, 2 – прирост в операции; 0 – как в окне «Данные».</summary>
    Spent,

    /// <summary>Потребленное время (Пв): параметры – как у Ов.</summary>
    Consumed,

    /// <summary>Трудовой результат (Пв – Ов).</summary>
    Labor,

    /// <summary>Числовое поле дерева («Цена», пользовательские числовые поля) – значение свойства узла.</summary>
    Field,
}

/// <summary>Величина в сравнении формулы (решение пользователя, 18.10.2026).</summary>
public sealed record TraceOperand(string Text, TraceOperandKind Kind, Measure? Measure = null, int Param = 0, CharacteristicKey? Key = null)
{
    /// <summary>
    /// ИМЯ В КАВЫЧКАХ – ИЗМЕРИТЕЛЬ (полным именем либо сокращением; с параметром – «Ст1», «Ов2») ЛИБО ЧИСЛОВОЕ ПОЛЕ ДЕРЕВА
    /// (<paramref name="fields"/>: «Цена» и пользовательские числовые поля). Имя и измерителя, и поля – ошибка.
    /// </summary>
    public static TraceOperand? Resolve(string name, IReadOnlyList<CharacteristicKey>? fields, out string? error)
    {
        error = null;
        var text = name.Trim();
        var measure = MeasureOf(text);
        var field = (fields ?? Array.Empty<CharacteristicKey>())
            .FirstOrDefault(k => string.Equals(k.Name.Trim(), text, StringComparison.CurrentCultureIgnoreCase));
        if (measure is not null && field is not null)
        {
            error = $"«{text}» – имя и измерителя, и поля дерева: переименуйте поле.";
            return null;
        }

        if (measure is not null)
        {
            return measure;
        }

        if (field is not null)
        {
            return new TraceOperand(text, TraceOperandKind.Field, Key: field);
        }

        error = $"В формуле неизвестное имя «{text}»: годятся измерители (Количество – К, Масса – М, Номинал – Н, Объём – О, Длина – Д, "
                + "Площадь – П, Стоимость – Ст, Ст1, Ст2, Отработанное время – Ов, Ов1, Ов2, Потребленное время – Пв, Пв1, Пв2, "
                + "Трудовой результат – Тр) и числовые поля дерева (Цена и пользовательские).";
        return null;
    }

    private static TraceOperand? MeasureOf(string text)
    {
        bool Is(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

        foreach (var m in Measures.All)
        {
            if (Is(text, m.Field) || Is(text, m.Short))
            {
                return new TraceOperand(text, TraceOperandKind.Measure, m);
            }
        }

        // Параметр – цифра в конце («Ст1», «Ов2»); без цифры – как выбрано в окне «Данные».
        var param = 0;
        var core = text;
        if (core.Length > 1 && core[^1] is '1' or '2')
        {
            param = core[^1] - '0';
            core = core[..^1].TrimEnd();
        }

        var kind = core.Replace('ё', 'е').Replace('Ё', 'Е') switch
        {
            var c when Is(c, "Стоимость") || Is(c, "Ст") => TraceOperandKind.Cost,
            var c when Is(c, "Отработанное время") || Is(c, "Ов") => TraceOperandKind.Spent,
            var c when Is(c, "Потребленное время") || Is(c, "Пв") => TraceOperandKind.Consumed,
            var c when param == 0 && (Is(c, "Трудовой результат") || Is(c, "Труд") || Is(c, "Тр")) => TraceOperandKind.Labor,
            _ => (TraceOperandKind?)null,
        };
        return kind is { } k ? new TraceOperand(text, k, Param: param) : null;
    }
}

/// <summary>
/// ФОРМУЛА УСЛОВИЙ «ТРАССИРОВКИ» (решение пользователя, 18.10.2026; вариант «логика фильтра»): условия подокна пронумерованы, а их
/// сочетание вписывается строкой – «(1 или 2) и не 3». Слова – «и», «или», «не» (и английские and, or, not), скобки любой глубины;
/// «и» сильнее «или», «не» – сильнее «и». Каждое условие обязано войти в формулу (иначе оно молча не действовало бы).
/// СРАВНЕНИЯ (решение пользователя, 18.10.2026): «"М" > 5», «"Цена" >= 100» – имя в кавычках, знак (&gt;, &lt;, &gt;=, &lt;=, =, &lt;&gt;,
/// ≥, ≤, ≠) и число; величины нет («[пусто]») – сравнение не выполнено.
/// </summary>
public sealed class TraceFormula
{
    private readonly Func<Func<int, bool>, Func<TraceOperand, double?>?, bool> _eval;

    private TraceFormula(string text, Func<Func<int, bool>, Func<TraceOperand, double?>?, bool> eval, IReadOnlyList<TraceOperand> operands)
    {
        Text = text;
        _eval = eval;
        Operands = operands;
    }

    /// <summary>Формула, как её вписали.</summary>
    public string Text { get; }

    /// <summary>Величины сравнений формулы.</summary>
    public IReadOnlyList<TraceOperand> Operands { get; }

    /// <summary>
    /// Значение формулы: <paramref name="holds"/> – выполнено ли условие с номером (с 1), <paramref name="value"/> – величина сравнения у
    /// узла (null – «[пусто]»).
    /// </summary>
    public bool Eval(Func<int, bool> holds, Func<TraceOperand, double?>? value = null) => _eval(holds, value);

    private enum Kind
    {
        Word,
        Open,
        Close,
        Int,
        Number,
        Name,
        Compare,
    }

    private readonly record struct Tok(Kind Kind, string Text);

    private static bool IsCompare(Tok? t) => t is { Kind: Kind.Compare };

    /// <summary>
    /// Разобрать формулу над <paramref name="count"/> условиями; <paramref name="fields"/> – числовые поля дерева для сравнений. Ошибка –
    /// текст для пользователя, формулы нет.
    /// </summary>
    public static TraceFormula? Parse(string? text, int count, out string? error, IReadOnlyList<CharacteristicKey>? fields = null)
    {
        error = null;
        var tokens = Tokenize(text ?? string.Empty, out error);
        if (error is not null)
        {
            return null;
        }

        if (tokens.Count == 0)
        {
            error = "Впишите формулу: номера условий, соединённые словами «и», «или», «не», и скобки.";
            return null;
        }

        var used = new HashSet<int>();
        var operands = new List<TraceOperand>();
        var pos = 0;
        string? fail = null;

        bool At(Kind kind, string? word = null)
            => pos < tokens.Count && tokens[pos].Kind == kind && (word is null || tokens[pos].Text == word);

        Func<Func<int, bool>, Func<TraceOperand, double?>?, bool>? Or()
        {
            var left = And();
            while (left is not null && At(Kind.Word, "или"))
            {
                pos++;
                var right = And();
                if (right is null)
                {
                    return null;
                }

                var l = left;
                left = (h, v) => l(h, v) || right(h, v);
            }

            return left;
        }

        Func<Func<int, bool>, Func<TraceOperand, double?>?, bool>? And()
        {
            var left = Not();
            while (left is not null && At(Kind.Word, "и"))
            {
                pos++;
                var right = Not();
                if (right is null)
                {
                    return null;
                }

                var l = left;
                left = (h, v) => l(h, v) && right(h, v);
            }

            return left;
        }

        Func<Func<int, bool>, Func<TraceOperand, double?>?, bool>? Not()
        {
            if (At(Kind.Word, "не"))
            {
                pos++;
                var inner = Not();
                return inner is null ? null : (h, v) => !inner(h, v);
            }

            return Atom();
        }

        // Число сравнения: целое, дробное, с минусом.
        static double? NumberOf(Tok t)
            => t.Kind is Kind.Int or Kind.Number
               && double.TryParse(t.Text.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                   CultureInfo.InvariantCulture, out var d)
                ? d
                : null;

        Func<Func<int, bool>, Func<TraceOperand, double?>?, bool>? Comparison(string name, string op, double number)
        {
            var operand = TraceOperand.Resolve(name, fields, out var nameError);
            if (operand is null)
            {
                fail = nameError;
                return null;
            }

            operands.Add(operand);
            return (_, v) => v?.Invoke(operand) is double x && Compare(x, op, number);
        }

        Func<Func<int, bool>, Func<TraceOperand, double?>?, bool>? Atom()
        {
            if (pos >= tokens.Count)
            {
                fail = "Формула оборвана: после слова «и», «или», «не» либо «(» нужен номер условия, сравнение или скобка.";
                return null;
            }

            var t = tokens[pos];
            if (t.Kind == Kind.Open)
            {
                pos++;
                var inner = Or();
                if (inner is null)
                {
                    return null;
                }

                if (!At(Kind.Close))
                {
                    fail = "В формуле не закрыта скобка.";
                    return null;
                }

                pos++;
                return inner;
            }

            // «"Имя" знак число».
            if (t.Kind == Kind.Name)
            {
                if (pos + 1 >= tokens.Count || tokens[pos + 1].Kind != Kind.Compare)
                {
                    fail = $"После «\"{t.Text}\"» нужен знак сравнения (>, <, >=, <=, =, <>) и число.";
                    return null;
                }

                if (pos + 2 >= tokens.Count || NumberOf(tokens[pos + 2]) is not double n)
                {
                    fail = $"После «\"{t.Text}\" {tokens[pos + 1].Text}» нужно число.";
                    return null;
                }

                pos += 3;
                return Comparison(t.Text, tokens[pos - 2].Text, n);
            }

            // «число знак "Имя"» – то же, знак обращён.
            if (t.Kind is Kind.Int or Kind.Number && pos + 1 < tokens.Count && tokens[pos + 1].Kind == Kind.Compare)
            {
                if (pos + 2 >= tokens.Count || tokens[pos + 2].Kind != Kind.Name)
                {
                    fail = $"После «{t.Text} {tokens[pos + 1].Text}» нужно имя в кавычках.";
                    return null;
                }

                pos += 3;
                return Comparison(tokens[pos - 1].Text, Flip(tokens[pos - 2].Text), NumberOf(t)!.Value);
            }

            if (t.Kind == Kind.Int && int.TryParse(t.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var k))
            {
                if (k < 1 || k > count)
                {
                    fail = count == 0
                        ? "Условий нет: формуле не на что ссылаться."
                        : $"В формуле – условие {k}, а условий {count} (номера от 1 до {count}).";
                    return null;
                }

                pos++;
                used.Add(k);
                return (h, _) => h(k);
            }

            fail = t.Kind == Kind.Compare
                ? $"Перед знаком «{t.Text}» нужно имя в кавычках."
                : $"В формуле на месте «{t.Text}» ожидался номер условия, сравнение или скобка.";
            return null;
        }

        var eval = Or();
        if (eval is null)
        {
            error = fail ?? "Ошибка в формуле.";
            return null;
        }

        if (pos < tokens.Count)
        {
            error = tokens[pos].Kind == Kind.Close
                ? "В формуле лишняя закрывающая скобка."
                : $"В формуле лишнее «{tokens[pos].Text}»: между условиями нужно «и» либо «или».";
            return null;
        }

        for (var i = 1; i <= count; i++)
        {
            if (!used.Contains(i))
            {
                error = $"Условие {i} в формулу не вошло: впишите его либо уберите из списка.";
                return null;
            }
        }

        return new TraceFormula(text!.Trim(), eval, operands);
    }

    private static bool Compare(double x, string op, double n)
    {
        const double eps = 1e-9;
        return op switch
        {
            ">" => x > n + eps,
            "<" => x < n - eps,
            ">=" => x >= n - eps,
            "<=" => x <= n + eps,
            "=" => Math.Abs(x - n) <= eps,
            "<>" => Math.Abs(x - n) > eps,
            _ => false,
        };
    }

    private static string Flip(string op) => op switch
    {
        ">" => "<",
        "<" => ">",
        ">=" => "<=",
        "<=" => ">=",
        _ => op,
    };

    /// <summary>Слова и знаки формулы; слова – в нижнем регистре, английские – русскими; знаки сравнения – в виде «>=», «&lt;&gt;».</summary>
    private static List<Tok> Tokenize(string text, out string? error)
    {
        error = null;
        var list = new List<Tok>();
        var i = 0;
        while (i < text.Length)
        {
            var ch = text[i];
            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            if (ch is '(' or ')')
            {
                list.Add(new Tok(ch == '(' ? Kind.Open : Kind.Close, ch.ToString()));
                i++;
                continue;
            }

            // Имя в кавычках: "…" либо «…».
            if (ch is '"' or '«' or '“' or '„')
            {
                var close = ch == '«' ? '»' : ch == '"' ? '"' : '”';
                var end = text.IndexOf(close, i + 1);
                if (end < 0 && ch is '“' or '„')
                {
                    end = text.IndexOf('"', i + 1);
                }

                if (end < 0)
                {
                    error = "В формуле не закрыта кавычка.";
                    return list;
                }

                var name = text[(i + 1)..end].Trim();
                if (name.Length == 0)
                {
                    error = "В формуле пустые кавычки: впишите имя измерителя либо поля.";
                    return list;
                }

                list.Add(new Tok(Kind.Name, name));
                i = end + 1;
                continue;
            }

            if (ch is '>' or '<' or '=' or '≥' or '≤' or '≠')
            {
                var op = ch switch { '≥' => ">=", '≤' => "<=", '≠' => "<>", _ => ch.ToString() };
                i++;
                if (ch is '>' or '<' && i < text.Length && text[i] == '=')
                {
                    op += "=";
                    i++;
                }
                else if (ch == '<' && i < text.Length && text[i] == '>')
                {
                    op = "<>";
                    i++;
                }

                list.Add(new Tok(Kind.Compare, op));
                continue;
            }

            var start = i;
            if (char.IsDigit(ch) || ch is '-' or '−' && i + 1 < text.Length && char.IsDigit(text[i + 1]))
            {
                i++;
                while (i < text.Length && char.IsDigit(text[i]))
                {
                    i++;
                }

                var isInt = ch != '-' && ch != '−';
                if (i + 1 < text.Length && text[i] is ',' or '.' && char.IsDigit(text[i + 1]))
                {
                    isInt = false;
                    i++;
                    while (i < text.Length && char.IsDigit(text[i]))
                    {
                        i++;
                    }
                }

                list.Add(new Tok(isInt ? Kind.Int : Kind.Number, text[start..i].Replace('−', '-')));
                continue;
            }

            if (char.IsLetter(ch))
            {
                while (i < text.Length && char.IsLetter(text[i]))
                {
                    i++;
                }

                var word = text[start..i].ToLower(CultureInfo.CurrentCulture);
                list.Add(new Tok(Kind.Word, word switch { "and" => "и", "or" => "или", "not" => "не", _ => word }));
                continue;
            }

            error = $"В формуле недопустимый знак «{ch}»: годятся номера условий, слова «и», «или», «не», скобки, имена в кавычках, "
                    + "знаки сравнения и числа.";
            return list;
        }

        return list;
    }

    /// <summary>Номер условия: целое, не стоящее рядом со знаком сравнения (там – число сравнения).</summary>
    private static bool IsConditionNumber(List<Tok> tokens, int i)
        => tokens[i].Kind == Kind.Int
           && !(i > 0 && IsCompare(tokens[i - 1]))
           && !(i + 1 < tokens.Count && IsCompare(tokens[i + 1]));

    /// <summary>
    /// УСЛОВИЕ <paramref name="n"/> УБРАНО ИЗ СПИСКА (замечание пользователя, 18.10.2026: формула оставалась прежней): его номер уходит из
    /// формулы вместе с «не» перед ним и соседней связкой («и»/«или» – перед ним, у первого – после), опустевшие скобки снимаются, номера
    /// выше – на единицу меньше. Числа сравнений не трогаются. Формулу с недопустимым знаком не трогаем – её разберёт проверка.
    /// </summary>
    public static string RemoveNumber(string formula, int n)
    {
        var tokens = Tokenize(formula ?? string.Empty, out var error);
        if (error is not null)
        {
            return formula ?? string.Empty;
        }

        static bool IsOp(Tok t) => t.Kind == Kind.Word && t.Text is "и" or "или";
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IsConditionNumber(tokens, i) || tokens[i].Text != n.ToString(CultureInfo.InvariantCulture))
            {
                continue;
            }

            var start = i;
            while (start > 0 && tokens[start - 1] is { Kind: Kind.Word, Text: "не" })
            {
                start--;
            }

            tokens.RemoveRange(start, i - start + 1);
            if (start > 0 && IsOp(tokens[start - 1]))
            {
                tokens.RemoveAt(start - 1);
            }
            else if (start < tokens.Count && IsOp(tokens[start]))
            {
                tokens.RemoveAt(start);
            }

            i = start - 1;
        }

        // Уборка: пустые скобки, связка у скобки либо по краям, две связки подряд.
        for (var changed = true; changed;)
        {
            changed = false;
            for (var i = 0; i < tokens.Count && !changed; i++)
            {
                Tok? prev = i > 0 ? tokens[i - 1] : null;
                Tok? next = i + 1 < tokens.Count ? tokens[i + 1] : null;
                if (tokens[i].Kind == Kind.Open && next is { Kind: Kind.Close })
                {
                    tokens.RemoveRange(i, 2);
                    changed = true;
                }
                else if (tokens[i].Kind == Kind.Open && i + 2 < tokens.Count && tokens[i + 2].Kind == Kind.Close && next is { Kind: Kind.Int })
                {
                    // «(1)» – скобки вокруг одного номера лишние.
                    tokens.RemoveAt(i + 2);
                    tokens.RemoveAt(i);
                    changed = true;
                }
                else if (IsOp(tokens[i]) && (prev is null or { Kind: Kind.Open } || next is null or { Kind: Kind.Close } || IsOp(next.Value)))
                {
                    tokens.RemoveAt(i);
                    changed = true;
                }
                else if (tokens[i] is { Kind: Kind.Word, Text: "не" } && next is null or { Kind: Kind.Close })
                {
                    tokens.RemoveAt(i);
                    changed = true;
                }
            }
        }

        var parts = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            parts.Add(t.Kind == Kind.Name ? "\"" + t.Text + "\""
                : IsConditionNumber(tokens, i) && int.TryParse(t.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var k) && k > n
                    ? (k - 1).ToString(CultureInfo.InvariantCulture)
                    : t.Text);
        }

        return string.Join(" ", parts).Replace("( ", "(").Replace(" )", ")");
    }

    /// <summary>
    /// Формула нынешних групп (при включении галочки, 18.10.2026): группы «и» – в скобках, между ними «или»; «не» условия остаётся у
    /// самого условия. Номера – порядком в списке.
    /// </summary>
    public static string FromGroups(IReadOnlyList<int> groups)
    {
        var parts = new List<string>();
        var byGroup = new List<(int Group, List<int> Numbers)>();
        for (var i = 0; i < groups.Count; i++)
        {
            var g = byGroup.FindIndex(x => x.Group == groups[i]);
            if (g < 0)
            {
                byGroup.Add((groups[i], new List<int> { i + 1 }));
            }
            else
            {
                byGroup[g].Numbers.Add(i + 1);
            }
        }

        foreach (var (_, numbers) in byGroup)
        {
            var and = string.Join(" и ", numbers);
            parts.Add(numbers.Count > 1 && byGroup.Count > 1 ? "(" + and + ")" : and);
        }

        return string.Join(" или ", parts);
    }
}
