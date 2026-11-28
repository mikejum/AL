using System.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// КНОПКА-СПИСОК ОТЧЁТОВ «ТРАССИРОВКИ» в «1. Объекты» (решение пользователя, 13.10.2026; прежде – временная кнопка «Трассировка»
/// с окном настройки): справа от кнопки действий (14.10.2026); объекты – по общим правилам окна выбора (нижняя таблица, иначе
/// выделенные строки), отчёт – сохранённый в пункте «2. Трассировка»; строится сразу, без настройки.
/// ТОЛЬКО ОДИН ОБЪЕКТ (решение пользователя, 20.10.2026; с 14.10.2026 было: несколько – общим итогом, с Ctrl – все объекты окна).
/// </summary>
public partial class CurrentObjectsViewModel
{
    /// <summary>Отказ при нескольких объектах (текст пользователя, 20.10.2026).</summary>
    public const string SingleObjectMessage = "Трассировка работает с одним объектом.";

    /// <summary>Кнопка видна только в окне выбора «1. Объекты».</summary>
    public bool ShowsTraceButton => Host is ObjectChooserViewModel;

    /// <summary>
    /// Построить отчёт «Трассировки» по взятым объектам; <paramref name="all"/> – по всем объектам окна (отрицательные пропускаются:
    /// в иерархии только поступление).
    /// </summary>
    /// <returns>true – отчёт построен и ничего не нашёл (окна итога нет – окно выбора возвращается на «Текущие объекты»).</returns>
    public bool RunTrace(IReadOnlyList<DataRowView> rows, SavedTraceReport report, bool all = false)
    {
        if (_jumpShell is null)
        {
            return false;
        }

        if (all)
        {
            rows = View?.Cast<DataRowView>().Where(r => !IsRowNegative(r)).ToList() ?? new List<DataRowView>();
        }

        rows = rows.Where(r => r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull)).ToList();
        if (rows.Count == 0)
        {
            Dialog.ShowMessage(Lang.T(all
                ? "В окне нет объектов для трассировки."
                : "Выберите объект: выделите строку либо положите её в окно выбора."));
            return false;
        }

        // ОТРИЦАТЕЛЬНЫЙ ОБЪЕКТ НЕ ТРАССИРУЕТСЯ (решение пользователя, 14.10.2026): в иерархии – только поступление, выбытие не отображается.
        if (rows.Any(IsRowNegative))
        {
            Dialog.ShowMessage(Lang.T("Трассировка отрицательного объекта не выполняется."));
            return false;
        }

        var ids = rows.Select(r => Convert.ToInt32(r["ID"])).Distinct().ToList();

        // ОДИН ОБЪЕКТ (решение пользователя, 20.10.2026): по нескольким отчёт не строится. Параметр all остался для прежних вызовов.
        if (ids.Count > 1)
        {
            Dialog.ShowMessage(Lang.T(SingleObjectMessage));
            return false;
        }
        string NameOf(DataRowView r) => r.Row.Table.Columns.Contains("Название") ? r["Название"]?.ToString()?.Trim() ?? string.Empty : string.Empty;
        var name = ids.Count == 1 ? NameOf(rows[0]) : NameOf(rows[0]) + Lang.T(" и ещё ") + (ids.Count - 1);
        // Граница обхода вниз – дата-время панели окна (решение пользователя, 25.10.2026).
        return new TraceSetupViewModel(Repo, AppState, Dialog, _jumpShell, ids[0], name, report, ids) { Moment = FilterMoment() }.RunSaved();
    }
}
