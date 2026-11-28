namespace AL.ViewModels;

/// <summary>
/// ОКНО С ВЫБОРКОЙ ПО ЗАПРОСУ (решение пользователя, 09.10.2026; см. ReportViewModelBase.LoadOnDemandMode): флажок и «Показать» в шапке.
/// Списки окон выбора (ReportViewModelBase; «Выбрать шаблон» снят 09.10.2026).
/// </summary>
public interface IOnDemandPage
{
    /// <summary>«Показать»: прочитать таблицу по нынешним отборам и строке поиска.</summary>
    void ShowOnDemand();

    /// <summary>Очистить таблицу (уход с пункта, включение флажка).</summary>
    void ClearForDemand();
}
