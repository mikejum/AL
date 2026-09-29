using System;
using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Экран с таблицей, которую можно сохранить (кнопка «Сохранить»): отчёты и таблицы
/// «Настройки». Реализующий сам знает, какое представление выгружать.
/// </summary>
public interface IExportableView
{
    /// <summary>Имя по умолчанию для файла сохранения.</summary>
    string ExportTitle { get; }

    /// <summary>Сохранить текущую таблицу в указанные файлы Access и Excel.</summary>
    void ExportCurrent(string accessPath, string excelPath);
}

/// <summary>Общая логика сохранения представления (с учётом фильтра и сортировки).</summary>
internal static class ExportHelper
{
    public static void Run(DataView? view, string title, IReferenceRepository repo, IDialogService dialog,
        string accessPath, string excelPath)
    {
        if (view is null || view.Count == 0)
        {
            dialog.ShowMessage("Нет данных для сохранения.");
            return;
        }

        try
        {
            // КУРСОР ОЖИДАНИЯ. Выгрузка создаёт файл Access (а то и Excel) и переписывает в
            // него всю таблицу; на нескольких тысячах строк это заметные секунды, в течение
            // которых окно выглядит замершим. Курсор снимается ДО сообщения — иначе часы
            // остались бы висеть над модальным окном.
            string report;
            using (AL.Services.UiBusy.Scope())
            {
                report = repo.ExportView(view, title, accessPath, excelPath);
            }

            dialog.ShowMessage(report);

            // ЗЕЛЁНАЯ ВСПЫШКА НА КНОПКЕ «СОХРАНИТЬ» — ПОСЛЕ сообщения, а не до: сообщение
            // модальное и закрыло бы собой мелькающую кнопку. Здесь про кнопку ничего не
            // известно, поэтому зовём без аргумента — подсветится последняя нажатая (UiFlash).
            //
            // И ТОЛЬКО КОГДА ВЫГРУЗКА УДАЛАСЬ. Неудача приходит не исключением, а СТРОКОЙ отчёта
            // («Не удалось: Excel – …»): вспышка после неё говорила «сохранено» ровно тогда,
            // когда не сохранилось ничего.
            if (!report.Contains("Не удалось", StringComparison.Ordinal))
            {
                AL.Views.UiFlash.Ok();
            }
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Ошибка при сохранении.\n{ex.Message}");
        }
    }
}
