using System.Windows.Data;
using ChronoRule.Core.Localization;

namespace ChronoRule.App.Infrastructure;

public sealed class Loc : ObservableObject
{
    public static Loc Instance { get; } = new();

    private Loc()
    {
        LocalizationManager.LanguageChanged += (_, _) =>
        {
            var app = System.Windows.Application.Current;
            if (app is not null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(() => OnPropertyChanged(System.Windows.Data.Binding.IndexerName));
            }
            else
            {
                OnPropertyChanged(System.Windows.Data.Binding.IndexerName);
            }
        };
    }

    public string this[string key] => LocalizationManager.Get(key);
}

public sealed class LocalizedOption<T>
{
    public T Value { get; }
    public string Label { get; }

    public LocalizedOption(T value, string label)
    {
        Value = value;
        Label = label;
    }

    public override string ToString() => Label;
}
