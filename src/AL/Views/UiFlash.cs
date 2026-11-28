using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AL.Views;

/// <summary>
/// ЗЕЛЁНАЯ ВСПЫШКА УСПЕХА НА САМОЙ КНОПКЕ.
///
/// ЗАЧЕМ. Кнопка, после которой окно НЕ МЕНЯЕТСЯ (сохранить, выгрузить, очистить, удалить
/// записи), не даёт никакого знака, что дело сделано: экран остаётся прежним. Сообщение
/// бывает не всегда, а когда бывает — его закрывают не читая. Короткая зелёная подсветка
/// отвечает на вопрос «сработало?» там, куда пользователь и так смотрит, — под собственным
/// курсором.
///
/// ОБРАЗЕЦ — МИГАНИЕ СЧЁТЧИКА «БЫЛО-СТАНЕТ»: тот же цвет (#B34CD964), та же длительность
/// (0,32 с), то же число мельканий с возвратом (3), что у раскадровки ObjectCountBlink в
/// App.xaml и у <see cref="FlashEffects.PulseHighlight"/>. Пользователь просил именно
/// «аналог подсветки на счётчике», и два разных зелёных мелькания в одной программе
/// выглядели бы как две разные вещи.
///
/// ЕДИНЫЙ МЕХАНИЗМ — ДВА СПОСОБА ПОЗВАТЬ, и оба ведут в один <see cref="Flash"/>:
///   • <c>UiFlash.Ok(sender)</c> — из обработчика Click: кнопка ищется вверх по дереву от
///     <c>sender</c>, поэтому годится и значок внутри кнопки;
///   • <c>UiFlash.Ok()</c> — без аргумента, из любого места (в том числе из модели окна,
///     которая ни про какие кнопки не знает): подсвечивается ПОСЛЕДНЯЯ НАЖАТАЯ кнопка.
///     Её запоминает <see cref="Track"/> — один общий обработчик класса ButtonBase,
///     заведённый при старте приложения. Так подсветка достаётся и кнопкам на Command,
///     у которых обработчика Click нет вовсе.
///
/// ПОЧЕМУ ЗАПОМНЕННАЯ КНОПКА — НЕ ПОДЛОГ. Между нажатием и успехом окно не меняется (в том и
/// смысл), а любое следующее нажатие затирает запомненное. Ссылка СЛАБАЯ: закрытое окно не
/// удерживается в памяти из-за того, что на его кнопку когда-то нажали.
///
/// ПОЧЕМУ СЛОЙ УКРАШЕНИЙ (Adorner), А НЕ ФОН КНОПКИ. Свойство Background у кнопки менять
/// БЕСПОЛЕЗНО: и у наших стилей (IconButton, MenuButton в Resources/Theme.xaml), и у
/// стандартного шаблона Windows есть триггер IsMouseOver, который задаёт фон ВНУТРЕННЕЙ рамке
/// шаблона напрямую и тем самым перекрывает Background. А курсор сразу после щелчка стоит
/// ровно на кнопке — то есть вспышку было бы не видно именно тогда, когда она нужна. Слой
/// украшений рисуется ПОВЕРХ шаблона и от него не зависит вовсе; заодно один и тот же приём
/// годится любому элементу, а не только тем, у кого есть фон.
///
/// СОДЕРЖИМОЕ КНОПКИ НЕ ПРЯЧЕТСЯ: зелёный полупрозрачен (70 %), да и держится доли секунды —
/// подпись читается сквозь него, как число сквозь подсветку счётчика.
///
/// Ошибки подсвечиваются красным тем же способом.
///
/// ОТКАТ — В ОДНО ДЕЙСТВИЕ, как и просили: довольно сделать тело <see cref="Flash"/> пустым;
/// все вызовы <c>UiFlash.Ok(…)</c> при этом можно оставить на месте.
/// </summary>
public static class UiFlash
{
    /// <summary>Цвет вспышки — тот же, что у мигания счётчика (ObjectCountBlink в App.xaml).</summary>
    internal static readonly Color Green = Color.FromArgb(0xB3, 0x4C, 0xD9, 0x64);
    internal static readonly Color Red = Color.FromArgb(0xB3, 0xF0, 0x45, 0x45);

    /// <summary>Длительность одного мелькания — как у счётчика.</summary>
    private static readonly Duration Beat = new(TimeSpan.FromMilliseconds(320));

