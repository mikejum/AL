using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

/// <summary>Операторы и вход в Систему (см. <see cref="Operators"/>; решения пользователя, 24.10.2026).</summary>
public sealed partial class AccessReferenceRepository
{
    private static string OT => Q(Operators.Table);

    private bool _operatorSchemaChecked;

    /// <summary>
    /// «Операторы» и поля «Оператор» заводятся при открытии, если их нет: эталон их несёт (24.10.2026), а рабочие базы, заведённые
    /// раньше, – нет (как «Шаблоны», 22.10.2026). Описания полей – только в эталоне.
    /// </summary>
    private void EnsureOperatorSchema()
    {
        if (_operatorSchemaChecked)
        {
            return;
        }

        _operatorSchemaChecked = true;
        try
        {
            bool table, objects, archive;
            using (var conn = new OleDbConnection(ConnectionString))
            {
                conn.Open();
                var objectCols = ColumnNamesOf(conn, ObjectStorage.Table).ToList();
                if (objectCols.Count == 0)
                {
                    _operatorSchemaChecked = false;   // базы ещё нет
                    return;
                }

                table = ColumnNamesOf(conn, Operators.Table).Any();
                objects = objectCols.Contains(Operators.Column, StringComparer.OrdinalIgnoreCase);
                archive = ColumnNamesOf(conn, PriceCatalog.Archive).Contains(Operators.Column, StringComparer.OrdinalIgnoreCase);
            }

            if (!table)
            {
                ExecuteDdl($"CREATE TABLE {OT} ({Q(Operators.Id)} COUNTER CONSTRAINT [pk_Операторы] PRIMARY KEY, "
                    + $"{Q(Operators.Login)} TEXT(255), {Q(Operators.Password)} TEXT(255))");
                ExecuteDdl($"CREATE UNIQUE INDEX {Q("ix_" + Operators.Login)} ON {OT} ({Q(Operators.Login)})");
            }

            foreach (var (has, t) in new[] { (objects, ObjectStorage.Table), (archive, PriceCatalog.Archive) })
            {
                if (!has)
                {
                    ExecuteDdl($"ALTER TABLE {Q(t)} ADD COLUMN {Q(Operators.Column)} LONG");
                    ExecuteDdl($"CREATE INDEX {Q("ix_" + Operators.Column)} ON {Q(t)} ({Q(Operators.Column)})");
                }
            }

            if (!table || !objects || !archive)
            {
                DebugLog.Write("операторы: схема дополнена (таблица «Операторы», поля «Оператор»)");
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"операторы: схема не дополнена – {ex.Message}");
        }
    }

