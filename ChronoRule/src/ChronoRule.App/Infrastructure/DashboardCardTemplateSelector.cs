using System.Windows;
using System.Windows.Controls;
using ChronoRule.Core.Models;

namespace ChronoRule.App.Infrastructure;

public sealed class DashboardCardTemplateSelector : DataTemplateSelector
{
    public DataTemplate? FocusTodayTemplate { get; set; }
    public DataTemplate? ActiveModeTemplate { get; set; }
    public DataTemplate? UpcomingRulesTemplate { get; set; }
    public DataTemplate? RecentErrorsTemplate { get; set; }
    public DataTemplate? AppHealthTemplate { get; set; }
    public DataTemplate? InsightsTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object? item, DependencyObject container)
    {
        if (item is not ViewModels.DashboardCardViewModel card)
        {
            return base.SelectTemplate(item, container);
        }

        return card.CardId switch
        {
            DashboardCardIds.FocusToday => FocusTodayTemplate,
            DashboardCardIds.ActiveMode => ActiveModeTemplate,
            DashboardCardIds.UpcomingRules => UpcomingRulesTemplate,
            DashboardCardIds.RecentErrors => RecentErrorsTemplate,
            DashboardCardIds.AppHealth => AppHealthTemplate,
            DashboardCardIds.Insights => InsightsTemplate,
            _ => base.SelectTemplate(item, container)
        };
    }
}
