using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// ИНДИВИДУАЛЬНЫЕ НАСТРОЙКИ КОНТРАГЕНТА (решение пользователя) — окно из справочника субъектов,
/// ярлык «Чужие».
///
/// Общие настройки (папки корреспонденции и два правила приёма) годятся, пока контрагент один.
/// С несколькими выходит неудобно: переписка со всеми валится в одну папку, а работать с разными
/// людьми может требоваться по-разному. Поэтому общие остаются общими, а здесь выбирают:
/// «использовать общие» (по умолчанию) либо «настроить индивидуально».
///
/// НАСТРОЕННОЕ НЕ СТИРАЕТСЯ при возврате к общим: переключился туда-обратно — ничего не потерял.
/// </summary>
public sealed partial class SubjectSettingsViewModel : ObservableObject
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _subjectId;
    private readonly string _subjectName;

    public SubjectSettingsViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        int subjectId, string subjectName)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _subjectId = subjectId;
        _subjectName = subjectName;

        var data = repo.GetSubjectSettings(subjectId);
        _individual = data.Individual;
        // ПУСТЫЕ СТРОКИ ПАПОК ЗАПОЛНЯЮТСЯ ОБЩИМИ ЗНАЧЕНИЯМИ из «Корреспонденции» (решение
        // пользователя, 08.09.2026): человек видит, откуда отталкиваться, и правит путь, а не
        // набирает его с нуля.
        _incoming = string.IsNullOrWhiteSpace(data.Incoming) ? DownloadFolder.Incoming : data.Incoming;
        _outgoing = string.IsNullOrWhiteSpace(data.Outgoing) ? DownloadFolder.Outgoing : data.Outgoing;
        _rename = data.Rename;
        _createFields = data.CreateFields;
        _sync = data.Sync;
    }

    public IShellHost Shell => _shell;

    public string HeaderText
        => Lang.F("Индивидуальные настройки: контрагент «{0}»", _subjectName);

    /// <summary>Настроено индивидуально. Обратная сторона — <see cref="UseCommon"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseCommon))]
    private bool _individual;

    /// <summary>Вторая радиокнопка пары: брать общие настройки (значение по умолчанию).</summary>
    public bool UseCommon
    {
        get => !Individual;
        set
        {
            // Снятие отметки приходит от самой группы — на него не отзываемся, иначе выбор
            // тут же отменялся бы.
            if (value)
            {
                Individual = false;
            }
        }
    }

    /// <summary>Папка, куда приходят письма ЭТОГО контрагента (пусто — общая).</summary>
    [ObservableProperty]
    private string _incoming = string.Empty;

    /// <summary>Папка, куда кладутся письма ЭТОМУ контрагенту (пусто — общая).</summary>
    [ObservableProperty]
    private string _outgoing = string.Empty;

    /// <summary>
    /// При получении объекта с другими свойствами: да — принимать под другим названием,
    /// нет — записывать за объектом наши свойства. Пара радиокнопок, как в «Параметрах системы».
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeepOurProperties))]
    private bool _rename;

    /// <summary>Вторая радиокнопка пары: записывать за объектом наши свойства.</summary>
    public bool KeepOurProperties
    {
        get => !Rename;
        set
        {
            if (value)
            {
                Rename = false;
            }
        }
    }


    /// <summary>
    /// Синхронизировать ли учёт С ЭТИМ контрагентом. Действует, только когда выбрано
    /// «настроить индивидуально»; иначе берётся общая настройка «Параметров системы».
    /// </summary>
    [ObservableProperty]
    private bool _sync;
    /// <summary>Создавать новые свойства, указанные в документах этого контрагента.</summary>

    [ObservableProperty]
    private bool _createFields;

    /// <summary>
    /// СВОЙСТВО С НЕЛАДНЫМ ЗНАЧЕНИЕМ после отказа <see cref="TryCommit"/> (nameof(Incoming) либо
    /// nameof(Outgoing)); null — отказа по значению не было. Поля здесь — обычные поля ввода, а не
    /// таблица, и общий FieldFocus до них не дотягивается: курсор на путь ставит окно, а модель
    /// лишь говорит, на который (общее правило «ошибка → курсор на значение»).
    /// </summary>
    public string? InvalidField { get; private set; }

    /// <summary>
    /// Записать. Несуществующую папку не принимаем: пользователь мог ошибиться в имени, а тихо
    /// заведённая папка-опечатка нашлась бы не скоро (то же правило, что в «Корреспонденции»).
    /// </summary>
    public bool TryCommit()
    {
        InvalidField = null;
        if (Individual)
        {
            if (!DownloadFolder.IsValid(Incoming))
            {
                InvalidField = nameof(Incoming);
                _dialog.ShowMessage("Папка входящих не найдена. Проверьте путь.");
                return false;
            }

            if (!DownloadFolder.IsValid(Outgoing))
            {
                InvalidField = nameof(Outgoing);
                _dialog.ShowMessage("Папка исходящих не найдена. Проверьте путь.");
                return false;
            }
        }

        try
        {
            _repo.SaveSubjectSettings(_subjectId,
                new SubjectSettingsData(Individual, Incoming ?? string.Empty, Outgoing ?? string.Empty,
                    Rename, CreateFields, Sync));
            return true;
        }
        catch (System.Exception ex)
        {
            _dialog.ShowError($"Не удалось записать настройки.\n{ex.Message}");
            return false;
        }
    }
}
