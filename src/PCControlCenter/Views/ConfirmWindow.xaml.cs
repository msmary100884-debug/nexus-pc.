using System.Windows;

namespace PCControlCenter.Views
{
    public partial class ConfirmWindow : Window
    {
        public ConfirmWindow(string title, string message, string details, string ok, bool showCancel)
        {
            InitializeComponent();
            TitleText.Text = title; MsgText.Text = message;
            if (string.IsNullOrWhiteSpace(details)) DetailsBox.Visibility = Visibility.Collapsed; else DetailsText.Text = details;
            OkBtn.Content = ok; if (!showCancel) CancelBtn.Visibility = Visibility.Collapsed;
            Owner = Application.Current.MainWindow != null && Application.Current.MainWindow.IsVisible ? Application.Current.MainWindow : null;
            if (Owner == null) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        void Ok_Click(object s, RoutedEventArgs e) { DialogResult = true; }
        void Cancel_Click(object s, RoutedEventArgs e) { DialogResult = false; }
    }
}
