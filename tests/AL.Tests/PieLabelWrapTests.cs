using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 466 (замечание пользователя, 23.10.2026): длинные подписи долей круговой обрезались краем области диаграммы – справа и
/// слева. Подпись переносится по словам под место до края, слово длиннее места – по буквам.
/// </summary>
[Collection("Настройки программы")]
public sealed class PieLabelWrapTests
{
    // Ширина строки – 7 точек на знак: проверяется сам перенос, а не шрифт.
    private static double Width(string t) => t.Length * 7;

    [Fact]
    public void Тест466_перенос_по_словам_и_по_буквам()
    {
        Assert.Equal("Анна: 1 240 (38%)", WrappingPieSeries.Wrap("Анна: 1 240 (38%)", 200, Width));

        var lines = WrappingPieSeries.Wrap("Мебельный гарнитур полный: 330 (12%)", 100, Width).Split('\n');
        Assert.True(lines.Length > 1);
        Assert.All(lines, l => Assert.True(Width(l) <= 100, l));
        Assert.Equal("Мебельный гарнитур полный: 330 (12%)", string.Join(" ", lines));

        var cut = WrappingPieSeries.Wrap("Сверхдлинноеназваниеобъекта", 70, Width).Split('\n');
        Assert.All(cut, l => Assert.True(Width(l) <= 70, l));
        Assert.Equal("Сверхдлинноеназваниеобъекта", string.Concat(cut));
    }

    [Fact]
    public void Тест466_узкая_круговая_рисуется()
    {
        UiThread.Run(() =>
        {
            var data = new ChartData(ChartKind.Pie, "Отчёт", "Всё", new[]
            {
                new ChartSlice("Мебельный гарнитур полный", 330, "330", 0),
                new ChartSlice("Мебельный гарнитур 2", 330, "330", 1),
                new ChartSlice("Табуретка обыкновенная деревянная", 120, "120", 2),
                new ChartSlice("Стол письменный двухтумбовый", 90, "90", 3)
            }, string.Empty);
            var png = ReportChartView.Png(data, 320, 300, 11);
            Assert.NotEmpty(png);
            var dir = Environment.GetEnvironmentVariable("AL_CHART_PNG");
            if (!string.IsNullOrEmpty(dir)) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "pie466.png"), png);
            var narrow = ReportChartView.Png(data, 220, 260, 11);
            Assert.NotEmpty(narrow);
            if (!string.IsNullOrEmpty(dir)) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "pie466n.png"), narrow);
        });
    }
}
