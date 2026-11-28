using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// «СОХРАНИТЬ КАК ШАБЛОН» – надпись и строка ввода рядом с «Назад» в каждом окне выполнения операции (решение пользователя,
/// 22.10.2026; кроме «Актуализировать», «Исправить текст», «Отменить операцию»). Логика – <see cref="TemplateSaving"/>; окно перед
/// записью зовёт <see cref="Begin"/>, после успешной записи – Complete у полученного.
/// </summary>
public sealed class TemplateSaveBox : StackPanel
{
    private readonly ComboBox _box;

    public TemplateSaveBox()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Left;
        Margin = new Thickness(24, 0, 16, 0);
        var caption = new TextBlock
        {
            Text = Lang.T("Сохранить как шаблон"),
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "App.Foreground");
        Children.Add(caption);
        _box = new ComboBox
        {
            IsEditable = true,
            StaysOpenOnEdit = true,
            IsTextSearchEnabled = false,
            Width = 240,
            Height = 30,
            FontSize = 14,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(6, 0, 6, 0),
            ToolTip = Lang.T("Название шаблона: после записи операции её можно будет повторить кнопкой «Шаблоны» в «1. Объекты»"),
        };
        _box.SetBinding(ComboBox.TextProperty, new System.Windows.Data.Binding(nameof(TemplateName))
        {
            Source = this,
            Mode = System.Windows.Data.BindingMode.TwoWay,
            UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged,
        });
        Children.Add(_box);
        Loaded += (_, _) =>
        {
            if (TemplateSaving.DraftName is { } name)
            {
                SetCurrentValue(TemplateNameProperty, name);
                GetBindingExpression(TemplateNameProperty)?.UpdateSource();
            }
            HookRow();
            if (IsVisible)
                _box.ItemsSource = TemplateSaving.Names();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsLoaded && IsVisible)
                _box.ItemsSource = TemplateSaving.Names();
        };
        Unloaded += (_, _) => UnhookRow();
    }

    // ==================== СТРЕЛКИ ←/→ ПО НИЖНЕЙ СТРОКЕ ОКНА (решение пользователя, 23.10.2026) ====================
    // Строка названия – в общей последовательности кнопок: с кнопки выполнения ← – на строку, с неё – на «Назад», и обратно.
    // Ловим на панели строки ДО обработчиков самих кнопок (у части окон ← с кнопки выполнения вела прямо на «Назад»).
    // Из текста стрелка уходит, только когда курсор у края либо выделено всё (как в таблицах, EditFlow.AtTextEdge).

    private Panel? _row;

    private void HookRow()
    {
        if (Parent is Panel panel && !ReferenceEquals(panel, _row))
        {
            UnhookRow();
            _row = panel;
            panel.PreviewKeyDown += OnRowKeyDown;
        }
    }

    private void UnhookRow()
    {
        if (_row is { } panel)
        {
            panel.PreviewKeyDown -= OnRowKeyDown;
            _row = null;
        }
    }

    private void OnRowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None || !IsVisible
            || _box.IsDropDownOpen || sender is not Panel panel || e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        var left = e.Key == Key.Left;
        UIElement? current = null;
        if (ReferenceEquals(source, _box) || IsInside(source, _box))
        {
            if (Editor is { } editor)
            {
                var all = editor.Text.Length > 0 && editor.SelectionLength == editor.Text.Length;
                var edge = all || (editor.SelectionLength == 0 && (left ? editor.CaretIndex == 0 : editor.CaretIndex == editor.Text.Length));
                if (!edge)
                    return;
            }

            current = _box;
        }

        var items = new List<UIElement>();
        foreach (UIElement child in panel.Children)
        {
            if (ReferenceEquals(child, this))
            {
                items.Add(_box);
            }
            else if (child is ButtonBase { IsVisible: true, IsEnabled: true })
            {
                items.Add(child);
            }

            if (current is null && child is ButtonBase && (ReferenceEquals(child, source) || IsInside(source, child)))
            {
                current = child;
            }
        }

        if (current is null)
        {
            return;
        }

        var ordered = items.OrderBy(i => i.TranslatePoint(new Point(0, 0), panel).X).ToList();
        var at = ordered.IndexOf(current) + (left ? -1 : 1);
        if (at < 0 || at >= ordered.Count)
        {
            return;
        }

        e.Handled = true;
        var next = ordered[at];
        if (ReferenceEquals(next, _box))
        {
            FocusEditor();
        }
        else
        {
            next.Focus();
        }
    }

    private TextBox? Editor => _box.Template?.FindName("PART_EditableTextBox", _box) as TextBox;

    private void FocusEditor()
    {
        if (Editor is { } editor)
        {
            editor.Focus();
            editor.SelectAll();
        }
        else
        {
            _box.Focus();
        }
    }

    private static bool IsInside(DependencyObject node, DependencyObject ancestor)
    {
        for (var d = node; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (ReferenceEquals(d, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Вписанное название шаблона.</summary>
    public static readonly DependencyProperty TemplateNameProperty = DependencyProperty.Register(
        nameof(TemplateName), typeof(string), typeof(TemplateSaveBox), new PropertyMetadata(string.Empty, (d, e) =>
        {
            if (d is TemplateSaveBox { IsLoaded: true }) TemplateSaving.DraftName = (string)e.NewValue;
        }));

    public string TemplateName
    {
        get => (string)GetValue(TemplateNameProperty);
        set => SetValue(TemplateNameProperty, value);
    }

    /// <summary>Подготовить сохранение шаблона из видимого поля окна.</summary>
    public static TemplateSaving.Pending Begin(DependencyObject root)
    {
        var box = Find(root);
        var pending = box is { IsVisible: true } ? TemplateSaving.Begin(box.TemplateName) : TemplateSaving.Pending.None;
        if (!pending.CanProceed && box is not null)
        {
            box.FocusEditor();
            UiFlash.Flash(box._box, error: true);
        }
        return pending;
    }

    private static TemplateSaveBox? Find(DependencyObject root)
    {
        if (root is TemplateSaveBox self)
        {
            return self;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (Find(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
