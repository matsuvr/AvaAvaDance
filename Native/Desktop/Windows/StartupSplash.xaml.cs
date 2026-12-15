using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AvaAvaDance.Desktop;

internal partial class StartupSplash : UserControl
{
    public static Color BaseColor => SystemParameters.HighContrast ? SystemColors.WindowColor : Color.FromRgb(12, 24, 33);

    internal UnitySplashHost EngineSurface => PlayerSurface;

    internal StartupSplash()
    {
        InitializeComponent();
        var locale = WorkspaceLocale.For(WorkspaceLanguages.Startup);
        Language = locale.Language;
        Activity.FlowDirection = locale.Direction;
        Activity.Text = locale.Text("起動中…");
        if (SystemParameters.HighContrast)
        {
            Glow.Visibility = Visibility.Collapsed;
            Brand.Foreground = Activity.Foreground = SystemColors.WindowTextBrush;
        }
        AutomationProperties.SetName(this, locale.Text("AvaAvaDance を起動しています"));
        AutomationProperties.SetName(PlayerSurface, locale.Text("Unity Player スプラッシュスクリーン"));
        Loaded += (_, _) => Animate();
        Unloaded += (_, _) =>
        {
            IconScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            IconScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            IconOffset.BeginAnimation(TranslateTransform.YProperty, null);
            AppMark.BeginAnimation(OpacityProperty, null);
            ActivityOffset.BeginAnimation(TranslateTransform.XProperty, null);
        };
    }

    private void Animate()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var zoom = new DoubleAnimation(.76, 1, TimeSpan.FromMilliseconds(780))
        {
            EasingFunction = new BackEase { Amplitude = .45, EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        IconScale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
        IconScale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        IconOffset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(22, 0, zoom.Duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        });
        AppMark.BeginAnimation(OpacityProperty, new DoubleAnimation(.78, 1, TimeSpan.FromMilliseconds(320))
        {
            FillBehavior = FillBehavior.Stop
        });
        ActivityOffset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-36, 36, TimeSpan.FromMilliseconds(900))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever
        });
    }
}
