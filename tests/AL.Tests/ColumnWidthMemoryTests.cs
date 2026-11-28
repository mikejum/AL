using System.IO;
using System.Text.RegularExpressions;
using AL.Services;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 141 (решение пользователя, 04.10.2026): ширины столбцов запоминают ВСЕ таблицы, кроме окон действий
/// («Было/Станет», ввод). Смотровые и служебные окна, где столбцы заданы разметкой, получают ключ
/// views:GridStatePersistence.Key – у каждой их таблицы он есть, и ширина переживает закрытие окна.
/// </summary>
[Collection("Настройки программы")]
public sealed class ColumnWidthMemoryTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    /// <summary>Смотровые и служебные окна со столбцами из разметки.</summary>
    private static readonly string[] Viewers =
    {
        "ComplectView", "OperationBreakdownView", "CorrectionDetailView", "DecomposeSelectView",
        "SavedReportsView", "SubjectPickPanel", "MailFoldersView", "FieldsPanel", "OperationFieldsView",
        "PhaseFieldsView", "MeasureUnitsPanel", "DefaultsView", "TraceCompositeView", "DbJournalPanel"
    };

    private static string ViewsDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "AL", "Views");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("src/AL/Views");
    }

    [Fact]
    public void У_каждой_таблицы_смотровых_окон_есть_ключ_ширин()
    {
        var dir = ViewsDir();
        foreach (var view in Viewers)
        {
            var xaml = File.ReadAllText(Path.Combine(dir, view + ".xaml"));
            var code = File.ReadAllText(Path.Combine(dir, view + ".xaml.cs"));
            var grids = Regex.Matches(xaml, @"<DataGrid[\s>]").Count;
            var keyed = System.Xml.Linq.XDocument.Parse(xaml).Descendants()
                            .Count(e => e.Name.LocalName == "DataGrid" && e.Attributes().Any(a =>
                                a.Name.LocalName == "GridStatePersistence.Key" && !string.IsNullOrWhiteSpace(a.Value)))
                        + Regex.Matches(code, @"GridStatePersistence\.Track\(").Count;
            Assert.True(grids > 0 && keyed == grids, $"{view}: таблиц {grids}, с запоминанием ширин {keyed}");
        }
    }

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }
}
