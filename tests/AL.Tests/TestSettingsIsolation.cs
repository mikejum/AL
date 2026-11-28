using System.IO;
using System.Runtime.CompilerServices;
using AL.Services;

namespace AL.Tests;

/// <summary>
/// НАСТРОЙКИ ТЕСТОВ – ВО ВРЕМЕННОЙ ПАПКЕ (решение пользователя, 05.10.2026). Прежде тесты, менявшие основную
/// валюту, ширины столбцов, отчёты и т. п., сохраняли НАСТОЯЩИЙ settings.json пользователя: так в его
/// основную валюту попал «RUB», а программа завела его в словарь валют. Теперь при загрузке сборки тестов
/// файл настроек уводится в свою папку прогона – до первого обращения к UserSettings.Current; там – копия
/// настоящего settings.json (поведение тестов прежнее), запись идёт только в копию; папка удаляется при выходе.
/// </summary>
internal static class TestSettingsIsolation
{
    [ModuleInitializer]
    internal static void Init()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AL.Tests.settings", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        // ИСХОДНЫЕ НАСТРОЙКИ – КОПИЯ НАСТОЯЩИХ: многие тесты всегда шли на настройках пользователя
        // («Принудительный расчёт трудовой стоимости», показ «Рв» и т. п.) и на умолчаниях падают. Копия даёт
        // прежнее поведение, а пишут тесты только в неё – настоящий файл больше не меняется.
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AL", "settings.json");
        try
        {
            if (File.Exists(real))
            {
                File.Copy(real, Path.Combine(dir, "settings.json"), overwrite: true);
            }
        }
        catch
        {
            // не скопировалось – тесты начнут с умолчаний
        }

        UserSettings.DirectoryOverride = dir;

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // занято или уже удалено – останется во временной папке
            }
        };
    }
}
