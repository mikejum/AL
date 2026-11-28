using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>
/// ОКНО НАЗВАНИЯ ФОРМЫ – ОДНО НА ВСЕ СЛУЧАИ (решение пользователя, 16.10.2026): «Добавить форму» в списке форм и первое сохранение
/// формы без имени («Настроить» с Ctrl либо без выделенной) – окно записи с одним полем «Название»; повтор или пустое – сообщение,
/// окно остаётся. Прежде форма без имени спрашивала название простым окном ввода строки.
/// </summary>
public static class FormNameWindow
{
    /// <summary>Для тестов: вместо окна – ответы по очереди (null – «Назад»); проверка названия та же.</summary>
    public static Func<string?>? Answers;

    /// <summary>Годное название (нормализованное) либо null – «Назад».</summary>
    public static string? Ask(IShellHost shell, IDialogService dialog, string helpTopic)
    {
        if (Answers is { } answers)
        {
            while (true)
            {
                if (answers() is not { } raw)
                {
                    return null;
                }

                if (Check(dialog, raw) is { } ok)
                {
                    return ok;
                }
            }
        }

        string? accepted = null;
        var panel = new TabbedAddPanel(
            shell,
            dialog,
            "Добавить форму",
            new List<ObjectTab> { new(new List<FieldEntry> { new() { Name = "Название", Value = string.Empty } }, null, "Форма") },
            () => new List<FieldEntry> { new() { Name = "Название", Value = string.Empty } },
            "Название",
            operationFields: null,
            commit: (data, _) =>
            {
                accepted = Check(dialog, data.Count > 0 ? data[0].Fields.FirstOrDefault()?.Value : null);
                return accepted is not null;
            },
            singleRecord: true,
            okText: "Сохранить",
            helpTopic: helpTopic);

        shell.ShowModal(panel);
        return accepted;
    }

    /// <summary>Проверить название; годное – нормализованное, иначе null (сообщение показано).</summary>
    public static string? Check(IDialogService dialog, string? newName)
    {
        var name = TextNorm.Normalize(newName ?? string.Empty);
        if (FormStore.NameError(name) is { } error)
        {
            dialog.ShowMessage(error);
            return null;
        }

        return name;
    }
}
