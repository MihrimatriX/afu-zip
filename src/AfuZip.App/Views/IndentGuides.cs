using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace AfuZip.App.Views;

/// <summary>
/// Klasör ağacının girintisi ve kılavuz çizgileri: her üst klasörün okunun altından inen dikey çizgi.
/// Satırlar bitişik olduğu için çizgiler kesintisiz görünür.
/// </summary>
public sealed partial class IndentGuides : Grid
{
    private const double Step = 16;

    public static readonly DependencyProperty DepthProperty =
        DependencyProperty.Register(nameof(Depth), typeof(int), typeof(IndentGuides), new(0, OnChanged));

    public static readonly DependencyProperty LineProperty =
        DependencyProperty.Register(nameof(Line), typeof(Brush), typeof(IndentGuides), new(null, OnChanged));

    /// <summary>Satırın kaç klasör derinde olduğu; o kadar çizgi çizilir.</summary>
    public int Depth { get => (int)GetValue(DepthProperty); set => SetValue(DepthProperty, value); }

    public Brush? Line { get => (Brush?)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((IndentGuides)sender).Draw();

    private void Draw()
    {
        // Liste satırları yeniden kullanır: eksik çizgi eklenir, fazlası silinir.
        while (Children.Count > Depth)
            Children.RemoveAt(Children.Count - 1);
        while (Children.Count < Depth)
            Children.Add(new Rectangle { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(Children.Count * Step + Step / 2, 0, 0, 0) });
        foreach (var line in Children)
            ((Rectangle)line).Fill = Line;
        Width = Depth * Step;
    }
}
