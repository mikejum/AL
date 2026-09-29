using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AL.Data;
using AL.ViewModels;

namespace AL.Services.Exchange;

/// <summary>Сделку по документу исполнить нельзя: своих объектов нет в наличии (см. DealFlow.Execute).</summary>
public sealed class DealFailedException : Exception
{
    public DealFailedException(string message) : base(message)
    {
    }
}

/// <summary>
/// ДОКУМЕНТООБОРОТ СДЕЛОК — правила из «Протокол обмена документами.md» (решение пользователя,
/// 07.09.2026), одним местом на всю программу:
///   • статусы при создании своего документа и при загрузке чужого (п. 4 протокола);
///   • закрытие предыдущего документа темы;
///   • загрузка файла (адресат, повтор, отправитель) и ИСПОЛНЕНИЕ сделки по «Выполнено»
///     (п. 6): передача и получение раздельно, каждой стороной у себя.
/// Окна зовут эти методы и ничего не решают сами — иначе два окна разошлись бы в правилах.
/// </summary>
public static class DealFlow
{
    private const string Subjects = "Справочник субъектов";

    // ==================== Статусы и архив ====================

    /// <summary>Статус нового документа по его виду и направлению (п. 4 протокола).</summary>
    public static string StatusFor(DealDocument doc, bool received)
        => received
            ? (DealKind.ExpectsReply(doc) ? DealStatus.Pending : DealStatus.Closed)
            : (DealKind.ExpectsReply(doc) ? DealStatus.Waiting : DealStatus.Info);

    /// <summary>
    /// Записать документ в архив со статусом по правилам и ЗАКРЫТЬ предыдущий документ темы:
    /// при загрузке чужого — наш, ждавший ответа; при отправке своего — тот чужой, на который
    /// отвечаем. Возвращает ID строки архива (у своего документа он же — номер).
    /// </summary>
    public static int Register(IReferenceRepository repo, DealDocument doc, bool received)
    {
        var id = repo.SaveDealDocument(doc, received, StatusFor(doc, received));

        if (received)
        {
            foreach (var mine in repo.GetThemeDocuments(doc.Theme)
                         .Where(d => !d.Received && d.Status == DealStatus.Waiting))
            {
                repo.SetDealStatus(mine.Id, DealStatus.Closed);
            }
        }
        else if (doc.ReplyTo is { } reply)
        {
            // Отправитель того документа — получатель нашего ответа.
            var theirs = repo.FindDealDocument(doc.Receiver, reply.Number);
            if (theirs is { Received: true })
            {
                repo.SetDealStatus(theirs.Id, DealStatus.Closed);
            }
        }

        DebugLog.Write($"документ: {(received ? "получен" : "создан")} {doc.Kind} № {doc.Number} "
                       + $"({doc.Action}, {doc.Sender} → {doc.Receiver}), тема {doc.Theme:N}");
        return id;
    }

