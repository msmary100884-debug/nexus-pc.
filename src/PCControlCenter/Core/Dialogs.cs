using System;
using System.Windows;
using PCControlCenter.Views;

namespace PCControlCenter.Core
{
    public static class Dialogs
    {
        static bool Show(string title, string msg, string details, string ok, bool cancel)
        {
            bool r = false;
            Application.Current.Dispatcher.Invoke(() => { var w = new ConfirmWindow(title, msg, details, ok, cancel); r = w.ShowDialog() == true; });
            return r;
        }
        public static bool Confirm(string title, string message, string details = null, string ok = "Confirm") => Show(title, message, details, ok, true);
        public static void Info(string title, string message, string details = null) => Show(title, message, details, "OK", false);
        public static void Error(string title, string message) => Show(title, message, null, "OK", false);
        /// <summary>Offers a UAC relaunch when an action needs admin rights.</summary>
        public static bool RequireAdmin(string what)
        {
            if (Admin.IsAdmin) return true;
            if (Confirm("Administrator rights needed", what + " needs administrator rights. Restart PC Control Center as administrator now?", null, "Restart as admin"))
            { if (Admin.RestartElevated()) Application.Current.Shutdown(); }
            return false;
        }
    }
}
