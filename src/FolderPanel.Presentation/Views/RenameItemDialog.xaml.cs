using System.Windows;

namespace FolderPanel.Presentation.Views;

public partial class RenameItemDialog : Window
{
    public string ItemTitle => NameTextBox.Text.Trim();

    public RenameItemDialog(string currentTitle)
    {
        InitializeComponent();
        NameTextBox.Text = currentTitle;
        NameTextBox.SelectAll();
        NameTextBox.Focus();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameTextBox.Text))
        {
            MessageBox.Show(this, "Название не может быть пустым.", "StashPanel", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
    }
}
