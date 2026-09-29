using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Разрезать»: список текущих **элементарных** объектов; для разрезания
/// выбирается ровно один объект (проверяется на наличие). По кнопке открывается окно
/// разрезания. Составные объекты здесь не делятся — это работа «Разобрать».
/// </summary>
public class SplitObjectsViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public SplitObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "3. Разрезать";

    // Столбца «Контрагент» здесь НЕТ: обязательства сюда не попадают (отбор «не обязательства»),
    // а у фактического объекта контрагент пуст по правилу Системы — поле означает лицо, с
    // которым есть ОБЯЗАТЕЛЬСТВО, и после исполнения обещания затирается.

    /// <summary>Подпись только в левом меню (заголовок окна и прочее — по <see cref="Title"/>).</summary>
    public override string MenuTitle => "3. Разрезать на части";

    /// <summary>Экран принимает перетаскивание: он умеет работать с выбранными объектами.</summary>
    public override bool AcceptsDroppedObjects => true;

    // «Разрезать» РАЗРЕШЕНО денежным объектам: у них делится номинал (пропорционально, как
    // масса) — по смыслу это то же разрезание. Деньги показываются в списке и принимаются
    // перетаскиванием (AllowsMoney = true из базового класса). Наследник «Разделить» (деление
    // по количеству) деньгам, наоборот, запрещён.

    /// <summary>
    /// Денежный ли объект: есть номинал и нет количества/массы. Номинал сверяем с нулём НА
    /// НЕРАВЕНСТВО: у обязательства (планового выбытия) он отрицательный, и проверка «&gt; 0»
    /// не считала такой объект денежным — он проваливался в отбор по количеству.
    /// </summary>
    protected static bool IsMoneyInfo(MergeObjectInfo info)
        => (info.Sum ?? 0m) != 0m && (info.Quantity ?? 0) == 0 && Math.Abs(info.Mass ?? 0d) < 1e-9;

    /// <summary>Сообщение, когда денежный объект операции НЕ подходит (используется при AllowsMoney=false).</summary>
    protected virtual string MoneyRejectMessage => "денежный объект здесь не делится.";

    public override string HeaderText => Step(1, "Выбрать текущий объект");

    /// <summary>
    /// Разделяются текущие **элементарные** объекты. Отбор по количеству показан и
    /// заблокирован на панели: «Разрезать» — «=1» (масса делится), «Разделить» — «>1»
    /// (делится количество).
    /// </summary>
    /// ОТРИЦАТЕЛЬНЫХ ЗДЕСЬ БЫТЬ НЕ ДОЛЖНО (решение пользователя, 16.09.2026, по тесту № 40):
    /// прежнее «≤ 1» приводило в список и плановые выбытия (их количество со знаком минус),
    /// которых операция всё равно не примет. Отбор «0 ≤ К ≤ 1» — то же «≤ 1», но без минусов.
    protected override string? LockedQuantity => "0..1";

    /// <summary>Допустимо ли данное количество для этой операции (для проверки при выборе).</summary>
    protected virtual bool QuantityAllowed(int quantity) => quantity is >= 0 and <= 1;

    /// <summary>Сообщение при недопустимом количестве.</summary>
    protected virtual string QuantityRejectMessage =>
        "«Разрезать» делит объект в количестве 1 (по массе). " +
        "Для количества больше одного используйте «Разделить».";

    /// <summary>
    /// ТОЛЬКО НЕ ОБЯЗАТЕЛЬСТВА. Обязательство передаётся в том виде, в котором обещано:
    /// пообещал объект А — вернуть должен А, а не Б и В. Поэтому обещанное не режут, не делят,
    /// не сплавляют, не расплавляют, не раскладывают и не разбирают. Отбор «Пл» навязан и виден
    /// на панели перечёркнутым значком обязательства.
    /// </summary>
    protected override int? LockedPlanned => PlannedNotObligation;

    /// <summary>Открывать окно операции в режиме деления по количеству («Разделить»).</summary>
    protected virtual bool DivideByCount => false;

    // ОБЯЗАТЕЛЬСТВА ЗДЕСЬ НЕ ДЕЛЯТСЯ. Правило пользователя: обязательство передаётся в том
    // виде, в котором было обещано, — пообещал объект А, вернуть должен А, а не Б и В.
    // Отбор «Пл» в этих окнах поэтому навязан: «не обязательства».


    /// <summary>
    /// Экран операции: фильтр всегда от текущего времени. Иначе только что добавленный
    /// объект не попадает в прежнее окно и выглядит пропавшим.
    /// </summary>
    protected override bool RememberFilter => false;

    /// <summary>
    /// Нижней таблицы выбора здесь нет: объект всегда один, он выбирается двойным
    /// щелчком или Enter.
    /// </summary>
    public override bool IsMergeable => false;

    public override bool PickSingle => true;


    public override string MergeActionText => "Выбрать для разрезания";

    public override string MergeActionTooltip => "Разрезать выбранный объект на части";

    /// <summary>Разделяется ровно один объект — в таблицу выбора больше одного не добавить.</summary>
    public override int MaxChosen => 1;

    /// <summary>Точная причина, почему объект не годится «Разрезать»/«Разделить».</summary>
    protected override string? SuitabilityHint(MergeObjectInfo info)
    {
        // СОСТАВНОЙ ОБЪЕКТ РЕЗАТЬ МОЖНО (запрет снят): здесь его больше не отвергаем.
        // Предупреждение о потере структуры выдаётся при переходе во второе окно
        // (см. RunSelectionAction).

        // Денежный объект: «Разрезать» — можно (делится номинал); «Разделить» — нельзя.
        if (IsMoneyInfo(info))
        {
            return AllowsMoney ? null : $"Объект «{info.Name}» – {MoneyRejectMessage}";
        }

        var qty = info.Quantity ?? 1;
        if (!QuantityAllowed(qty))
        {
            return $"Объект «{info.Name}» в количестве {qty}. " + QuantityRejectMessage;
        }

        return null;
    }

    /// <summary>Составной ли объект (по базе, а не по строке списка: столбца может не быть).</summary>
    private bool IsComposite(int id)
    {
        try
        {
            return Repo.GetObjectsInfo(new[] { id }).FirstOrDefault()?.Composite == true;
        }
        catch
        {
            return false; // не удалось прочитать — не мешаем работе, предупреждения просто не будет
        }
    }

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        var ids = new List<int>();
        if (rows is not null)
        {
            foreach (var row in rows)
            {
                if (!row.Row.Table.Columns.Contains("ID"))
                {
                    continue;
                }

                var v = row["ID"];
                if (v is null or DBNull)
                {
                    continue;
                }

                ids.Add(Convert.ToInt32(v));
            }
        }

        if (ids.Count != 1)
        {
            Dialog.ShowMessage(
                $"Нужен ровно один объект, а {ChosenCountWords(ids.Count)}. "
                    + (ids.Count == 0
                        ? "Поместите в нижнюю таблицу один объект."
                        : "Оставьте в нижней таблице один объект."));
            return false;
        }

        // Тип выбранного объекта: денежный делится «как разрезание» (пропорционально
        // номиналу), режим деления по количеству к деньгам неприменим.
        var qtyCell = rows[0].Row.Table.Columns.Contains("Количество") ? rows[0]["Количество"] : null;
        var quantity = qtyCell is null or DBNull ? 1 : Convert.ToInt32(qtyCell);
        var sumCell = rows[0].Row.Table.Columns.Contains("Сумма") ? rows[0]["Сумма"] : null;
        var massCell = rows[0].Row.Table.Columns.Contains("Масса") ? rows[0]["Масса"] : null;
        var nominal = sumCell is null or DBNull ? 0m : Convert.ToDecimal(sumCell);
        var massVal = massCell is null or DBNull ? 0d : Convert.ToDouble(massCell);
        var isMoney = nominal != 0m && quantity == 0 && Math.Abs(massVal) < 1e-9;

        // Проверка количества: для НЕденежных — «Разрезать» 1 шт., «Разделить» > 1.
        // Денежный проверку количества не проходит (у него количество 0) — ему она не нужна.
        if (!isMoney && !QuantityAllowed(quantity))
        {
            Dialog.ShowMessage(QuantityRejectMessage);
            return false;
        }

        // РАЗРЕЗАНИЕ СОСТАВНОГО ОБЪЕКТА — ЕДИНСТВЕННАЯ НАСТОЯЩАЯ ПОТЕРЯ СТРУКТУРЫ (правило
        // пользователя, 10.09.2026): какая часть в какой кусок попала, из базы не выводится, и
        // ни вложенности, ни вещественности у кусков потом не установить. Спрашиваем ДО второго
        // окна: после записи возвращать нечего.
        //
        // «Разделить по количеству» (DivideByCount) сюда не входит: там делится КУЧА, и каждая
        // штука остаётся тем же объектом со своим составом (см. SplitKeepsComposition).
        if (!DivideByCount && IsComposite(ids[0])
            && !Dialog.Confirm("Вы выбрали составной объект. Если его разрезать, он навсегда "
                + "утеряет внутреннюю (составную и вещественную) структуру. Продолжить?"))
        {
            return false;
        }

        var editor = new SplitOperationViewModel(Repo, AppState, Dialog, _shell, ids[0], DivideByCount && !isMoney);
        if (!editor.Load())
        {
            return false;
        }

        var ok = _shell.ShowModal(editor);
        if (ok == true)
        {
            Load();
            return true;
        }

        return false;
    }
}
