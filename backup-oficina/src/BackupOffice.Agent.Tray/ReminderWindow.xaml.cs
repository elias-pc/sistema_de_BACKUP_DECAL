using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;

namespace BackupOffice.Agent.Tray
{
    public partial class ReminderWindow : Window
    {
        public ReminderWindow()
        {
            InitializeComponent();
        }

        private async void CloseOutlook_Click(object sender, RoutedEventArgs e)
        {
            foreach (var process in Process.GetProcessesByName("OUTLOOK"))
            {
                process.CloseMainWindow();
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
            MessageBox.Show(
                Process.GetProcessesByName("OUTLOOK").Length == 0
                    ? "Outlook se cerró correctamente."
                    : "Outlook todavía está cerrando. Guarde cualquier mensaje pendiente.",
                "Backup Oficina",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void Dismiss_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
