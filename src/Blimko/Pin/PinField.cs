using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Blimko.Pin;

/// <summary>
/// A field that shows a dot for each character. A text box would keep the PIN in strings, which nobody can overwrite. This
/// one gets single characters and puts them into memory that is overwritten.
/// </summary>
public sealed class PinField : Control
{
    private const int MaxPin = 255;
    private const double Dot = 5, Step = 15, Side = 16;
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<PinField, IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> LineProperty = AvaloniaProperty.Register<PinField, IBrush?>(nameof(Line));
    public static readonly StyledProperty<IBrush?> BackProperty = AvaloniaProperty.Register<PinField, IBrush?>(nameof(Back));
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public IBrush? Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public IBrush? Back { get => GetValue(BackProperty); set => SetValue(BackProperty, value); }

    private readonly char[] _typed = GC.AllocateArray<char>(MaxPin, pinned: true);
    private int _length;

    static PinField()
    {
        FocusableProperty.OverrideDefaultValue<PinField>(true);
        AffectsRender<PinField>(InkProperty, LineProperty, BackProperty, IsFocusedProperty);
    }

    public PinField()
    {
        Height = 46;
        Cursor = new(StandardCursorType.Ibeam);
        InputMethod.SetIsInputMethodEnabled(this, false); // it would collect the characters in strings, and may learn them
    }

    public bool IsEmpty => _length == 0;
    internal bool IsCleared => _length == 0 && !_typed.AsSpan().ContainsAnyExcept('\0');

    /// <summary>Hands out what was typed and forgets it.</summary>
    public Secret Take()
    {
        var secret = Secret.From(_typed.AsSpan(0, _length));
        Clear();
        return secret;
    }

    public void Clear()
    {
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_typed.AsSpan()));
        _length = 0;
        InvalidateVisual();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        foreach (var c in e.Text ?? "")
            if (!char.IsControl(c) && _length < MaxPin) _typed[_length++] = c;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Back or Key.Delete)) return;
        if (e.KeyModifiers != KeyModifiers.None) Clear();
        else if (_length > 0)
        {
            if (char.IsLowSurrogate(_typed[--_length]) && _length > 0) _typed[_length--] = '\0';
            _typed[_length] = '\0';
        }
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Back, new Pen(Line, 2), new RoundedRect(new Rect(Bounds.Size).Deflate(1), 8));
        var dots = 0;
        foreach (var c in _typed.AsSpan(0, _length)) if (!char.IsLowSurrogate(c)) dots++;
        double right = Bounds.Width - Side, middle = Bounds.Height / 2, end = Math.Min(Side + dots * Step, right);
        for (var i = 0; i < dots && end - i * Step - Step >= Side - 1; i++) dc.DrawEllipse(Ink, null, new Point(end - i * Step - Step / 2, middle), Dot, Dot);
        if (IsFocused) dc.DrawLine(new Pen(Ink, 1.5), new(end + 2, middle - 11), new(end + 2, middle + 11));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>A screen reader hears the name and that it is a field for a password, but never what is in it.</summary>
    private sealed class Peer(PinField owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;
        protected override string GetClassNameCore() => "PasswordBox";
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;
    }
}
