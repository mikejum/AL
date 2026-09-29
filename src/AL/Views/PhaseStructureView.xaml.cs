using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Страница «Справочник фаз»: две вкладки-дерева (приход/расход) с ОБЩИМИ кнопками. Какая сторона
/// активна, определяет модель (<c>PhaseStructureViewModel.ActiveTabIndex</c>, двусторонняя привязка
/// к <c>TabControl.SelectedIndex</c>) — без кода в представлении, чтобы выбор вкладки и активная
/// сторона не расходились на старте.
/// </summary>
public partial class PhaseStructureView : UserControl
{
    public PhaseStructureView()
    {
        InitializeComponent();

        // Ряда значков синонимов здесь больше нет: значки правки одни на три панели и стоят
        // в общем ряду слева (решение пользователя, 09.09.2026) — подгонять их отступ по
        // границе панели «Синонимы» стало не нужно.
    }
}
