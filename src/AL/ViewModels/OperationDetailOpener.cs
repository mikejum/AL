using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// КНОПКА «ПОКАЗАТЬ ОПЕРАЦИЮ» смотровых отчётов («История объекта», «Составные части»,
/// «Вещественный состав»): открыть «Детализацию операции», которой выбранный объект создан.
///
/// Заведено отдельным местом, а не тремя одинаковыми методами в трёх моделях: действие
/// одно и то же, и расходиться ему нельзя — иначе из одного отчёта откроется одно окно, а
/// из другого другое.
///
/// Окно показывается САМОЙ МОДЕЛЬЮ (<see cref="CorrectionDetailViewModel"/>), а не собранным
/// здесь представлением: разметку под неё подбирает шаблон приложения (App.xaml), и модели
/// незачем знать про окна.
/// </summary>
internal static class OperationDetailOpener
{
    /// <summary>
    /// Показать детализацию операции, создавшей объект <paramref name="objectId"/>.
    /// Объект не выбран или операция не нашлась — говорим об этом и ничего не открываем.
    /// </summary>
    public static void ShowForObject(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int? objectId)
    {
        if (objectId is not int id)
        {
            dialog.ShowMessage("Выберите объект.");
            return;
        }

        var opId = repo.FindCreatingOperationOf(id);
        if (opId is null)
        {
            dialog.ShowMessage("Не удалось определить операцию, которой создан объект.");
            return;
        }

        var detail = new CorrectionDetailViewModel(repo, appState, dialog, shell, opId.Value);
        if (!detail.Load())
        {
            // О причине сказал сам Load.
            return;
        }

        // blocksMenu: false — окно смотровое, как и отчёт, из которого его позвали: уход по
        // левому меню просто закрывает его.
        shell.ShowModal(detail, blocksMenu: false);
    }
}