    /// <summary>
    /// Сколько раз мигнуть (с возвратом). У счётчика «Было-Станет» их три, здесь ОДНО — по
    /// просьбе пользователя после первой пробы. Разница не случайна: счётчик мигает сам собой,
    /// и его надо ЗАМЕТИТЬ, а кнопка мигает под курсором, куда пользователь и так смотрит, —
    /// там троекратное мельтешение только раздражает.
    /// </summary>
    private const int Beats = 1;

    /// <summary>Скругление подсветки — как у кнопки-значка (IconButton, CornerRadius 6).</summary>
    private const double Radius = 6d;

    /// <summary>
    /// Последняя нажатая кнопка. СЛАБАЯ ссылка: закрытое окно не должно оставаться в памяти
    /// только потому, что на его кнопку нажали.
    /// </summary>
    private static WeakReference<Button>? _lastPressed;

    /// <summary>
    /// Начать запоминать нажатия. Зовётся ОДИН раз при старте приложения (App.OnStartup).
    /// Обработчик класса ловит Click у всех кнопок сразу — заглядывать в разметку не нужно
    /// нигде, и новые кнопки подхватываются сами.
    /// </summary>
    public static void Track()
    {
        EventManager.RegisterClassHandler(
            typeof(ButtonBase),
            ButtonBase.ClickEvent,
            new RoutedEventHandler(OnAnyClick),
            handledEventsToo: true);
    }

    /// <summary>
    /// Запомнить кнопку — но ДАЛЕКО НЕ ВСЯКУЮ. Отбор здесь решает всё: подсветится именно то,
    /// что запомнено, и одна лишняя кнопка означала бы зелёную вспышку не на том месте.
    /// </summary>
    private static void OnAnyClick(object sender, RoutedEventArgs e)
    {
        // ТОЛЬКО ОБЫЧНАЯ КНОПКА. ButtonBase — это ещё и RepeatButton (стрелки полос прокрутки,
        // Click у них сыплется пачками при удержании) и ToggleButton (переключатели режима,
        // раскрыватели дерева, кнопка выпадающего списка). Ни одна из них не «выполняет
        // функцию», об успехе которой стоило бы сообщать.
        if (sender is not Button button)
        {
            return;
        }

        // ЧАСТЬ ЧУЖОГО ШАБЛОНА — не наша кнопка. Так отсеиваются кнопки заголовков столбцов
        // таблицы, внутренности полос прокрутки и выпадающих списков: у собственных кнопок
        // разметки TemplatedParent пуст.
        if (button.TemplatedParent is not null)
        {
            return;
        }

        // КНОПКИ ОКНА-СООБЩЕНИЯ («ОК», «Да», «Нет», «Отмена») НЕ ЗАПОМИНАЕМ, и это главное.
        // Успех почти везде объявляется ПОСЛЕ сообщения (иначе модальное окно закрыло бы собой
        // мигающую кнопку), а сообщение закрывают щелчком по «ОК». Запомни мы его — вспышка
        // досталась бы кнопке уже исчезнувшего диалога, а «Сохранить»/«Очистить» так никогда
        // и не мигнули бы.
        if (InMessagePanel(button))
        {
            return;
        }

        _lastPressed = new WeakReference<Button>(button);
    }

