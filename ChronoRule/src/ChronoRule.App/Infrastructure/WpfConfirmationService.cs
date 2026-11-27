using System.Windows;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.App.Infrastructure;

public sealed class WpfConfirmationService : IConfirmationService
{
    public async Task<bool> ConfirmAsync(string title, string message, ConfirmationRiskLevel riskLevel)
    {
        var app = System.Windows.Application.Current;
        if (app is null)
        {
            return false;
        }

        return await app.Dispatcher.InvokeAsync(() =>
        {
            var icon = riskLevel switch
            {
                ConfirmationRiskLevel.Destructive => MessageBoxImage.Warning,
                ConfirmationRiskLevel.Elevated => MessageBoxImage.Question,
                _ => MessageBoxImage.Information
            };

            var owner = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
            var result = owner is not null
                ? System.Windows.MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, icon, MessageBoxResult.No)
                : System.Windows.MessageBox.Show(message, title, MessageBoxButton.YesNo, icon, MessageBoxResult.No);

            return result == MessageBoxResult.Yes;
        });
    }
}
