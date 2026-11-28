using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace AL.ViewModels;

/// <summary>Перестроение полей публикуется одним обновлением, без промежуточного пустого списка.</summary>
internal sealed class DeferredObservableCollection<T> : ObservableCollection<T>
{
    private int _depth;
    private bool _changed;

    internal IDisposable DeferNotifications()
    {
        _depth++;
        return new Scope(this);
    }

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_depth > 0) _changed = true;
        else base.OnCollectionChanged(e);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (_depth > 0) _changed = true;
        else base.OnPropertyChanged(e);
    }

    private sealed class Scope(DeferredObservableCollection<T> owner) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (--owner._depth != 0 || !owner._changed) return;
            owner._changed = false;
            owner.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            owner.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            owner.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
