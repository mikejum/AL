
namespace AL.Data;

/// <summary>
/// СВОЙСТВА НОВОГО НАЗВАНИЯ ЗАДАЁТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 11.09.2026): эталон по
/// названию для окон, запись выбранного в «Справочнике объектов» и число частей для «Разобрать»
/// (составной объект без частей или из одной части разобрать нельзя).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public ObjectTraitValues? GetObjectTraitsByName(string name)
    {
        var wanted = (name ?? string.Empty).Trim();
        if (wanted.Length == 0)
        {
            return null;
        }

        using var conn = OpenConnection();
        return FindCatalogRefByName(conn, null, wanted) is int refId
            ? ReadTraits(conn, null, refId)
            : null;
    }

    /// <inheritdoc />
    public void SetObjectTraitsIfUnknown(int objRef, ObjectTraitValues traits)
    {
        if (objRef <= 0)
        {
            return;
        }

        // Составной объект всегда сложный: выбран «составной» — и «сложный» вместе с ним.
        if (traits.Structure == 2 && traits.Matter == ObjectTraits.Unknown)
        {
            traits = traits with { Matter = 2 };
        }

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            var etalon = ReadTraits(conn, tx, objRef);
            var structure = etalon.Structure != ObjectTraits.Unknown ? etalon.Structure : traits.Structure;
            var matter = etalon.Matter != ObjectTraits.Unknown ? etalon.Matter : traits.Matter;
            if (structure == 2 && matter == 1)
            {
                var name = ReadCatalogName(conn, tx, objRef).Trim();
                throw new AutoMergeStructureException(
                    $"Название «{name}» значится в «Свойствах объектов» простым, а составной объект всегда сложный.");
            }

            // АБСТРАКТНЫЙ – ВСЕГДА ЭЛЕМЕНТАРНЫЙ И ПРОСТОЙ (решение пользователя, 04.10.2026).
            var format = etalon.Format != ObjectTraits.Unknown ? etalon.Format : traits.Format;
            if (ObjectTraits.IsAbstract(format))
            {
                if (structure == 2 || matter == 2)
                {
                    var name = ReadCatalogName(conn, tx, objRef).Trim();
                    throw new AutoMergeStructureException(
                        $"Название «{name}» – абстрактное, а абстрактный объект всегда элементарный и простой.");
                }

                traits = traits with { Structure = 1, Matter = 1 };
            }

            StampTraits(conn, tx, objRef, etalon, traits);
            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    /// <inheritdoc />
    public int CountDisassemblyParts(int objectId)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            // Тем же путём, каким части находит сама разборка (см. DisassembleObject): соединение
            // по цепочке предков и его вход.
            var mergeOpId = FindMergeOperationUpChain(conn, tx, objectId);
            var count = mergeOpId <= 0 ? 0 : ReadComponents(conn, tx, mergeOpId).Count;
            CommitTx(conn, tx);
            return count;
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }
}
