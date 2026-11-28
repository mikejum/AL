using System.IO;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 487. CTRL+№ ОКНА ВЫБОРА – АВТОПОВТОР НЕ ЦИФРА (ошибка пользователя, 26.10.2026: «горячие клавиши начали барахлить – некоторые
/// комбинации не работают или работают с огромным замедлением»). Воспроизведено на копии программы нажатиями клавиатуры: Ctrl+1,
/// удержанный дольше полсекунды, давал переход на «11», затем снова на «1» (журнал: «переход: 8. Изменить», «переход: Текущие
/// объекты»); Ctrl+2 – «22» (с 26.10.2026 – «Потребить»). Набор номера – DigitSequence (MainWindow.ActionKeys); главное окно в тестах
/// не строится – правило проверяется на нём, подключение закреплено исходником.
/// </summary>
public sealed class ActionKeyRepeatTests
{
    private static bool Tens(int first) => first is 1 or 2;   // пунктов больше двадцати: ждут единица и двойка

    [Fact]
    public void Тест487_автоповтор_первой_цифры_не_даёт_двузначного_номера()
    {
        var s = new DigitSequence();
        Assert.Equal(DigitOutcome.Wait, s.Press(1, false, Tens).Outcome);
        Assert.Equal(DigitOutcome.Ignore, s.Press(1, true, Tens).Outcome);   // автоповтор «1» – не «11»
        Assert.Equal(DigitOutcome.Ignore, s.Press(1, true, Tens).Outcome);
        Assert.True(s.Waiting);
        Assert.Equal(1, s.Finish());                                          // отпустили Ctrl – пункт 1
        Assert.False(s.Waiting);

        Assert.Equal(DigitOutcome.Wait, s.Press(2, false, Tens).Outcome);
        Assert.Equal(DigitOutcome.Ignore, s.Press(2, true, Tens).Outcome);   // не «22»
        Assert.Equal(2, s.Finish());
    }

    [Fact]
    public void Тест487_вторая_цифра_и_однозначные()
    {
        var s = new DigitSequence();
        Assert.Equal(DigitOutcome.Wait, s.Press(1, false, Tens).Outcome);
        var two = s.Press(4, false, Tens);
        Assert.Equal((DigitOutcome.Jump, 14, 1), (two.Outcome, two.Number, two.Fallback));
        Assert.Null(s.Finish());

        var five = s.Press(5, false, Tens);
        Assert.Equal((DigitOutcome.Jump, 5), (five.Outcome, five.Number));
        Assert.Equal(DigitOutcome.Ignore, s.Press(5, true, Tens).Outcome);   // удержанная «5» – пункт уже выбран
        Assert.Equal(DigitOutcome.NotOurs, s.Press(0, false, Tens).Outcome);
    }

    [Fact]
    public void Тест487_окно_пропускает_автоповтор()
    {
        var keys = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AL", "Views", "MainWindow.ActionKeys.cs"));
        Assert.Contains("_actionKeys.Press(digit, e.IsRepeat", keys);
        Assert.Contains("if (e.IsRepeat)", keys);

        var main = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AL", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("Автоповтор удержанной цифры", main);   // Alt+№ меню – то же правило
    }

    private static string SourceRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "AL.sln")))
            {
                return d.FullName;
            }
        }

        throw new InvalidOperationException("Не найден корень исходников.");
    }
}