    /// <summary>
    /// ОТПРАВИТЬ свой документ: записать в архив (номер — из архива), выгрузить файл в папку
    /// исходящих адресата, сообщить, куда лёг файл. Возвращает путь файла (null — не вышло).
    /// </summary>
    public static string? Send(IReferenceRepository repo, IDialogService dialog, DealDocument doc)
    {
        doc.Created = Sec(AppClock.Now);
        doc.Program = DealFormat.ProgramName;
        if (doc.Theme == Guid.Empty)
        {
            doc.Theme = Guid.NewGuid();
        }

        try
        {
            Register(repo, doc, received: false);
            var path = DealFormat.Save(doc);
            dialog.ShowMessage(Lang.F("Документ «{0} № {1}» записан в папку исходящих:\n{2}\n"
                + "Передайте файл контрагенту ({3}).", doc.Kind, doc.Number, path, doc.Receiver));
            return path;
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Не удалось записать документ.\n{ex.Message}\n"
                             + "Проверьте исходящую папку в окне «Корреспонденция».");
            return null;
        }
    }

    /// <summary>Разобранный документ строки архива (null — текст испорчен).</summary>
    public static DealDocument? Parse(DealRecord record) => DealFormat.Parse(record.Text);

    // ==================== Загрузка ====================

    /// <summary>
    /// ПРИНЯТЬ ДОКУМЕНТ ИЗ ФАЙЛА: адресат — один из наших субъектов, отправитель известен,
    /// повторно не грузился. Записывается в архив; «Выполнено» сразу исполняется (п. 5ж).
    /// Принятый файл удаляется — его текст теперь в архиве.
    /// </summary>
    public static bool Load(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        string path, Action? onAccepted = null, bool quiet = false)
    {
        var doc = DealFormat.Load(path);
        if (doc is null)
        {
            dialog.ShowMessage("Это не документ сделки AL либо он испорчен.\n" + $"Файл: {path}");
            return false;
        }

        var addressee = (doc.Receiver ?? string.Empty).Trim();
        var ownId = repo.FindOwnSubject(addressee);
        if (ownId == 0)
        {
            dialog.ShowMessage(addressee.Length == 0
                ? "В документе не назван получатель – принять его нельзя."
                : $"Этот документ предназначен для пользователя «{addressee}».");
            return false;
        }

        if (repo.FindDealDocument(doc.Sender, doc.Number) is { Received: true })
        {
            dialog.ShowMessage(Lang.F("Документ «{0} № {1}» от {2} уже загружен.", doc.Kind, doc.Number, doc.Sender));
            return false;
        }

        var senderId = repo.FindId(Subjects, "Имя", doc.Sender.Trim());
        if (senderId is null)
        {
            dialog.ShowMessage(Lang.F("Отправитель «{0}» в справочнике субъектов не найден – заведите его "
                + "и загрузите документ снова.", doc.Sender));
            return false;
        }

        int id;
        try
        {
            using (UiBusy.Scope())
            {
                id = Register(repo, doc, received: true);
            }
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Не удалось записать документ в архив.\n{ex.Message}");
            return false;
        }

        TryDelete(path);
        onAccepted?.Invoke();

        // ИСПОЛНЕНИЕ У СЕБЯ — по «Выполнено», а у передачи и одалживания уже по «Одобрено»
        // (см. DealKind.Executes): контрагент свою половину записал при одобрении.
        if (DealKind.Executes(doc))
        {
            try
            {
                var before = repo.NewestBlockId() ?? 0;
                using (UiBusy.Scope())
                {
                    Execute(repo, dialog, doc, ownId, addressee, Convert.ToInt32(senderId));
                }

                LinkBlock(repo, id, before);
                dialog.ShowMessage(Lang.F("Документ «{0} № {1}» принят: сделка «{2}» исполнена, операции записаны.",
                    doc.Kind, doc.Number, doc.Action));
            }
            catch (DealFailedException ex)
            {
                repo.SetDealStatus(id, DealStatus.Failed);
                DebugLog.Write($"сделка не исполнена: {ex.Message}");
                dialog.ShowMessage(Lang.F("Сделка по теме документа «{0} № {1}» от {2} не исполнена: {3}\n"
                    + "Тема требует ручного разбора.", doc.Kind, doc.Number, doc.Sender, ex.Message));
            }
            catch (Exception ex)
            {
                repo.SetDealStatus(id, DealStatus.Failed);
                DebugLog.Write($"сделка не исполнена (сбой): {ex.Message}");
                dialog.ShowError($"Сделка не исполнена.\n{ex.Message}\nТема требует ручного разбора.");
            }

            onAccepted?.Invoke();
        }
        else if (!quiet)
        {
            // ПРИ АВТОПРИЁМЕ (quiet) О ПРИНЯТОМ НЕ СООБЩАЕМ (решение пользователя): человек
            // входит в «Принять решение» и видит присланное сам. Об исполнении и отказе в
            // исполнении говорим всегда — это уже записи в учёте.
            dialog.ShowMessage(DealKind.ExpectsReply(doc)
                ? Lang.F("Документ «{0} № {1}» принят – ждёт вашего решения (пункт «17. Одобрить/Отклонить»).",
                    doc.Kind, doc.Number, doc.Sender)
                : Lang.F("Документ «{0} № {1}» принят к сведению.", doc.Kind, doc.Number, doc.Sender));
        }

        return true;
    }

    /// <summary>
    /// СВЯЗАТЬ ДОКУМЕНТ С ЗАПИСАННЫМ ПО НЕМУ БЛОКОМ (решение пользователя): из архива есть
    /// переход к операциям, из операций и объектов — к документу. Блок узнаём по номеру: всё,
    /// что записано исполнением, лежит в первом блоке после последнего, бывшего до него.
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
            DebugLog.Write($"связь документа {archiveId} с блоком не записана: {ex.Message}");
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

    // ==================== Исполнение ====================

    /// <summary>
    /// ИСПОЛНИТЬ СДЕЛКУ У СЕБЯ (п. 6 протокола): передача своих объектов и получение чужих —
    /// раздельно; у одалживания — с обязательством возврата. Списки документа записаны от лица
    /// предложившего (<see cref="DealDocument.Proposer"/>): его «Предлагаю» — для нас
    /// получение, если предлагал не мы. Момент «сейчас» — фактическая операция из наличия,
    /// будущий — плановая. Нет своих объектов в наличии — <see cref="DealFailedException"/>.
    /// </summary>
    public static void Execute(IReferenceRepository repo, IDialogService dialog, DealDocument doc,
        int ourId, string ourName, int counterpartyId)
    {
        var weProposed = string.Equals(doc.Proposer.Trim(), ourName.Trim(), StringComparison.CurrentCultureIgnoreCase);
        var giveSide = weProposed ? doc.Give : doc.Want;
        var wantSide = weProposed ? doc.Want : doc.Give;

        var now = Sec(AppClock.Now);
        var giveMoment = Sec(giveSide.Moment ?? now);
        var wantMoment = Sec(wantSide.Moment ?? now);
        var giveItems = giveSide.Items.Select(ToItem).ToList();
        var currency = UserSettings.Current.MainCurrency;

        // СВОИ ОБЪЕКТЫ — ИЗ НАЛИЧИЯ, если момент не в будущем. Нет — сделка не исполняется.
        var giveNow = giveItems.Count > 0 && giveMoment <= now;
        var parts = new List<MergePartInput>();
        if (giveNow)
        {
            var missing = new List<string>();
            foreach (var item in giveItems)
            {
                if (!StockParts.TryResolve(repo, ourId, item, parts, out var available, out var measureHint))
                {
                    missing.Add(measureHint ?? (available <= 0m
                        ? Lang.F("«{0}» – нет в наличии", item.Name)
                        : Lang.F("«{0}» – в наличии {1} из {2}", item.Name,
                            StockParts.Format(available, item.TypeField), StockParts.Format(item.Magnitude, item.TypeField))));
                }
            }

            if (missing.Count > 0)
            {
                throw new DealFailedException(string.Join("; ", missing) + ".");
            }
        }

        // ПОЛУЧАЕМОЕ – ПО ПРАВИЛАМ ПРИЁМА (решение пользователя, 25.09.2026; см. IncomingRules):
        // синонимы, сверка свойств названия с нашим эталоном (наши свойства либо другое название),
        // пользовательские свойства в справочник. Всё это – до записи операции.
        List<PlannedExchangeItem> wantItems;
        try
        {
            var (rename, createFields) = IncomingRules.RulesFor(repo, counterpartyId);
            wantItems = IncomingRules.Apply(repo, wantSide.Items, rename, createFields);
        }
        catch (InvalidOperationException ex)
        {
            throw new DealFailedException(ex.Message);
        }

        ExchangeSideInput Side(DateTime moment, int opNumber) => new(now, moment,
            OperationDefaults.For(opNumber, "Комментарий"),
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());

        var none = new List<MergePartInput>();
        var noItems = new List<PlannedExchangeItem>();
        var gaveOp = OperationVerbs.Transfer;
        var gotOp = OperationVerbs.Mirror(OperationVerbs.Transfer);

        try
        {
            switch (doc.Action)
            {
                case DealAction.Lending:
                {
                    var weLend = string.Equals((doc.Lender ?? string.Empty).Trim(), ourName.Trim(), StringComparison.CurrentCultureIgnoreCase);
                    if (weLend)
                    {
                        // Мы даём в долг: передача сейчас либо к сроку, право требовать — к моменту возврата.
                        if (giveNow)
                        {
                            repo.LendObjects(ourId, counterpartyId, parts, wantItems,
                                Side(giveMoment, 13), Side(wantMoment, 13), transferPlanned: false, currency);
                        }
                        else
                        {
                            repo.LendObjectsByNames(ourId, counterpartyId, giveItems, Side(giveMoment, 13),
                                wantItems, Side(wantMoment, 13));
                        }
                    }
                    else
                    {
                        // Мы берём в долг: получение и обязательство вернуть.
                        repo.BorrowObjects(ourId, counterpartyId, wantItems, Side(wantMoment, 13),
                            giveItems, Side(giveMoment, 13));
                    }

                    break;
                }

                // КОММЕНТАРИИ — ПО ОПЕРАЦИИ, КОТОРАЯ ПИШЕТСЯ (замечено пользователем): операция у
                // всех сделок одна — передача-получение (см. OperationVerbs.Transfer), и умолчание
                // её половин — «Передали» / «Получили», как в окнах обмена; действие блока
                // («Обменять») — отдельно. Прежде на операции 11 стояло «[Обменяли]».
                case DealAction.Exchange when giveItems.Count > 0 && wantItems.Count > 0 && giveNow:
                    // Передача и получение одним блоком, с ценой покупки при обмене на деньги.
                    repo.ExchangeWithoutSync(ourId, counterpartyId, parts, Side(giveMoment, gaveOp),
                        wantItems, Side(wantMoment, gotOp), currency);
                    break;

                case DealAction.Exchange when giveItems.Count > 0 && wantItems.Count > 0:
                    // ПЛАНОВАЯ ПЕРЕДАЧА В ОБМЕНЕ — ТОЖЕ ОДНИМ БЛОКОМ «Обменять» (замечено
                    // пользователем): прежде писались две записи — «Передача» и получение.
                    // Цена покупки за деньги — и здесь, как у фактической передачи (тест пользователя № 8).
                    repo.ExchangePlannedByNames(ourId, counterpartyId, giveItems, wantItems,
                        Side(giveMoment, gaveOp), Side(wantMoment, gotOp), 12, mainCurrency: currency);
                    break;

                default:
                {
                    var number = doc.Action == DealAction.Exchange ? 12 : 11;
                    if (giveItems.Count > 0)
                    {
                        if (giveNow)
                        {
                            repo.ExchangeObjects(ourId, counterpartyId, parts, none,
                                Side(giveMoment, gaveOp), Side(giveMoment, gaveOp), number, currency);
                        }
                        else
                        {
                            repo.ExchangePlannedByNames(ourId, counterpartyId, giveItems, noItems,
                                Side(giveMoment, gaveOp), Side(giveMoment, gaveOp), number);
                        }
                    }

                    if (wantItems.Count > 0)
                    {
                        repo.ReceiveObjects(ourId, counterpartyId, wantItems, Side(wantMoment, gotOp));
                    }

                    break;
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            throw new DealFailedException(ex.Message);
        }

        DebugLog.Write($"сделка исполнена: {doc.Action}, тема {doc.Theme:N}, отдано {giveItems.Count}, получено {wantItems.Count}");
    }

    /// <summary>Объект документа → название с одним числом (тип по заполненному полю).</summary>
    public static PlannedExchangeItem ToItem(DealItem item)
    {
        if (item.Quantity is > 0)
        {
            return new PlannedExchangeItem(item.Name.Trim(), 0, item.Quantity.Value);
        }

        if (item.Mass is > 0d)
        {
            return new PlannedExchangeItem(item.Name.Trim(), 1, (decimal)item.Mass.Value);
        }

        return new PlannedExchangeItem(item.Name.Trim(), 2, item.Sum ?? 0m);
    }

    private static DateTime Sec(DateTime v) => v.AddTicks(-(v.Ticks % TimeSpan.TicksPerSecond));
}