    /// <summary>Зарегистрированные операторы в порядке регистрации.</summary>
    public IReadOnlyList<OperatorInfo> GetOperators()
    {
        var list = new List<OperatorInfo>();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"SELECT {Q(Operators.Id)}, {Q(Operators.Login)} FROM {OT} ORDER BY {Q(Operators.Id)}", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new OperatorInfo(Convert.ToInt32(r[0]), r[1] is null or DBNull ? string.Empty : r[1].ToString()!.Trim()));
        }

        return list;
    }

    /// <summary>Логины операторов (словарь ветви «Операторы»).</summary>
    public IReadOnlyList<string> GetOperatorLogins() => GetOperators().Select(o => o.Login).Where(l => l.Length > 0).ToList();

    /// <summary>Оператор с этим логином (без учёта регистра) либо null.</summary>
    public OperatorInfo? FindOperator(string login)
    {
        var needle = (login ?? string.Empty).Trim();
        return GetOperators().FirstOrDefault(o => string.Equals(o.Login, needle, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Вход: оператор, если логин есть и пароль подходит; иначе null.</summary>
    public OperatorInfo? CheckOperator(string login, string password)
    {
        if (FindOperator(login) is not { } op)
        {
            Operators.LogFailedLogin(login, "оператор не найден");
            return null;
        }

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"SELECT {Q(Operators.Password)} FROM {OT} WHERE {Q(Operators.Id)} = {op.Id}", conn);
        if (Operators.Verify(password, cmd.ExecuteScalar() as string, out var validRecord))
        {
            return op;
        }

        Operators.LogFailedLogin(login, validRecord ? "пароль не совпал" : "запись пароля отсутствует или повреждена");
        return null;
    }

    /// <summary>Зарегистрировать оператора. Логин занят – исключение.</summary>
    public OperatorInfo RegisterOperator(string login, string password)
    {
        var name = (login ?? string.Empty).Trim();
        if (name.Length == 0 || name.Length > Operators.MaxLogin)
        {
            throw new InvalidOperationException("Логин – от 1 до 255 знаков.");
        }

        if (FindOperator(name) is not null)
        {
            throw new InvalidOperationException($"Логин «{name}» уже зарегистрирован.");
        }

        using var conn = OpenConnection();
        using (var ins = new OleDbCommand($"INSERT INTO {OT} ({Q(Operators.Login)}, {Q(Operators.Password)}) VALUES (?, ?)", conn))
        {
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = Operators.Hash(password);
            ins.ExecuteNonQuery();
        }

        using var id = new OleDbCommand("SELECT @@IDENTITY", conn);
        return new OperatorInfo(Convert.ToInt32(id.ExecuteScalar()), name);
    }

    /// <summary>Отпечаток данных всех таблиц базы (см. <see cref="DbFingerprint"/>).</summary>
    public DbFingerprint ComputeFingerprint()
    {
        var result = new DbFingerprint();
        using var conn = new System.Data.OleDb.OleDbConnection(ConnectionString);
        conn.Open();
        var tables = new List<string>();
        foreach (System.Data.DataRow r in conn.GetSchema("Tables").Rows)
        {
            if (string.Equals(r["TABLE_TYPE"]?.ToString(), "TABLE", StringComparison.OrdinalIgnoreCase)
                && r["TABLE_NAME"]?.ToString() is { Length: > 0 } name)
            {
                tables.Add(name);
            }
        }

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var text = new System.Text.StringBuilder();
        foreach (var table in tables)
        {
            var fp = new TableFingerprint();
            using (var cmd = new System.Data.OleDb.OleDbCommand($"SELECT * FROM {Q(table)}", conn))
            using (var r = cmd.ExecuteReader())
            {
                var order = Enumerable.Range(0, r.FieldCount).OrderBy(i => r.GetName(i), StringComparer.OrdinalIgnoreCase).ToArray();
                while (r.Read())
                {
                    text.Clear();
                    foreach (var i in order)
                    {
                        if (r.IsDBNull(i))
                        {
                            continue;
                        }

                        var v = r.GetValue(i);
                        text.Append(r.GetName(i)).Append('\u0001').Append(v switch
                        {
                            DateTime d => d.ToString("o", inv),
                            double x => x.ToString("R", inv),
                            float x => x.ToString("R", inv),
                            byte[] b => Convert.ToBase64String(b),
                            IFormattable f => f.ToString(null, inv),
                            _ => v.ToString(),
                        }).Append('\u0002');
                    }

                    if (text.Length == 0)
                    {
                        continue;   // пустая строка – как будто её нет (пустые значения не учитываются)
                    }

                    var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString()));
                    fp.Count++;
                    fp.Sum = unchecked(fp.Sum + BitConverter.ToUInt64(hash, 0));
                    fp.Xor ^= BitConverter.ToUInt64(hash, 8);
                }
            }

            if (fp.Count > 0)
            {
                result.Tables[table] = fp;   // пустая таблица отпечатка не меняет
            }
        }

        return result;
    }

    /// <summary>Логины операторов, записавших объекты (объект → логин; без оператора – пусто).</summary>
    private static Dictionary<int, string> ReadObjectOperators(OleDbConnection conn, IEnumerable<int> objectIds)
    {
        var result = new Dictionary<int, string>();
        foreach (var chunk in objectIds.Distinct().Chunk(500))
        {
            using var cmd = new OleDbCommand(
                $"SELECT o.[ID], op.{Q(Operators.Login)} FROM [Объекты] AS o INNER JOIN {OT} AS op ON o.{Q(Operators.Column)} = op.{Q(Operators.Id)} "
                + $"WHERE o.[ID] IN ({string.Join(",", chunk)})", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[1] is not (null or DBNull))
                {
                    result[Convert.ToInt32(r[0])] = r[1].ToString()!.Trim();
                }
            }
        }

        foreach (var id in objectIds)
        {
            result.TryAdd(id, string.Empty);   // записан без оператора – пусто (и отмечено прочитанным)
        }

        return result;
    }
}
