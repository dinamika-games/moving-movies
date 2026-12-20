using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace MovingMovies.Ui.Views;

/// <summary>Small helpers for buttons whose shortcut letter is always underlined.</summary>
public static class Widgets
{
    /// <summary>
    /// A label in which the letter after '_' is underlined, e.g. "_Pause" or "Full _screen".
    /// Unlike Avalonia access keys, the underline is always visible: the mouse is the primary
    /// input, the letter is just a shortcut.
    /// </summary>
    public static TextBlock Label(string text)
    {
        var block = new TextBlock();
        int i = text.IndexOf('_');
        if (i < 0 || i == text.Length - 1)
        {
            block.Text = text;
            return block;
        }

        if (i > 0) block.Inlines!.Add(new Run(text[..i]));
        block.Inlines!.Add(new Run(text[i + 1].ToString()) { TextDecorations = TextDecorations.Underline });
        if (i + 2 < text.Length) block.Inlines.Add(new Run(text[(i + 2)..]));
        return block;
    }

    public static Button Button(string text, Action onClick, double minWidth = 0)
    {
        var label = Label(text);
        label.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        label.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var button = new Button
        {
            Content = label,
            MinWidth = minWidth,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Padding = new Avalonia.Thickness(14, 6),
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    public static void SetLabel(Button button, string text)
    {
        var label = Label(text);
        label.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        label.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        button.Content = label;
    }
}
