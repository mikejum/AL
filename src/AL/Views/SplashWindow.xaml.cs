using System.Reflection;
using System.Windows;
using System.Windows.Media.Animation;
using AL.Services;

namespace AL.Views;

/// <summary>
/// ЗАСТАВКА ПРИ ОТКРЫТИИ ПРОГРАММЫ (просьба пользователя, 11.10.2026; из трёх образцов выбрана «Слоновая кость»): видна, пока
/// программа поднимает базу и строит главное окно; при обычном старте убирается вместе с появлением окна входа, не раньше
/// <see cref="MinShown"/>. Текст – пользователя: «Система естественного учета», «версия от [дата последней сборки]».
/// </summary>
public partial class SplashWindow : Window
{
    /// <summary>Наименьшее время показа.</summary>
    public static readonly TimeSpan MinShown = TimeSpan.FromSeconds(1.2);

    private readonly DateTime _shownAt = DateTime.Now;

    public SplashWindow()
    {
        InitializeComponent();
        Subtitle.Text = Lang.T(Subtitle.Text);
        VersionText.Text = Lang.F("версия от {0}", BuildDate);
        Loaded += (_, _) => ((Storyboard)Resources["Dots"]).Begin(this, true);
    }

    /// <summary>
    /// ДАТА ПОСЛЕДНЕЙ СБОРКИ (ДД.ММ.ГГГГ) – вшита при компиляции (AL.csproj, AssemblyMetadata «BuildDate»); нет её – дата файла
    /// программы.
    /// </summary>
    public static string BuildDate
    {
        get
        {
            var assembly = typeof(SplashWindow).Assembly;
            var stamped = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "BuildDate")?.Value;
            if (!string.IsNullOrWhiteSpace(stamped))
            {
                return stamped;
            }

            try
            {
                return System.IO.File.GetLastWriteTime(assembly.Location).ToString("dd.MM.yyyy");
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    /// <summary>Дождаться минимального показа и при необходимости убрать заставку.</summary>
    public async System.Threading.Tasks.Task FinishAsync(bool hide = true)
    {
        var wait = MinShown - (DateTime.Now - _shownAt);
        if (wait > TimeSpan.Zero) await System.Threading.Tasks.Task.Delay(wait);
        if (hide)
        {
            Hide();
        }
    }
}
