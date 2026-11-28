using System.IO;
using AL.Data;
using AL.ViewModels;

namespace AL.Services.Exchange;

/// <summary>
/// ИЗВЕЩЕНИЯ «ЧУЖИМ» (решение пользователя, 12.10.2026; прежде – документооборот сделок с предложением, одобрением,
/// исполнением по «Выполнено»). Одним местом на всю программу:
///   • ВЫПИСКА: после всякого действия (<see cref="SendNew"/>, зовёт CurrentObjectsViewModel.RefreshAfterOperation)
///     новые блоки просматриваются, и фактически отданное «чужому» с включённым обменом извещениями уходит
///     извещением в папку исходящих – по одному на отдавшего субъекта и контрагента;
///   • ПРИЁМ: файл из папки входящих (адресат – наш субъект, отправитель известен, повторно не принимался) ложится в
///     архив, файл удаляется (<see cref="Load"/>);
///   • ПОЛУЧЕНИЕ ПО ИЗВЕЩЕНИЮ – по желанию: окно «Получить», заполненное объектами извещения (<see cref="Receive"/>);
///     записанный блок привязывается к извещению.
/// Подтверждений нет, больше контрагенту ничего не сообщается.
/// </summary>
public static class DealFlow
{
    private const string Subjects = "Справочник субъектов";

    // ==================== Выписка ====================

    private static IReferenceRepository? _repo;
    private static IDialogService? _dialog;

    /// <summary>Последний просмотренный блок: что записано до него, извещений уже не даёт.</summary>
    private static int _lastBlock = -1;

    /// <summary>Завести выписку при запуске: блоки, бывшие в базе, – не новость.</summary>
    public static void Init(IReferenceRepository repo, IDialogService dialog)
    {
        _repo = repo;
        _dialog = dialog;
        try
        {
            _lastBlock = repo.NewestBlockId() ?? 0;
        }
        catch
        {
            _lastBlock = -1;
        }

        DataEvents.DatabaseCleared += () => _lastBlock = 0;
    }

    /// <summary>
    /// ВЫПИСАТЬ ИЗВЕЩЕНИЯ ПО НОВЫМ БЛОКАМ (после всякого действия). Блок, по которому наше извещение уже есть, не
    /// повторяется. Без <see cref="Init"/> молчит.
    /// </summary>
    public static void SendNew()
    {
        if (_repo is not { } repo || _dialog is not { } dialog || _lastBlock < 0)
        {
            return;
        }

        try
        {
            foreach (var block in repo.BlocksAfter(_lastBlock))
            {
                SendForBlock(repo, dialog, block);
                _lastBlock = block;
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"извещения: выписка не выполнена: {ex.Message}");
        }
    }