    /// <summary>Кнопка принадлежит окну-сообщению (MessagePanel)?</summary>
    private static bool InMessagePanel(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is MessagePanel)
            {
                return true;
            }

            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }

        return false;
    }

    /// <summary>
    /// Успех: подсветить последнюю нажатую кнопку. Для мест, где о кнопке ничего не известно, —
    /// моделей окон, общей выгрузки и прочего кода без разметки.
    /// </summary>
    public static void Ok() => FlashLast(error: false);

    public static void Error() => FlashLast(error: true);

    private static void FlashLast(bool error)
    {
        if (_lastPressed is not null
            && _lastPressed.TryGetTarget(out var button)
            && button.IsVisible)
        {
            Flash(button, error: error);
        }
    }

    /// <summary>
    /// Успех: подсветить кнопку, из которой пришло событие. <paramref name="source"/> — обычно
    /// <c>sender</c> обработчика; годится и любой элемент внутри кнопки (значок, картинка) —
    /// кнопка ищется вверх по дереву. Кнопки не нашлось — работает как <see cref="Ok()"/>.
    /// </summary>
    public static void Ok(object? source)
    {
        if (FindButton(source as DependencyObject) is { } button)
        {
            Flash(button);
            return;
        }

        Ok();
    }

    /// <summary>Коротко подсветить элемент поверх него самого.</summary>
    public static void Flash(UIElement element, int beats = Beats, bool error = false, bool circular = false)
    {
        // ЛОВИМ ВСЁ. Подсветка — не то дело, ради которого можно уронить окно: операция к
        // этому мгновению уже выполнена, и молчаливый отказ от вспышки лучше падения
        // ПОСЛЕ успеха.
        try
        {
            // Слой украшений есть у всякого окна (его заводит AdornerDecorator в шаблоне
            // окна), но у элемента, ещё не попавшего в дерево, его нет — тогда просто молчим.
            var layer = AdornerLayer.GetAdornerLayer(element);
            if (layer is null)
            {
                return;
            }

            var adorner = new FlashAdorner(element, error, circular);
            layer.Add(adorner);
            adorner.Run(() =>
            {
                // Убираем ЗА СОБОЙ: украшение живёт ровно столько, сколько идёт вспышка.
                // Оставленное, оно закрасило бы кнопку насовсем (и не пускало бы мышь,
                // если бы не IsHitTestVisible = false).
                try { layer.Remove(adorner); } catch { /* слой уже разобран — не беда */ }
            }, beats);
        }
        catch
        {
            // Вспышка не удалась — дело всё равно сделано.
        }
    }

    /// <summary>Кнопка, которой принадлежит элемент (или он сам, если это кнопка).</summary>
    private static ButtonBase? FindButton(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is ButtonBase b)
            {
                return b;
            }

            // Вверх идём по ЗРИТЕЛЬНОМУ дереву, а где его нет (элемент не Visual — например,
            // пришёл из шаблона данных) — по логическому. VisualTreeHelper.GetParent на
            // не-Visual бросает исключение, поэтому тип проверяем заранее.
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }

        return null;
    }

    /// <summary>
    /// Само украшение: зелёный скруглённый прямоугольник во весь размер кнопки, мигающий
    /// прозрачностью. Мышь сквозь него проходит (<see cref="UIElement.IsHitTestVisible"/> —
    /// false), поэтому на поведение кнопки вспышка не влияет никак.
    /// </summary>
    private sealed class FlashAdorner : Adorner
    {
        private static readonly SolidColorBrush SuccessFill = CreateFill(Green);
        private static readonly SolidColorBrush ErrorFill = CreateFill(Red);
        private readonly SolidColorBrush _fill;

        private static SolidColorBrush CreateFill(Color color)
        {
            var brush = new SolidColorBrush(color);

            // ЗАМОРАЖИВАЕМ: кисть общая на все вспышки и меняться не должна, а замороженная
            // ещё и рисуется быстрее и безопасна к обращению из любого потока.
            brush.Freeze();
            return brush;
        }

        private readonly bool _circular;

        public FlashAdorner(UIElement adornedElement, bool error, bool circular) : base(adornedElement)
        {
            _circular = circular;
            _fill = error ? ErrorFill : SuccessFill;
            IsHitTestVisible = false;
            Opacity = 0d;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var size = AdornedElement.RenderSize;
            if (size.Width <= 0 || size.Height <= 0)
            {
                return;
            }

            if (_circular)
            {
                var circleRadius = Math.Min(size.Width, size.Height) / 2d;
                drawingContext.DrawEllipse(_fill, null, new Point(size.Width / 2d, size.Height / 2d), circleRadius, circleRadius);
                return;
            }

            // Скругление не больше половины меньшей стороны — иначе у узкой кнопки-значка
            // прямоугольник вывернулся бы.
            var radius = Math.Min(Radius, Math.Min(size.Width, size.Height) / 2d);
            drawingContext.DrawRoundedRectangle(_fill, null, new Rect(size), radius, radius);
        }

        /// <summary>Мигнуть и позвать <paramref name="done"/> по окончании.</summary>
        public void Run(Action done, int beats)
        {
            var animation = new DoubleAnimation
            {
                From = 0d,
                To = 1d,
                Duration = Beat,
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(beats),
                FillBehavior = FillBehavior.Stop
            };

            animation.Completed += (_, _) => done();
            BeginAnimation(OpacityProperty, animation);
        }
    }
}
