using System;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Отменить», первый экран: тот же список операций, что и в «Текущих
/// операциях», но с кнопкой «Отменить». Операция выбирается одна — та, на которой
/// стоит курсор. Отмена возможна, только если созданные операцией объекты ещё в наличии.
/// </summary>
public sealed class UndoOperationsViewModel : CurrentOperationsViewModel
{
    private readonly IShellHost _shell;

    public UndoOperationsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    /// <summary>Окно ВЫБОРА операции: фильтр встаёт на «сейчас» — отменяют состоявшееся,
    /// а не всё подряд (у списка «Операции» момент уведён в будущее).</summary>
    protected override DateTime DefaultFilterMoment => AppClock.Now;

    public override string Title => "16. Отменить";

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "16. Отменить операцию";

    /// <summary>
    /// Нельзя отменять операцию отмены (17) и операцию исправления (16): у исправления нет
    /// собственных созданных объектов. Проверяем УЖЕ при перетаскивании — тогда ободок
    /// пункта загорается красным, а не зелёным с последующим отказом.
    /// </summary>
    public override bool Accepts(int operationNumber) => operationNumber is not (16 or 17);

    /// <summary>Перетащенная операция идёт в собственное действие экрана, а не в детализацию.</summary>
    public override bool RunDroppedAction() => RunAction();

    /// <summary>Перетаскивание объекта (встать на операцию-создателя) — только в «Текущих
    /// операциях». Здесь объект принимается иначе — см. UndoesDroppedObject.</summary>
    public override bool LocatesDroppedObject => false;

    /// <summary>
    /// Объект, бро́шенный на «Отменить», сразу ведёт к отмене ТОЙ операции, которой он создан.
    ///
    /// ВЫКЛЮЧЕНО (решение пользователя, 22.09.2026): к операции объекта ведёт кнопка
    /// «Посмотреть операцию», а оттуда операцию и отменяют. Перетаскивание самой операции на
    /// «Отменить» остаётся (см. AcceptsDroppedOperations).
    /// </summary>
    public override bool UndoesDroppedObject => false;

    public override string HeaderText => Step(1, "Выбрать текущую операцию");

    public override bool ShowBreakdownButton => false;

    public override bool ShowActionButton => true;

    public override string ActionText => "Выбрать для отмены";

    /// <summary>Открыть окно отмены для выбранной операции.</summary>
    public override bool RunAction()
    {
        var row = SelectedRow;
        if (row is null)
        {
            Dialog.ShowMessage("Выберите операцию.");
            return false;
        }

        if (!row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            return false;
        }

        // Отменять операцию отмены (17) и операцию исправления (16) нельзя: у исправления
        // нет собственных созданных объектов — его отмена показывала пустую таблицу.
        if (row.Row.Table.Columns.Contains("Номер операции") &&
            row["Номер операции"] is not (null or DBNull) &&
            Convert.ToInt32(row["Номер операции"]) is 17 or 16)
        {
            var num = Convert.ToInt32(row["Номер операции"]);
            Dialog.ShowMessage(num == 16
                ? "Операцию исправления нельзя отменить."
                : "Операцию отмены нельзя отменить.");
            return false;
        }

        var selectedId = Convert.ToInt32(row["ID"]);

        // Авто-операцию отменять напрямую нельзя — перенаправляемся на пользовательскую операцию блока.
        int operationId;
        bool wasAuto;
        try
        {
            operationId = Repo.ResolveUndoOperation(selectedId, out wasAuto);
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось определить операцию для отмены.\n{ex.Message}");
            return false;
        }

        if (wasAuto)
        {
            Dialog.ShowMessage("Авто-операции выполняются Системой. Для их отмены необходимо изменить "
                + "пользовательскую операцию, в которую вы перенаправляетесь.");
        }

        // Если операция ПОСЛЕДНЯЯ (её объекты в наличии) — обычная отмена. Иначе есть потомки:
        // предлагаем каскад (если цепочка «чистая»), спросив разрешение; грязную цепочку отклоняем.
        IReadOnlyList<int>? cascadeBlocks = null;
        try
        {
            if (!Repo.CanUndoOperation(operationId, out var reason))
            {
                if (!Repo.CanCascadeUndo(operationId, out var cascadeReason, out var chain))
                {
                    Dialog.ShowMessage(cascadeReason ?? reason ?? "Операцию нельзя отменить.");
                    return false;
                }

                if (chain.Count > 1)
                {
                    if (!Dialog.Confirm(CascadeQuestion(chain.Count - 1)))
                    {
                        return false;
                    }

                    cascadeBlocks = chain;
                }
            }
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось проверить возможность отмены.\n{ex.Message}");
            return false;
        }

        var editor = new UndoOperationViewModel(Repo, AppState, Dialog, _shell, operationId, cascadeBlocks);
        if (!editor.Load())
        {
            return false;
        }

        if (_shell.ShowModal(editor) != true)
        {
            return false;
        }

        // Момент отбора имеет точность до минуты, а отмена только что записана —
        // сдвигаем его на «сейчас», иначе новая операция не попадёт в список.
        ResetFilterMoment();
        return true;
    }

    /// <summary>
    /// ВОПРОС О КАСКАДНОЙ ОТМЕНЕ. Число последующих операций НЕ ПОСТОЯННО: это длина цепочки
    /// без самой отменяемой операции, то есть единица и больше. Поэтому число СКЛОНЯЕТСЯ:
    /// «одну последующую операцию», «2 последующие операции», «5 последующих операций».
    ///
    /// Прежде тут стояло «{n} последующ(их) операц(ий)»: скобки в тексте сообщения человеку
    /// читать незачем, а вдобавок такая строка не переводилась вовсе — словарь ищет сообщение
    /// ЦЕЛИКОМ, и число делало его неповторимым. Теперь при одной операции строка постоянная,
    /// при прочих — шаблон с подстановкой (Lang.F), и переводятся оба вида.
    ///
    /// Возвращаем текст УЖЕ НА ТЕКУЩЕМ ЯЗЫКЕ; повторный перевод в Dialog.Confirm ничего не
    /// найдёт и оставит строку как есть.
    /// </summary>
    private static string CascadeQuestion(int count)
    {
        const string Head = "Операция не последняя: чтобы её отменить, придётся отменить и ";
        const string Tail = " в цепочке. Отменить всю цепочку?";

        if (count == 1)
        {
            return Lang.T(Head + "одну последующую операцию" + Tail);
        }

        // Правило русского счёта — по последней цифре, кроме чисел от 11 до 14:
        // «21 операцию», «2 операции», но «12 операций» и «25 операций».
        var hundred = count % 100;
        var last = count % 10;
        var teen = hundred is >= 11 and <= 14;

        var form = !teen && last == 1 ? "{0} последующую операцию"
            : !teen && last is >= 2 and <= 4 ? "{0} последующие операции"
            : "{0} последующих операций";

        return Lang.F(Head + form + Tail, count);
    }
}