    /// <summary>
    /// ИЗВЕЩЕНИЯ ПО БЛОКУ: фактически отданное «чужому», с которым включён обмен извещениями, – по извещению на пару
    /// «отдавший субъект – контрагент». Возвращает пути записанных файлов.
    /// </summary>
    public static IReadOnlyList<string> SendForBlock(IReferenceRepository repo, IDialogService dialog, int block)
    {
        var paths = new List<string>();
        if (repo.FindDealByBlock(block) is { Received: false })
        {
            return paths;   // уже выписано
        }

        var given = repo.GetGivenInBlock(block);
        foreach (var group in given.GroupBy(g => (g.GiverId, g.CounterpartyId)))
        {
            var first = group.First();
            if (first.CounterpartyName.Length == 0 || repo.IsOwnSubject(first.CounterpartyId)
                || !repo.SyncWithCounterparty(first.CounterpartyId))
            {
                continue;
            }

            var catalog = new ObjectCatalogFields(repo, dialog);
            var doc = new DealDocument
            {
                Sender = first.GiverName,
                Receiver = first.CounterpartyName,
                Block = block,
                Moment = Sec(group.Max(g => g.Moment)),
                Items = group.Select(g => ToDealItem(repo, catalog, g)).ToList()
            };

            if (Send(repo, dialog, doc, block) is { } path)
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    /// <summary>Объект извещения: название, величины, свойства названия по нашему эталону и справочнику.</summary>
    private static DealItem ToDealItem(IReferenceRepository repo, ObjectCatalogFields catalog, GivenItem given)
    {
        var traits = repo.GetObjectTraitsByName(given.Name) ?? default;
        var item = new DealItem
        {
            Name = given.Name,
            Format = traits.Format,
            Structure = traits.Structure,
            Matter = traits.Matter
        };
        item.SetAmounts(given.Amounts);

        try
        {
            if (catalog.Lookup(given.Name) is { } values)
            {
                item.Fields = values
                    .Where(v => v.Value.Length > 0 && v.Value != FactorRule.Cross)
                    .Select(v => new PacketField { Name = v.Key, Value = v.Value })
                    .ToList();
            }
        }
        catch
        {
            // свойства не прочитались – извещение уходит без них
        }

        return item;
    }

    /// <summary>
    /// ОТПРАВИТЬ своё извещение: записать в архив (номер — из архива, привязка – к блоку), выгрузить файл в папку
    /// исходящих адресата, сообщить, куда лёг файл. Возвращает путь файла (null — не вышло).
    /// </summary>
    public static string? Send(IReferenceRepository repo, IDialogService dialog, DealDocument doc, int? block = null)
    {
        doc.Created = Sec(AppClock.Now);
        try
        {
            repo.SaveDealDocument(doc, received: false, block);
            var path = DealFormat.Save(doc);
            DebugLog.Write($"извещение № {doc.Number} создано ({doc.Sender} → {doc.Receiver}), блок {doc.Block}");
            dialog.ShowMessage(Lang.F("Извещение № {0} записано в папку исходящих: {1}. Передайте файл контрагенту.",
                doc.Number, Path.GetDirectoryName(path)));
            return path;
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Не удалось записать извещение. {ex.Message}\n"
                             + "Проверьте исходящую папку в окне «Корреспонденция».");
            return null;
        }
    }

    /// <summary>Разобранное извещение строки архива (null — текст испорчен либо прежнего документооборота).</summary>
    public static DealDocument? Parse(DealRecord record) => DealFormat.Parse(record.Text);

    // ==================== Приём ====================

    /// <summary>
    /// ПРИНЯТЬ ИЗВЕЩЕНИЕ ИЗ ФАЙЛА: адресат — один из наших субъектов, отправитель известен, повторно не принималось.
    /// Записывается в архив; файл удаляется — его текст теперь в архиве. Получение по нему оформляют по желанию
    /// (пункт «6. Извещения»).
    /// </summary>
    public static bool Load(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        string path, Action? onAccepted = null, bool quiet = false)
    {
        var doc = DealFormat.Load(path, out var error);
        if (doc is null)
        {
            dialog.ShowMessage((error ?? "Это не извещение AL либо оно испорчено.") + "\n" + $"Файл: {path}");
            return false;
        }

        var addressee = (doc.Receiver ?? string.Empty).Trim();
        if (repo.FindOwnSubject(addressee) == 0)
        {
            dialog.ShowMessage(addressee.Length == 0
                ? "В извещении не назван получатель – принять его нельзя."
                : $"Это извещение предназначено для пользователя «{addressee}».");
            return false;
        }

        if (repo.FindDealDocument(doc.Sender, doc.Number) is { Received: true })
        {
            dialog.ShowMessage(Lang.F("Извещение № {0} от {1} уже загружено.", doc.Number, doc.Sender));
            return false;
        }

        if (repo.FindId(Subjects, "Имя", doc.Sender.Trim()) is null)
        {
            dialog.ShowMessage(Lang.F("Отправитель «{0}» в «Свойствах субъектов» не найден – заведите его "
                + "и загрузите извещение снова.", doc.Sender));
            return false;
        }

        try
        {
            using (UiBusy.Scope())
            {
                repo.SaveDealDocument(doc, received: true);
            }
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Не удалось записать извещение в архив. {ex.Message}");
            return false;
        }

        DebugLog.Write($"извещение № {doc.Number} получено ({doc.Sender} → {doc.Receiver})");
        TryDelete(path);
        onAccepted?.Invoke();

        // ПРИ АВТОПРИЁМЕ (quiet) О ПРИНЯТОМ НЕ СООБЩАЕМ (решение пользователя): человек входит в «Извещения» и видит
        // присланное сам.
        if (!quiet)
        {
            dialog.ShowMessage(Lang.F("Извещение № {0} от {1} принято – получение по нему можно оформить в пункте «3. Извещения».",
                doc.Number, doc.Sender));
        }

        return true;
    }

    // ==================== Получение по извещению ====================

    /// <summary>
    /// ОБРАЗЦЫ ДЛЯ ОКНА «ПОЛУЧИТЬ» по извещению – по правилам приёма (решение пользователя, 25.09.2026; см.
    /// IncomingRules): синонимы, сверка свойств названия с нашим эталоном (наши свойства либо другое название), перевод
    /// величины: другой измеритель требует ручного числа в окне получения. Справочник при этом НЕ ПИШЕТСЯ:
    /// названия и свойства запишет само получение. Несовместимый абстрактный формат – отказ с объяснением.
    /// </summary>
    public static IReadOnlyList<ManualExchangeViewModel.Sample> SamplesOf(IReferenceRepository repo, DealDocument doc,
        int counterpartyId)
    {
        var (rename, createFields) = IncomingRules.RulesFor(repo, counterpartyId);
        var items = IncomingRules.Apply(repo, doc.Items, rename, createFields, writeRecords: false, requestNumber: true);
        return items.Select((it, i) => ManualExchangeViewModel.Sample.Of(it.Name, Amounts.Single(Measures.ByCode(it.TypeField), it.Magnitude))
                with
                {
                    Traits = it.Traits,
                    Properties = i < doc.Items.Count
                        ? doc.Items[i].Fields
                            .Where(f => !string.IsNullOrWhiteSpace(f.Name) && !string.IsNullOrWhiteSpace(f.Value))
                            .GroupBy(f => f.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(g => g.Key, g => g.First().Value.Trim(), StringComparer.OrdinalIgnoreCase)
                        : null
                })
            .ToList();
    }

    /// <summary>
    /// ОФОРМИТЬ ПОЛУЧЕНИЕ ПО ИЗВЕЩЕНИЮ (по желанию, решение пользователя): окно «Получить» с объектами извещения –
    /// их можно поправить; записанный блок привязывается к извещению. true – получение записано.
    /// </summary>
    public static bool Receive(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell,
        DealRecord record)
    {
        if (!record.Received)
        {
            dialog.ShowMessage("Получение оформляется только по полученному извещению.");
            return false;
        }

        if (record.Block is > 0)
        {
            dialog.ShowMessage("Получение по этому извещению уже оформлено.");
            return false;
        }

        if (Parse(record) is not { } doc)
        {
            dialog.ShowMessage("Текст извещения не разбирается – оформить получение по нему нельзя.");
            return false;
        }

        var counterpartyId = repo.FindId(Subjects, "Имя", record.Sender.Trim());
        if (counterpartyId is null)
        {
            dialog.ShowMessage(Lang.F("Субъект «{0}» в справочнике не найден.", record.Sender));
            return false;
        }

        IReadOnlyList<ManualExchangeViewModel.Sample> samples;
        try
        {
            samples = SamplesOf(repo, doc, Convert.ToInt32(counterpartyId));
        }
        catch (InvalidOperationException ex)
        {
            dialog.ShowMessage(ex.Message);
            return false;
        }

        // Известные названия – их пустые свойства дописываются присланным после записи (IncomingRules.FillEmpty).
        var known = samples.Where(s => repo.FindId(ObjectTraits.Table, "Название", s.Name) is not null).ToList();

        var before = repo.NewestBlockId() ?? 0;
        // Окно строится в области чтения – одним соединением (18.10.2026).
        ManualExchangeViewModel window;
        using (repo.ReadMemo())
        {
            window = new ManualExchangeViewModel(repo, appState, dialog, shell,
                Convert.ToInt32(counterpartyId), record.Sender.Trim(), receive: true, samples: samples) { FromNotice = true, ReceiveMenu = true };
        }

        while (true)
        {
            if (shell.ShowModal(window) != true) return false;
            if (window.Next != ReceiveNext.Exchange) break;
            var subjectId = appState.CurrentSubjectId
                ?? Convert.ToInt32(repo.FindId(Subjects, "Имя", appState.CurrentSubjectName) ?? 0);
            var result = new ReceiveFlow(repo, appState, dialog, shell).Exchange(
                subjectId, Convert.ToInt32(counterpartyId), record.Sender.Trim(),
                window.CollectedItems!, window.CollectedSide!, window.CollectedWork,
                window.Labour.ToolId, window.TemplateName);
            if (result is null) continue;
            if (!result.Value) return false;
            break;
        }

        LinkBlock(repo, record.Id, before);
        foreach (var s in known)
        {
            try
            {
                IncomingRules.FillEmpty(repo, s.Name, s.Properties);
            }
            catch (Exception ex)
            {
                DebugLog.Write($"приём: свойства «{s.Name}» не дописаны: {ex.Message}");
            }
        }

        return true;
    }

    /// <summary>
    /// СВЯЗАТЬ ИЗВЕЩЕНИЕ С ЗАПИСАННЫМ ПО НЕМУ БЛОКОМ: из архива есть переход к операциям, из операций и объектов — к
    /// извещению. Блок – первый после последнего, бывшего до записи.
    /// </summary>
    public static void LinkBlock(IReferenceRepository repo, int archiveId, int newestBefore)
    {
        try
        {
            if (repo.FirstBlockAfter(newestBefore) is { } block)
            {
                repo.SetDealBlock(archiveId, block);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"связь извещения {archiveId} с блоком не записана: {ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // файл мог быть открыт другой программой — оставляем, повторно он не загрузится
        }
    }

    /// <summary>Объект извещения → название с одним числом (тип по заполненному полю).</summary>
    public static PlannedExchangeItem ToItem(DealItem item)
    {
        // Первый показатель больше нуля в порядке перечня измерителей (К, М, Н, О, Д, П); пусто — номинал.
        var amounts = item.Amounts;
        var measure = Measures.All.FirstOrDefault(m => amounts.Value(m) > 0m) ?? Measures.Sum;
        return new PlannedExchangeItem(item.Name.Trim(), measure.Code, amounts.Value(measure));
    }

    private static DateTime Sec(DateTime v) => v.AddTicks(-(v.Ticks % TimeSpan.TicksPerSecond));
}
