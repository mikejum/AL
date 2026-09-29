using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;

namespace AL.Data;

/// <summary>
/// СИНОНИМЫ ЗНАЧЕНИЙ ПОЛЕЙ (решение пользователя, 06.09.2026). У любого значения любого поля,
/// показанного в дереве справочников «Словарём» («Название» объекта, «Сорт», «Имя» субъекта,
/// поля операции и фаз), может быть список синонимов. Служат двум делам:
///   а) сокращённая запись при вводе: человек пишет синоним, Система ставит основное значение;
///   б) автозамена в присланном от контрагента: у него вещь может называться иначе.
/// Совпадение — ЦЕЛИКОМ, БЕЗ УЧЁТА РЕГИСТРА (решение пользователя).
///
/// Одна таблица «Синонимы»: поле, основное значение, синоним. Ключ — ИМЯ ПОЛЯ: имена полей во
/// всех справочниках уникальны (это проверяется при заведении поля). При переименовании поля
/// ключи переписываются (<see cref="RenameSynonymsField"/>), при удалении — удаляются, при
/// переименовании основного значения синонимы переносятся на новое
/// (<see cref="RenameSynonymsValue"/>). Таблица заводится при первом обращении — тем же
/// порядком, что реестр словарей.
///
/// Чтение для автозамены идёт через кэш <c>SynonymBook</c> (Services): он спрашивает
/// <see cref="GetAllSynonyms"/> один раз и сбрасывается при каждой правке.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private const string SynonymsTable = "Синонимы";
    private const string SynField = "Поле";
    private const string SynValue = "Значение";
    private const string SynText = "Синоним";

    /// <summary>Гарантировать таблицу синонимов (создаётся при первом обращении).</summary>
    private void EnsureSynonymsTable()
    {
        try
        {
            var tables = GetTableNames();
            if (!tables.Any(t => string.Equals(t, SynonymsTable, StringComparison.OrdinalIgnoreCase)))
            {
                ExecuteDdl($"CREATE TABLE {Q(SynonymsTable)} ([ID] AUTOINCREMENT PRIMARY KEY, "
                           + $"{Q(SynField)} TEXT(255), {Q(SynValue)} TEXT(255), {Q(SynText)} TEXT(255))");
            }
        }
        catch
        {
            // не удалось создать — синонимы просто не будут работать; не критично
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<SynonymRow> GetAllSynonyms()
    {
        EnsureSynonymsTable();
        var list = new List<SynonymRow>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(SynField)}, {Q(SynValue)}, {Q(SynText)} FROM {Q(SynonymsTable)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(Row(r));
            }
        }
        catch
        {
            // таблицы нет — синонимов нет
        }

        return list;
    }

    /// <inheritdoc />
    public IReadOnlyList<SynonymRow> GetSynonyms(string field, string value)
    {
        var f = (field ?? string.Empty).Trim();
        var v = (value ?? string.Empty).Trim();
        if (f.Length == 0 || v.Length == 0)
        {
            return Array.Empty<SynonymRow>();
        }

        EnsureSynonymsTable();
        var list = new List<SynonymRow>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(SynField)}, {Q(SynValue)}, {Q(SynText)} FROM {Q(SynonymsTable)} "
                + $"WHERE {Q(SynField)} = ? AND {Q(SynValue)} = ? ORDER BY {Q(SynText)}", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = v;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(Row(r));
            }
        }
        catch
        {
            // таблицы нет — синонимов нет
        }

        // Access сравнивает текст без учёта регистра, но «Значение» должно совпасть целиком —
        // отсеиваем чужие на всякий случай (пробелы по краям уже обрезаны при записи).
        return list.Where(s => string.Equals(s.Value, v, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    /// <inheritdoc />
    public int AddSynonym(string field, string value, string synonym)
    {
        var f = (field ?? string.Empty).Trim();
        var v = (value ?? string.Empty).Trim();
        var s = (synonym ?? string.Empty).Trim();
        CheckSynonym(f, v, s, exceptId: 0);

        EnsureSynonymsTable();
        using var conn = OpenConnection();
        using (var ins = new OleDbCommand(
                   $"INSERT INTO {Q(SynonymsTable)} ({Q(SynField)}, {Q(SynValue)}, {Q(SynText)}) VALUES (?, ?, ?)", conn))
        {
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = v;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = s;
            ins.ExecuteNonQuery();
        }

        using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn);
        return Convert.ToInt32(idCmd.ExecuteScalar());
    }

    /// <inheritdoc />
    public void UpdateSynonym(int id, string synonym)
    {
        var s = (synonym ?? string.Empty).Trim();
        var current = GetAllSynonyms().FirstOrDefault(x => x.Id == id)
                      ?? throw new InvalidOperationException("Синоним не найден – список устарел.");
        CheckSynonym(current.Field, current.Value, s, exceptId: id);

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(SynonymsTable)} SET {Q(SynText)} = ? WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = s;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public void DeleteSynonym(int id)
    {
        EnsureSynonymsTable();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"DELETE FROM {Q(SynonymsTable)} WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public void RenameSynonymsField(string oldField, string newField)
    {
        var o = (oldField ?? string.Empty).Trim();
        var n = (newField ?? string.Empty).Trim();
        if (o.Length == 0 || n.Length == 0 || string.Equals(o, n, StringComparison.Ordinal))
        {
            return;
        }

        EnsureSynonymsTable();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"UPDATE {Q(SynonymsTable)} SET {Q(SynField)} = ? WHERE {Q(SynField)} = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = o;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // не критично
        }
    }

    /// <inheritdoc />
    public void DropSynonymsOfField(string field)
    {
        var f = (field ?? string.Empty).Trim();
        if (f.Length == 0)
        {
            return;
        }

        EnsureSynonymsTable();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand($"DELETE FROM {Q(SynonymsTable)} WHERE {Q(SynField)} = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // не критично
        }
    }

    /// <inheritdoc />
    public void RenameSynonymsValue(string field, string oldValue, string newValue)
    {
        var f = (field ?? string.Empty).Trim();
        var o = (oldValue ?? string.Empty).Trim();
        var n = (newValue ?? string.Empty).Trim();
        if (f.Length == 0 || o.Length == 0 || n.Length == 0 || string.Equals(o, n, StringComparison.Ordinal))
        {
            return;
        }

        EnsureSynonymsTable();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"UPDATE {Q(SynonymsTable)} SET {Q(SynValue)} = ? WHERE {Q(SynField)} = ? AND {Q(SynValue)} = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = o;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // не критично
        }
    }

    /// <summary>
    /// ПРОВЕРКИ ПЕРЕД ЗАПИСЬЮ: синоним не пуст, не равен своему значению и не занят в этом поле
    /// другим значением (у двух значений одного поля один синоним быть не может — автозамене
    /// было бы не из чего выбирать). Совпадение с основным значением другого ПОЛЯ допустимо:
    /// поля разные (решение пользователя).
    /// </summary>
    private void CheckSynonym(string field, string value, string synonym, int exceptId)
    {
        if (field.Length == 0 || value.Length == 0)
        {
            throw new InvalidOperationException("Не выбрано значение словаря.");
        }

        if (synonym.Length == 0)
        {
            throw new InvalidOperationException("Впишите синоним.");
        }

        if (string.Equals(synonym, value, StringComparison.CurrentCultureIgnoreCase))
        {
            throw new InvalidOperationException("Синоним совпадает с самим значением.");
        }

        var taken = GetAllSynonyms().FirstOrDefault(x => x.Id != exceptId
            && string.Equals(x.Field, field, StringComparison.CurrentCultureIgnoreCase)
            && string.Equals(x.Synonym, synonym, StringComparison.CurrentCultureIgnoreCase));
        if (taken is not null)
        {
            throw new InvalidOperationException(string.Equals(taken.Value, value, StringComparison.CurrentCultureIgnoreCase)
                ? $"Синоним «{synonym}» у этого значения уже есть."
                : $"«{synonym}» – уже синоним значения «{taken.Value}» поля «{field}».");
        }
    }

    private static SynonymRow Row(OleDbDataReader r) => new(
        Convert.ToInt32(r["ID"]),
        r[SynField]?.ToString() ?? string.Empty,
        r[SynValue]?.ToString() ?? string.Empty,
        r[SynText]?.ToString() ?? string.Empty);
}

/// <summary>Строка таблицы «Синонимы»: поле, основное значение, синоним.</summary>
public sealed record SynonymRow(int Id, string Field, string Value, string Synonym);
