using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;

namespace AL.Data;

/// <summary>
/// ИНДИВИДУАЛЬНЫЕ НАСТРОЙКИ КОНТРАГЕНТОВ (см. <see cref="SubjectSettings"/>): чтение, запись и
/// заведение служебных столбцов.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Проверено ли в этом сеансе, что столбцы настроек на месте.</summary>
    private bool _subjectSettingColumnsChecked;

    /// <summary>
    /// ЗАВЕСТИ СТОЛБЦЫ НАСТРОЕК, ЕСЛИ ИХ ЕЩЁ НЕТ — по одному разу за сеанс.
    ///
    /// Программа при запуске базу не правит (схема живёт в эталоне), но столбцы эти заведены
    /// позже, и у баз, начатых раньше, их нет вовсе. Тот же приём, что у коэффициентов перевода
    /// и у текста документа: проверка перед первым обращением.
    /// </summary>
    public void EnsureSubjectSettingColumns()
    {
        if (_subjectSettingColumnsChecked)
        {
            return;
        }

        _subjectSettingColumnsChecked = true;

        try
        {
            var have = GetColumnNames(SubjectSettings.Table).ToList();

            void Add(string column, string ddlType)
            {
                if (have.Any(c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }

                try
                {
                    ExecuteDdl($"ALTER TABLE {Q(SubjectSettings.Table)} ADD COLUMN {Q(column)} {ddlType}");
                }
                catch
                {
                    // столбец уже есть либо провайдер не дал — не беда
                }
            }

            Add(SubjectSettings.Individual, "YESNO");
            Add(SubjectSettings.Incoming, "TEXT(255)");
            Add(SubjectSettings.Outgoing, "TEXT(255)");
            Add(SubjectSettings.Rename, "YESNO");
            Add(SubjectSettings.CreateFields, "YESNO");
            Add(SubjectSettings.Sync, "YESNO");
        }
        catch
        {
            // базы нет — окна скажут об этом сами
        }
    }

    /// <summary>
    /// Настройки контрагента. Столбцов ещё нет либо записи нет — общие настройки
    /// (<c>Individual = false</c>), и это правильный ответ по умолчанию.
    /// </summary>
    public SubjectSettingsData GetSubjectSettings(int subjectId)
    {
        EnsureSubjectSettingColumns();

        try
        {
            using var conn = OpenConnection();
            return ReadSubjectSettings(conn, null, subjectId);
        }
        catch
        {
            return new SubjectSettingsData(false, string.Empty, string.Empty, false, false);
        }
    }

    /// <summary>
    /// ТО ЖЕ, НО НА ОТКРЫТОМ СОЕДИНЕНИИ. Приём документа идёт в транзакции, и открывать ради
    /// настроек ВТОРОЕ соединение к тому же файлу нельзя: ACE на этом и подвисает.
    /// </summary>
    private SubjectSettingsData ReadSubjectSettings(OleDbConnection conn, OleDbTransaction? tx, int subjectId)
    {
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT TOP 1 {Q(SubjectSettings.Individual)}, {Q(SubjectSettings.Incoming)}, "
                + $"{Q(SubjectSettings.Outgoing)}, {Q(SubjectSettings.Rename)}, "
                + $"{Q(SubjectSettings.CreateFields)}, {Q(SubjectSettings.Sync)} "
                + $"FROM {Q(SubjectSettings.Table)} WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return Common();
            }

            static bool B(object v) => v is not (null or DBNull) && Convert.ToBoolean(v);
            static string S(object v) => v is null or DBNull ? string.Empty : (v.ToString() ?? string.Empty).Trim();

            return new SubjectSettingsData(B(r[0]), S(r[1]), S(r[2]), B(r[3]), B(r[4]), B(r[5]));
        }
        catch
        {
            return Common();
        }

        static SubjectSettingsData Common()
            => new(false, string.Empty, string.Empty, false, false);
    }

    /// <summary>
    /// Записать настройки контрагента. Значения сохраняются ЦЕЛИКОМ, даже когда выбраны общие:
    /// переключился туда-обратно — ничего не потерял (решение пользователя).
    /// </summary>
    public void SaveSubjectSettings(int subjectId, SubjectSettingsData data)
    {
        EnsureSubjectSettingColumns();

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(SubjectSettings.Table)} SET {Q(SubjectSettings.Individual)} = ?, "
            + $"{Q(SubjectSettings.Incoming)} = ?, {Q(SubjectSettings.Outgoing)} = ?, "
            + $"{Q(SubjectSettings.Rename)} = ?, {Q(SubjectSettings.CreateFields)} = ?, "
            + $"{Q(SubjectSettings.Sync)} = ? "
            + "WHERE [ID] = ?", conn);

        cmd.Parameters.Add("?", OleDbType.Boolean).Value = data.Individual;
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value =
            string.IsNullOrWhiteSpace(data.Incoming) ? DBNull.Value : data.Incoming.Trim();
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value =
            string.IsNullOrWhiteSpace(data.Outgoing) ? DBNull.Value : data.Outgoing.Trim();
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = data.Rename;
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = data.CreateFields;
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = data.Sync;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;

        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// ЧУЖИЕ С ИНДИВИДУАЛЬНЫМИ ПАПКАМИ — имя субъекта и обе его папки. Нужно двум делам:
    /// показать их таблицей в окне папок и обойти при поиске корреспонденции (проверять надо
    /// общую папку И все индивидуальные — решение пользователя).
    /// </summary>
    public IReadOnlyList<SubjectFolders> GetIndividualFolders()
    {
        EnsureSubjectSettingColumns();

        var list = new List<SubjectFolders>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [Имя], {Q(SubjectSettings.Incoming)}, {Q(SubjectSettings.Outgoing)} "
                + $"FROM {Q(SubjectSettings.Table)} WHERE {Q(SubjectSettings.Individual)} = True "
                + "ORDER BY [Имя]", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                static string S(object v) => v is null or DBNull ? string.Empty : (v.ToString() ?? string.Empty).Trim();

                list.Add(new SubjectFolders(
                    r[0] is null or DBNull ? 0 : Convert.ToInt32(r[0]),
                    S(r[1]), S(r[2]), S(r[3])));
            }
        }
        catch
        {
            // столбцов ещё нет — индивидуальных папок и быть не может
        }

        return list;
    }

    /// <summary>
    /// СИНХРОНИЗИРУЕМ ЛИ УЧЁТ С ЭТИМ КОНТРАГЕНТОМ — ЕДИНСТВЕННЫЙ ОТВЕТ НА ЭТОТ ВОПРОС.
    ///
    /// Общее правило берётся из «Параметров системы» (по умолчанию НЕТ); у контрагента с
    /// индивидуальными настройками действует его собственное. Тот же порядок, что у папок
    /// корреспонденции и у правил приёма: общее — общим, своё — своему.
    ///
    /// СВОЙ СУБЪЕКТ СЮДА НЕ ОТНОСИТСЯ: обе стороны в одной базе, и синхронизировать нечего.
    /// Спрашивать этот метод про своего бессмысленно — сначала проверяют IsOwnSubject.
    /// </summary>
    public bool SyncWithCounterparty(int subjectId)
    {
        using var conn = OpenConnection();
        return SyncWithCounterpartyTx(conn, null, subjectId);
    }

    /// <summary>
    /// ТО ЖЕ, НО НА ОТКРЫТОМ СОЕДИНЕНИИ. Запись операции идёт в транзакции, и открывать ради
    /// настройки ВТОРОЕ соединение к тому же файлу нельзя: ACE на этом подвисает (то же
    /// правило, что у ReadSubjectSettings).
    /// </summary>
    private bool SyncWithCounterpartyTx(OleDbConnection conn, OleDbTransaction? tx, int subjectId)
    {
        EnsureSubjectSettingColumns();

        var own = ReadSubjectSettings(conn, tx, subjectId);
        return own.Individual ? own.Sync : AL.Services.UserSettings.Current.SyncWithCounterparties;
    }
}
