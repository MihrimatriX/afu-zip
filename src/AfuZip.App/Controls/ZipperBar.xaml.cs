using System.Numerics;
using AfuZip.Core;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace AfuZip.App.Controls;

/// <summary>
/// AFU Zip'in ilerleme çubuğu: sıkıştırırken kapanan, çıkarırken açılan bir fermuar; test ederken kapalı fermuarın
/// üstünden sürgü geçer. Geçilen dişler pirinç rengi olur, hata olursa sürgü takıldığı yerde kalır ve dişler kızarır.
/// <para>
/// Dişlerin yeri ve rengi tek bir değere (sürgünün konumu) bağlı ifadelerdir ve ekran bileştiricisinde hesaplanır;
/// ilerleme sürerken arayüz iş parçacığına yük binmez. Windows'ta animasyonlar kapalıysa sürgü kaymaz, atlar.
/// </para>
/// </summary>
public sealed partial class ZipperBar : UserControl
{
    // 28 piksel yüksekliğe göre ölçüler; çubuk alçalınca aynı oranda küçülür.
    private const float DesignHeight = 28;
    private const float Pitch = 5.5f;
    private const float ToothWidth = 3.6f;
    private const float ToothLength = 9.5f;
    private const float Overlap = 1.6f;
    private const float Gap = 5.2f;
    private const float Ramp = 30;
    private const float SliderWidth = 22;

    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), 0.0, (bar, _) => bar.MoveSlider());
    public static readonly DependencyProperty KindProperty = Register(nameof(Kind), ArchiveTaskKind.Compress, (bar, _) => bar.Build());
    public static readonly DependencyProperty StateProperty = Register(nameof(State), ArchiveTaskState.Running, (bar, _) => bar.ApplyState());
    public static readonly DependencyProperty IsIndeterminateProperty = Register(nameof(IsIndeterminate), false, (bar, _) => bar.MoveSlider());

    private static readonly UISettings s_system = new();

    private readonly Compositor _compositor;
    private readonly CompositionPropertySet _state;
    private readonly ShapeVisual _teeth;
    private bool _gliding;

    public ZipperBar()
    {
        InitializeComponent();
        Height = DesignHeight;
        _compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        _state = _compositor.CreatePropertySet();
        _state.InsertScalar("X", 0);
        _state.InsertColor("Fill", Colors.Transparent);
        _state.InsertColor("Rest", Colors.Transparent);
        _teeth = _compositor.CreateShapeVisual();
        ElementCompositionPreview.SetElementChildVisual(Track, _teeth);

        ElementCompositionPreview.SetIsTranslationEnabled(Slider, true);
        var follow = _compositor.CreateExpressionAnimation("Vector3(s.X - s.Half, 0, 0)");
        _state.InsertScalar("Half", SliderWidth / 2);
        follow.SetReferenceParameter("s", _state);
        ElementCompositionPreview.GetElementVisual(Slider).StartAnimation("Translation", follow);

        // Tema değişince örneklerin fırçası değişir; dişler yeni renge geçer.
        foreach (var sample in new[] { FillSample, RestSample, BrokenSample })
            sample.RegisterPropertyChangedCallback(Shape.FillProperty, (_, _) => ApplyState());
        ApplyState();
    }

    /// <summary>0–100.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public ArchiveTaskKind Kind { get => (ArchiveTaskKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public ArchiveTaskState State { get => (ArchiveTaskState)GetValue(StateProperty); set => SetValue(StateProperty, value); }

    /// <summary>İlerleme henüz bilinmiyor: sürgü gidip gelir.</summary>
    public bool IsIndeterminate { get => (bool)GetValue(IsIndeterminateProperty); set => SetValue(IsIndeterminateProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new ZipperBarAutomationPeer(this);

    private static DependencyProperty Register<T>(string name, T defaultValue, Action<ZipperBar, object?> changed) =>
        DependencyProperty.Register(name, typeof(T), typeof(ZipperBar),
            new PropertyMetadata(defaultValue, (d, e) => changed((ZipperBar)d, e.NewValue)));

    private float Ratio => (float)(Root.ActualHeight / DesignHeight);
    private float TrackWidth => (float)Root.ActualWidth;
    private float HalfSlider => SliderWidth * Ratio / 2;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Build();

    /// <summary>Dişleri genişliğe göre yeniden dizer. Tek sayılılar üst, çift sayılılar alt sıradadır.</summary>
    private void Build()
    {
        _teeth.Shapes.Clear();
        if (TrackWidth < SliderWidth || Root.ActualHeight <= 0)
            return;

        var scale = Ratio;
        _teeth.Size = new Vector2(TrackWidth, (float)Root.ActualHeight);
        _state.InsertScalar("Half", HalfSlider);

        var tooth = _compositor.CreateRoundedRectangleGeometry();
        tooth.Size = new Vector2(ToothWidth, ToothLength) * scale;
        tooth.CornerRadius = new Vector2(1.3f * scale);

        // Sürgünün açık tarafındaki dişler ondan uzaklaştıkça ayrılır; kapalı taraf ve test hep geçmelidir.
        var open = Kind switch
        {
            ArchiveTaskKind.Extract => "Clamp((s.X - x) / ramp, 0, 1)",
            ArchiveTaskKind.Test => "0",
            _ => "Clamp((x - s.X) / ramp, 0, 1)",
        };
        var count = (int)((TrackWidth - ToothWidth * scale) / (Pitch * scale)) + 1;
        var margin = (TrackWidth - ((count - 1) * Pitch + ToothWidth) * scale) / 2;
        var middle = (float)Root.ActualHeight / 2;
        for (var i = 0; i < count; i++)
        {
            var upper = i % 2 == 0;
            var left = margin + i * Pitch * scale;
            var center = left + ToothWidth * scale / 2;
            var closed = upper ? middle - (ToothLength - Overlap) * scale : middle - Overlap * scale;

            var offset = _compositor.CreateExpressionAnimation($"Vector2(left, closed + gap * {open})");
            offset.SetReferenceParameter("s", _state);
            offset.SetScalarParameter("x", center);
            offset.SetScalarParameter("left", left);
            offset.SetScalarParameter("closed", closed);
            offset.SetScalarParameter("gap", (upper ? -Gap : Gap) * scale);
            offset.SetScalarParameter("ramp", Ramp * scale);

            var color = _compositor.CreateExpressionAnimation("s.X >= x ? s.Fill : s.Rest");
            color.SetReferenceParameter("s", _state);
            color.SetScalarParameter("x", center);

            var brush = _compositor.CreateColorBrush();
            brush.StartAnimation("Color", color);
            var shape = _compositor.CreateSpriteShape(tooth);
            shape.FillBrush = brush;
            shape.StartAnimation("Offset", offset);
            _teeth.Shapes.Add(shape);
        }

        _gliding = false;
        MoveSlider(jump: true);
    }

    private void ApplyState()
    {
        _state.InsertColor("Fill", ColorOf(State == ArchiveTaskState.Failed ? BrokenSample : FillSample));
        _state.InsertColor("Rest", ColorOf(RestSample));
        Opacity = State is ArchiveTaskState.Paused or ArchiveTaskState.Queued or ArchiveTaskState.Canceled ? 0.55 : 1;
        MoveSlider();
    }

    private static Color ColorOf(Shape sample) => (sample.Fill as SolidColorBrush)?.Color ?? Colors.Gray;

    private void MoveSlider(bool jump = false)
    {
        if (TrackWidth < SliderWidth)
            return;
        var from = HalfSlider;
        var to = TrackWidth - HalfSlider;
        var animate = s_system.AnimationsEnabled;

        if (IsIndeterminate && State == ArchiveTaskState.Running)
        {
            if (_gliding)
                return;
            if (!animate)
            {
                _state.InsertScalar("X", from);
                return;
            }
            _gliding = true;
            var ease = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0), new Vector2(0.55f, 1));
            var glide = _compositor.CreateScalarKeyFrameAnimation();
            glide.InsertKeyFrame(0, from);
            glide.InsertKeyFrame(1, to, ease);
            glide.Duration = TimeSpan.FromSeconds(1.6);
            glide.IterationBehavior = AnimationIterationBehavior.Forever;
            glide.Direction = AnimationDirection.Alternate;
            _state.StartAnimation("X", glide);
            return;
        }

        _gliding = false;
        var target = from + (to - from) * (float)(Math.Clamp(Value, 0, 100) / 100);
        if (jump || !animate)
        {
            _state.StopAnimation("X");
            _state.InsertScalar("X", target);
            return;
        }
        // İlerleme saniyede ~10 kez bildirilir; aradaki yol düz bir kaymayla kapatılır.
        var move = _compositor.CreateScalarKeyFrameAnimation();
        move.InsertKeyFrame(1, target, _compositor.CreateLinearEasingFunction());
        move.Duration = TimeSpan.FromMilliseconds(180);
        _state.StartAnimation("X", move);
    }

    /// <summary>Ekran okuyucular için sıradan bir ilerleme çubuğu.</summary>
    private sealed partial class ZipperBarAutomationPeer(ZipperBar owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => true;
        public double LargeChange => double.NaN;
        public double SmallChange => double.NaN;
        public double Minimum => 0;
        public double Maximum => 100;
        public double Value => owner.Value;

        public void SetValue(double value) => throw new ElementNotEnabledException();

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;

        protected override string GetClassNameCore() => nameof(ZipperBar);

        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : "İlerleme";

        protected override object? GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue && !owner.IsIndeterminate ? this : base.GetPatternCore(patternInterface);
    }
}
