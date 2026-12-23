using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace AfuZip.App.Views;

/// <summary>
/// Sürüklenebilir dikey ayraç: ağaç ile liste, sütun başlıkları arasında. WinUI 3'te hazır GridSplitter yok
/// (Community Toolkit'te var); bağımlılık eklemek yerine işaretçi yakalamayla birkaç satırda yazıldı.
/// </summary>
public sealed partial class SplitterHandle : Grid
{
    public static readonly DependencyProperty LineProperty =
        DependencyProperty.Register(nameof(Line), typeof(Brush), typeof(SplitterHandle), new(null, OnBrushChanged));

    public static readonly DependencyProperty ActiveLineProperty =
        DependencyProperty.Register(nameof(ActiveLine), typeof(Brush), typeof(SplitterHandle), new(null, OnBrushChanged));

    private readonly Rectangle _line = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private double? _last;
    private bool _active;

    public SplitterHandle()
    {
        Background = new SolidColorBrush(Colors.Transparent); // boş alan da isabet testinden geçsin
        Width = 7;
        Children.Add(_line);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        Highlight(false);

        PointerEntered += (_, _) => Highlight(true);
        PointerExited += (_, _) => Highlight(_last is not null);
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => EndDrag();
    }

    public Brush? Line { get => (Brush?)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    /// <summary>Üstüne gelince ve sürüklerken.</summary>
    public Brush? ActiveLine { get => (Brush?)GetValue(ActiveLineProperty); set => SetValue(ActiveLineProperty, value); }

    /// <summary>Sürükleme miktarı (DIP); pozitif = sağa.</summary>
    public event Action<double>? Dragged;

    /// <summary>Sürükleme bitti (yeni boyutu kaydetmek için).</summary>
    public event Action? DragCompleted;

    private static void OnBrushChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var handle = (SplitterHandle)sender;
        handle.Highlight(handle._active);
    }

    private void Highlight(bool on)
    {
        _active = on;
        _line.Fill = on ? ActiveLine : Line;
        _line.Width = on ? 3 : 1;
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!CapturePointer(e.Pointer))
            return;
        _last = e.GetCurrentPoint(null).Position.X;
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_last is not { } last)
            return;
        var current = e.GetCurrentPoint(null).Position.X;
        _last = current;
        if (current != last)
            Dragged?.Invoke(current - last);
        e.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        ReleasePointerCapture(e.Pointer);
        EndDrag();
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (_last is null)
            return;
        _last = null;
        Highlight(false);
        DragCompleted?.Invoke();
    }
}
