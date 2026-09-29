using System;
using System.Data.OleDb;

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
        using var tx = conn.BeginTransaction();
        try
        {
            var etalon = ReadTraits(conn, tx, objRef);
            var structure = etalon.Structure != ObjectTraits.Unknown ? etalon.Structure : traits.Structure;
            var matter = etalon.Matter != ObjectTraits.Unknown ? etalon.Matter : traits.Matter;
            if (structure == 2 && matter == 1)
            {
                var name = ReadCatalogName(conn, tx, objRef).Trim();
                throw new AutoMergeStructureException(
                    $"Название «{name}» значится в Справочнике объектов простым, а составной объект всегда сложный.");
            }

            StampTraits(conn, tx, objRef, etalon, traits);
            tx.Commit();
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
        using var tx = conn.BeginTransaction();
        try
        {
            // Тем же путём, каким части находит сама разборка (см. DisassembleObject): соединение
            // по цепочке предков и его вход.
            var mergeOpId = FindMergeOperationUpChain(conn, tx, objectId);
            var count = mergeOpId <= 0 ? 0 : ReadComponents(conn, tx, mergeOpId).Count;
            tx.Commit();
            return count;
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }
}
