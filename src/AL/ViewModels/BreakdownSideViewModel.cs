using System.Data;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Одна сторона «Расшифровки» операции: «По приходу» (Расход=false) или «По расходу»
/// (Расход=true). Содержит таблицу свойств фаз (только просмотр) и браузер
/// объектов этой фазы (таблица/форма, навигация, поиск).
/// </summary>
public sealed partial class BreakdownSideViewModel : ObservableObject
{
    private const string TblPhaseValues = "Значения фазы";

    private readonly IReferenceRepository _repo;
    private int[] _operationIds;

    /// <summary>Сторона передачи-получения: пустая означает «эта половина не наша».</summary>
    private bool _emptySideIsTruth;

    public BreakdownSideViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        int operationId, bool isExpense, string header, int[]? scopeOperationIds = null,
        bool emptySideIsTruth = false)
    {
        _repo = repo;
        _operationIds = scopeOperationIds is { Length: > 0 } ? scopeOperationIds : new[] { operationId };
        IsExpense = isExpense;
        Header = header;
        _emptySideIsTruth = emptySideIsTruth;
        Objects = new BreakdownObjectsViewModel(repo, appState, dialog, operationId, isExpense,
            scopeOperationIds, emptySideIsTruth);
    }

    /// <summary>true — «По расходу», false — «По приходу».</summary>
    public bool IsExpense { get; }

    /// <summary>Подпись ярлыка.</summary>
    public string Header { get; }

    /// <summary>Браузер объектов этой фазы (таблица/форма, навигация, поиск).</summary>
    public BreakdownObjectsViewModel Objects { get; }

    /// <summary>
    /// Свойства фазы в виде «формы»: строки «Поле» → «Значение» (название слева,
    /// значение справа). Только непустые значения.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhaseCharacteristics))]
    [NotifyPropertyChangedFor(nameof(ShowPhases))]
    private DataView? _phasesView;

    /// <summary>Есть ли свойства фаз (заданные в справочнике) для этого направления.</summary>
    public bool HasPhaseCharacteristics => PhasesView is not null && PhasesView.Count > 0;

    /// <summary>
    /// Показывать свойства фазы внутри ярлыка (ниже объектов). Задаётся родителем:
    /// при нескольких фазах — да; при одной фазе свойства уходят в общую нижнюю таблицу.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPhases))]
    private bool _showPhasesInTab = true;

    /// <summary>
    /// Показывать свойства фаз внутри ярлыка (ниже объектов).
    ///
    /// ⚠️ У ПЕРЕДАЧИ-ПОЛУЧЕНИЯ — ТОЛЬКО НА СВОЕЙ СТОРОНЕ. Отдавший ничего не получал, и
    /// приходная фаза принадлежит не ему: показывать ему её свойства значит показывать чужое
    /// (замечено пользователем: «в Стало не нужно показывать доходы»). Своя сторона узнаётся
    /// по объектам: они отобраны по субъекту, и пустая сторона — это чужая.
    /// </summary>
    public bool ShowPhases => ShowPhasesInTab && OwnPhases;

    /// <summary>Свойства этой фазы есть и принадлежат субъекту (у передачи-получения – только своя сторона).</summary>
    public bool OwnPhases => HasPhaseCharacteristics && (!_emptySideIsTruth || HasObjects);

    /// <summary>Есть ли у этой фазы операции объекты (для скрытия неиспользуемого ярлыка).</summary>
    public bool HasObjects => (Objects.View?.Count ?? 0) > 0;

    /// <summary>Другая операция в том же окне (листание «Детализации», 20.10.2026): сторона и её список остаются, Load перечитывает.</summary>
    public void Retarget(int operationId, int[]? scopeOperationIds, bool emptySideIsTruth)
    {
        _operationIds = scopeOperationIds is { Length: > 0 } ? scopeOperationIds : new[] { operationId };
        _emptySideIsTruth = emptySideIsTruth;
        Objects.Retarget(operationId, scopeOperationIds, emptySideIsTruth);
        OnPropertyChanged(nameof(ShowPhases));
        OnPropertyChanged(nameof(OwnPhases));
    }

    public void Load(bool includePhaseFields = true)
    {
        // В исправлении и отмене фазы уже прочитаны хозяином окна и показаны в его таблице.
        if (includePhaseFields) BuildPhases();
        else PhasesView = null;
        Objects.Load();
    }


    private void BuildPhases()
    {
        try
        {
            // ЗНАЧЕНИЯ БЕРЁМ У ДЕЙСТВУЮЩИХ ФАЗ, А НЕ У ТЕХ, ЧТО ЧИСЛЯТСЯ ЗА ОПЕРАЦИЕЙ.
            // Исправление («16») заводит НОВУЮ фазу с новыми значениями и помечает старую
            // устаревшей, а сама старая так и остаётся при своей операции. Читая её напрямую,
            // детализация показывала значения ДО исправления — при том что в списке операций
            // комментарий и свойства уже новые, и окно «Исправить» тоже показывает новые.
            // Три окна давали два разных ответа об одной операции.
            var phaseIds = _repo.GetActualPhaseIds(_operationIds, IsExpense);

            // Фаз этого направления нет вовсе — значений тоже; таблицу полей всё равно строим
            // ниже (со всеми полями справочника и пустыми значениями), как было и прежде.
            var valTable = phaseIds.Count == 0
                ? null
                : _repo.Query(
                    $"SELECT zv.[Поле] AS Fld, zv.[Значение] AS Val " +
                    $"FROM [{TblPhaseValues}] AS zv " +
                    $"WHERE zv.[Фаза] IN ({string.Join(",", phaseIds)})",
                    System.Array.Empty<object?>());

            // fieldId → непустое значение (если фаз несколько — берём последнее непустое).
            var byField = new Dictionary<int, string>();
            if (valTable is not null)
            {
                foreach (DataRow r in valTable.Rows)
                {
                    if (r["Fld"] is null or DBNull)
                    {
                        continue;
                    }

                    var raw = r["Val"] is null or DBNull ? string.Empty : r["Val"].ToString() ?? string.Empty;
                    if (raw.Trim().Length == 0)
                    {
                        continue; // пустые значения не показываем
                    }

                    byField[Convert.ToInt32(r["Fld"])] = raw;
                }
            }

            // «Форма»: по строке на КАЖДУЮ свойство фазы, заданную в справочнике
            // для этого направления (приход/расход) — даже с пустым значением.
            var table = new DataTable();
            table.Columns.Add("Поле", typeof(string));
            table.Columns.Add("Значение", typeof(string));

            // Участники хранятся как ключи субъектов в служебных полях фазы.
            // В детализации показываем имя и ту же подпись, что в окне выполнения.
            foreach (var party in _repo.GetPhaseFields(IsExpense, includeHidden: true).Where(f => DealParty.IsParty(f.Name)))
            {
                if (!byField.TryGetValue(party.Id, out var value) || string.IsNullOrWhiteSpace(value)) continue;
                var caption = party.Name.Trim() switch
                {
                    DealParty.Senders => "Отправитель",
                    DealParty.Receivers => "Получатель",
                    DealParty.Consumers => "Потребитель",
                    _ => party.Name
                };
                var name = int.TryParse(value, out var subjectId) ? _repo.GetSubjectById(subjectId)?.Name ?? value : value;
                table.Rows.Add(caption, name);
            }

            foreach (var f in _repo.GetPhaseFields(IsExpense))
            {
                var val = byField.TryGetValue(f.Id, out var v) ? v : string.Empty;
                var row = table.NewRow();
                row["Поле"] = string.IsNullOrWhiteSpace(f.Name) ? $"Поле {f.Id}" : f.Name.Trim();
                row["Значение"] = val;
                table.Rows.Add(row);
            }

            PhasesView = table.DefaultView;
        }
        catch
        {
            PhasesView = null;
        }
    }
}
