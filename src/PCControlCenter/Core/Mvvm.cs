using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace PCControlCenter.Core
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value; Raise(name); return true;
        }
        protected void Raise([CallerMemberName] string name = null)
        {
            var h = PropertyChanged; if (h == null) return;
            var d = Application.Current?.Dispatcher;
            if (d == null || d.CheckAccess()) h(this, new PropertyChangedEventArgs(name));
            else d.BeginInvoke(new Action(() => h(this, new PropertyChangedEventArgs(name))));
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly Action<object> _run; private readonly Func<object, bool> _can;
        public RelayCommand(Action run, Func<bool> can = null) : this(_ => run(), can == null ? null : new Func<object, bool>(_ => can())) { }
        public RelayCommand(Action<object> run, Func<object, bool> can = null) { _run = run; _can = can; }
        public event EventHandler CanExecuteChanged { add => CommandManager.RequerySuggested += value; remove => CommandManager.RequerySuggested -= value; }
        public bool CanExecute(object p) => _can == null || _can(p);
        public void Execute(object p) => _run(p);
    }

    /// <summary>Async command: disables itself while running and reports exceptions instead of crashing.</summary>
    public class AsyncCommand : ICommand
    {
        private readonly Func<object, Task> _run; private readonly Func<object, bool> _can; private bool _busy;
        public AsyncCommand(Func<Task> run, Func<bool> can = null) : this(_ => run(), can == null ? null : new Func<object, bool>(_ => can())) { }
        public AsyncCommand(Func<object, Task> run, Func<object, bool> can = null) { _run = run; _can = can; }
        public event EventHandler CanExecuteChanged { add => CommandManager.RequerySuggested += value; remove => CommandManager.RequerySuggested -= value; }
        public bool CanExecute(object p) => !_busy && (_can == null || _can(p));
        public async void Execute(object p)
        {
            if (_busy) return;
            _busy = true; CommandManager.InvalidateRequerySuggested();
            try { await _run(p); }
            catch (Exception ex) { Logger.Error("Command failed", ex); Dialogs.Error("Something went wrong", ex.Message); }
            finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
        }
    }

    public class PageViewModel : ObservableObject
    {
        public string Title { get; protected set; }
        public string Glyph { get; protected set; }
        public string Subtitle { get; protected set; }
        /// <summary>Called each time the page becomes visible.</summary>
        public virtual void OnShown() { }
        public virtual void OnHidden() { }
        private string _status; public string Status { get => _status; set => Set(ref _status, value); }
        private bool _busy; public bool IsBusy { get => _busy; set => Set(ref _busy, value); }
        private double _progress; public double Progress { get => _progress; set => Set(ref _progress, value); }
    }

    public class RingBuffer
    {
        private readonly Queue<double> _q = new Queue<double>(); private readonly int _n;
        public RingBuffer(int n = 90) { _n = n; for (int i = 0; i < n; i++) _q.Enqueue(0); }
        public double[] Add(double v) { _q.Enqueue(v); while (_q.Count > _n) _q.Dequeue(); return _q.ToArray(); }
    }
}
