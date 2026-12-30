using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FolderPanel.Presentation.Views;

public partial class RenameItemDialog : Window
{
    private readonly string _defaultHint;
    private readonly SolidColorBrush _normalHintBrush = new(Color.FromRgb(0x8E, 0x8E, 0x93));
    private readonly SolidColorBrush _errorHintBrush = new(Color.FromRgb(0xFF, 0x69, 0x61));

    public string ItemTitle => NameTextBox.Text.Trim();

    public RenameItemDialog(string currentTitle, string? hintText = null)
    {
        InitializeComponent();
        _defaultHint = string.IsNullOrWhiteSpace(hintText)
            ? "Меняется только отображаемое имя в StashPanel"
            : hintText;
        HintText.Text = _defaultHint;
        NameTextBox.Text = currentTitle;

        Loaded += (_, _) =>
        {
            HeaderTitleText.Text = string.IsNullOrWhiteSpace(Title) ? "Переименовать" : Title;
            NameTextBox.SelectAll();
            NameTextBox.Focus();
        };
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private void NameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (HintText.Text != _defaultHint)
        {
            HintText.Text = _defaultHint;
            HintText.Foreground = _normalHintBrush;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameTextBox.Text))
        {
            HintText.Text = "Название не может быть пустым";
            HintText.Foreground = _errorHintBrush;
            NameTextBox.Focus();
            return;
        }

        DialogResult = true;
    }
}
