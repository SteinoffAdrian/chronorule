using ChronoRule.Core.Interfaces;

namespace ChronoRule.App.Infrastructure;

public sealed class WpfClipboardService : IClipboardService
{
    public void SetText(string text) => TrySetText(text);

    public bool TrySetText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            var app = System.Windows.Application.Current;
            if (app is null)
            {
                System.Windows.Clipboard.SetText(text);
                return true;
            }

            if (app.Dispatcher.CheckAccess())
            {
                System.Windows.Clipboard.SetText(text);
            }
            else
            {
                app.Dispatcher.Invoke(() => System.Windows.Clipboard.SetText(text));
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public string? TryGetText()
    {
        try
        {
            string? Read() => System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null;

            var app = System.Windows.Application.Current;
            if (app is null || app.Dispatcher.CheckAccess())
            {
                return Read();
            }

            return app.Dispatcher.Invoke(Read);
        }
        catch
        {
            return null;
        }
    }
}
