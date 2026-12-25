using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Blimko;

/// <param name="failed">Shows an error. Without that it would end the app.</param>
public sealed class Command(Func<object?, Task> run, Action<string> failed) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public async void Execute(object? parameter)
    {
        try { await run(parameter); }
        catch (Exception e) { failed(e.Message); }
    }
}

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Changed(name);
        return true;
    }

    protected void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
}
