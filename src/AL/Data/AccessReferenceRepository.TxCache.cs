using System.Data.OleDb;
using System.Runtime.CompilerServices;

namespace AL.Data;

/// <summary>
/// ПАМЯТЬ ТРАНЗАКЦИИ (ускорение, 07.10.2026): то, что действие читает о названиях и объектах по многу раз, запоминается на
/// время одной транзакции – общий механизм для всех действий, не только «Добавить».
/// • Свойства названия (эталон Фт/Сч/Вщ): прежде читались при каждой записи объекта, при сверке и при подсчёте партий –
///   по три-четыре раза на объект. Всякая запись эталона идёт через <see cref="ObjectTraits.Touch"/>; сменилась версия –
///   память сбрасывается, так что устаревшего значения транзакция не увидит.
/// • Объекты без источника и без партий (заведены действием «из ничего», как в «Добавить»): их партия – они сами, и обход
///   истории (несколько запросов) им не нужен. Пометку снимает первая же записанная объекту партия.
/// Память живёт, пока жива транзакция (слабая ссылка): откат или фиксация её просто бросают.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private sealed class TxMemory
    {
        public readonly Dictionary<string, HashSet<int>> SubjectFields = new();
        /// <summary>Блок последней записанной операции; первое значение каждой изменённой ссылки в его транзакции.</summary>
        public int ReserveBlock;
        public readonly Dictionary<int, Dictionary<int, int>> ReserveBefore = new();

        /// <summary>Общий рубеж новых объектов, прочитанный до первых записей транзакции.</summary>
        public int? ObjectBaseline;

        public int TraitsVersion = -1;
        public readonly Dictionary<int, ObjectTraitValues> Traits = new();
        public readonly HashSet<int> WithoutSource = new();

        /// <summary>Отданные в сделке объекты, чей труд уже перенесён на полученное (CarryGivenWorkOfBlock).</summary>
        public readonly HashSet<int> WorkCarried = new();

        /// <summary>Отданные в сделке ПЛАНОВЫЕ объекты (авто-удалены служебным «Удалить» блока): их Труд – полученному, как у факта (CarryGivenWorkOfBlock).</summary>
        public readonly Dictionary<int, int> GivenPlanned = new();

        /// <summary>«Работа выполнена», ещё не записанная в Ов субъекта (CreditLabour → WriteLabourOfBlock).</summary>
        public readonly List<(int Subject, int Target, double Work)> Labour = new();

        /// <summary>Служебные «Изменить» Ов объекта-субъекта – сверка субъектного формата их не считает (GuardSubjectOfBlock).</summary>
        public readonly HashSet<int> LabourOps = new();

        /// <summary>Служебные операции транзакции и их случай «Умолчаний» (см. ApplyServiceDefaultsTx).</summary>
        public readonly Dictionary<int, (int Number, string Case)> ServiceOps = new();

        /// <summary>Фазы служебных операций транзакции: фаза → (операция, расход).</summary>
        public readonly Dictionary<int, (int Operation, bool Expense)> ServicePhases = new();

        /// <summary>Есть ли в базе зарезервированные объекты (null – ещё не проверяли), см. AnyReserveTx.</summary>
        public bool? AnyReserved;

        /// <summary>Наибольший ключ «Объектов» при открытии (null – цена новых названий не проверяется), см. CommitTx.</summary>
        public int? CatalogBaseline;

        /// <summary>Наибольший ключ «Объектов» при открытии – для пользовательских измерителей (null – полей нет), см. WriteUserMeasuresOfTx.</summary>
        public int? UserMeasureBaseline;

        /// <summary>Наибольший ключ «Объектов» при открытии – для связей с субъектами (null – ссылочных полей нет), см. WriteSubjectLinksOfTx.</summary>
        public int? SubjectLinkBaseline;

        /// <summary>Связи, решённые в транзакции: (объект, ключ поля) – записана либо решено «нет» (повторный проход не спрашивает).</summary>
        public HashSet<(int Object, string Key)> LinkDecided = new();

        /// <summary>Выбор окна, перенесённый в транзакцию: (название, поле) → субъект (null – никого).</summary>
        public Dictionary<(string Name, string Field), int?> StagedLinks = new();

        /// <summary>Наибольший ключ «Объектов» при открытии – для мест хранения (null – мест нет ни в базе, ни в выборе), см. ResolvePlacesTx.</summary>
        public int? PlaceBaseline;

        /// <summary>Выбор окна: название → место (пусто – основное); место по умолчанию – для объектов без исходных.</summary>
        public Dictionary<string, string> StagedPlaces = new();
        public string DefaultPlace = string.Empty;

        /// <summary>Объекты, чьё место решено, и операции, разобранные целиком.</summary>
        public readonly HashSet<int> PlaceDecided = new();
        public readonly HashSet<int> PlaceOpsDone = new();

        /// <summary>Место, решённое для названия в этой транзакции (служебные объекты без исходных – у тёзки).</summary>
        public readonly Dictionary<int, string> PlaceByName = new();

        /// <summary>Наибольший ключ «Объектов» при открытии – для статей (см. ResolveArticlesTx).</summary>
        public int? ArticleBaseline;

        /// <summary>Объекты транзакции, чьи статьи названий уже решены.</summary>
        public readonly Dictionary<int, int> ArticleDecided = new();

        /// <summary>
        /// События статьи, отмеченные местами записи (22.10.2026): продажа – «Товары», потребление – «Предметы потребления». Объекты
        /// при этом выбывают – по операциям транзакции их не найти. Применяются по порядку при решении статей.
        /// </summary>
        public readonly List<(int ObjectId, int Code)> ArticleEvents = new();

        /// <summary>Акты «Начислить труд», переносящие труд (обмен, обязательство, потребление, зарплата): статей они не ставят.</summary>
        public readonly HashSet<int> TransferLaborOps = new();
    }

    private static readonly ConditionalWeakTable<OleDbTransaction, TxMemory> TxMemories = new();

    private static TxMemory MemoryOf(OleDbTransaction tx) => TxMemories.GetOrCreateValue(tx);

    private static int ObjectBaselineOf(OleDbConnection conn, OleDbTransaction tx)
    {
        var memory = MemoryOf(tx);
        if (memory.ObjectBaseline is int baseline)
        {
            return baseline;
        }

        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Объекты]", conn, tx);
        var value = cmd.ExecuteScalar();
        var result = value is null or DBNull ? 0 : Convert.ToInt32(value);
        memory.ObjectBaseline = result;
        return result;
    }

    /// <summary>Свойства названия из памяти транзакции (false – не запомнены или эталон с тех пор менялся).</summary>
    private static bool TryCachedTraits(OleDbTransaction? tx, int objRef, out ObjectTraitValues values)
    {
        values = default;
        if (tx is null)
        {
            return false;
        }

        var m = MemoryOf(tx);
        if (m.TraitsVersion != ObjectTraits.Version)
        {
            m.Traits.Clear();
            m.TraitsVersion = ObjectTraits.Version;
            return false;
        }

        return m.Traits.TryGetValue(objRef, out values);
    }

    /// <summary>
    /// Транзакция САМА записала эталон названия (StampTraits): память остальных названий верна – переносится на новую
    /// версию, у этого названия – новые свойства.
    /// </summary>
    private static void RememberOwnTraitsWrite(OleDbTransaction tx, int versionBefore, int objRef, ObjectTraitValues values)
    {
        var m = MemoryOf(tx);
        if (m.TraitsVersion != versionBefore)
        {
            m.Traits.Clear();
        }

        m.TraitsVersion = ObjectTraits.Version;
        m.Traits[objRef] = values;
    }

    /// <summary>Запомнить свойства названия на время транзакции (при текущей версии эталона).</summary>
    private static void RememberTraits(OleDbTransaction? tx, int objRef, ObjectTraitValues values)
    {
        if (tx is null)
        {
            return;
        }

        var m = MemoryOf(tx);
        if (m.TraitsVersion != ObjectTraits.Version)
        {
            m.Traits.Clear();
            m.TraitsVersion = ObjectTraits.Version;
        }

        m.Traits[objRef] = values;
    }

    /// <summary>
    /// Объект заведён в этой транзакции «из ничего» (без источника) и партий у него нет: его партия – он сам (см.
    /// <see cref="LotsOf(OleDbConnection, OleDbTransaction?, int, out bool, out bool)"/>).
    /// </summary>
    private static void MarkWithoutSource(OleDbTransaction tx, int objectId) => MemoryOf(tx).WithoutSource.Add(objectId);

    private static bool IsWithoutSource(OleDbTransaction? tx, int objectId)
        => tx is not null && TxMemories.TryGetValue(tx, out var m) && m.WithoutSource.Contains(objectId);

    /// <summary>
    /// ЕСТЬ ЛИ ВООБЩЕ РЕЗЕРВ (ускорение, 07.10.2026): действие читало «Зарезервировано» у каждого затронутого объекта (в
    /// «Собрать» – девять раз), хотя чаще всего резерва в базе нет ни у кого. Один запрос на транзакцию; запись резерва
    /// этой же транзакцией (WriteReserve) память сбрасывает.
    /// </summary>
    private static bool AnyReserveTx(OleDbConnection conn, OleDbTransaction tx)
    {
        var m = MemoryOf(tx);
        if (m.AnyReserved is { } known)
        {
            return known;
        }

        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 [ID] FROM {Q(ObjectReserve.Table)} WHERE {Q(ObjectReserve.Column)} IS NOT NULL "
            + $"AND {Q(ObjectReserve.Column)} <> {ObjectReserve.Free}", conn, tx);
        var any = cmd.ExecuteScalar() is not (null or DBNull);
        m.AnyReserved = any;
        return any;
    }

    /// <summary>Транзакция записала резерв – «резерва нет» больше не верно.</summary>
    private static void ForgetNoReserve(OleDbTransaction tx)
    {
        if (TxMemories.TryGetValue(tx, out var m))
        {
            m.AnyReserved = null;
        }
    }

    /// <summary>Объекту записана партия – пометка «без источника и партий» больше не верна.</summary>
    private static void ForgetWithoutSource(OleDbTransaction tx, int objectId)
    {
        if (TxMemories.TryGetValue(tx, out var m))
        {
            m.WithoutSource.Remove(objectId);
        }
    }
}
