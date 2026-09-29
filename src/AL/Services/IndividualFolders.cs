using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;

namespace AL.Services;

/// <summary>
/// ИНДИВИДУАЛЬНЫЕ ПАПКИ КОНТРАГЕНТОВ — мостик между службой папок и справочником субъектов
/// (см. <see cref="DownloadFolder.IIndividualFolders"/>).
///
/// Служба папок нужна и там, где о базе знать неоткуда (выгрузка пакета), поэтому репозиторий в
/// неё не тянут: она спрашивает через этот мостик, а ставится он один раз при запуске.
///
/// СПИСОК ЧИТАЕТСЯ НЕ КАЖДЫЙ РАЗ. Папки спрашивают часто (на каждое письмо и на каждый обход
/// корреспонденции), а меняются они редко — только в окне настроек контрагента. Поэтому список
/// держится в памяти и перечитывается по <see cref="Forget"/>, которым это окно и заканчивается.
/// </summary>
public sealed class IndividualFolders : DownloadFolder.IIndividualFolders
{
    private readonly IReferenceRepository _repo;
    private IReadOnlyList<SubjectFolders>? _cache;

    public IndividualFolders(IReferenceRepository repo) => _repo = repo;

    /// <summary>Настройки изменились — перечитать при следующем обращении.</summary>
    public void Forget() => _cache = null;

    public string? IncomingOf(string counterpartyName)
        => Find(counterpartyName)?.Incoming;

    public string? OutgoingOf(string counterpartyName)
        => Find(counterpartyName)?.Outgoing;

    public IReadOnlyList<string> All(bool incoming)
        => List().Select(f => incoming ? f.Incoming : f.Outgoing)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();

    private SubjectFolders? Find(string counterpartyName)
    {
        var name = (counterpartyName ?? string.Empty).Trim();
        return name.Length == 0
            ? null
            : List().FirstOrDefault(f =>
                string.Equals(f.Name, name, StringComparison.CurrentCultureIgnoreCase));
    }

    private IReadOnlyList<SubjectFolders> List()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        try
        {
            _cache = _repo.GetIndividualFolders();
        }
        catch (Exception ex)
        {
            DebugLog.Exception("индивидуальные папки контрагентов", ex);
            _cache = Array.Empty<SubjectFolders>();
        }

        return _cache;
    }
}
