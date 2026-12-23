using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Features.Showcase;

/// <summary>Plays a video file, with a button and a position to drag. Changing the source lets go of the file before it.</summary>
public partial class VideoPlayer : UserControl
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(string), typeof(VideoPlayer), new PropertyMetadata(null, static (owner, _) => ((VideoPlayer)owner).Open()));
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool _moving;

    public VideoPlayer()
    {
        InitializeComponent();
        _clock.Tick += (_, _) => ShowPosition();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) Pause();
        };
    }

    /// <summary>The path of the video.</summary>
    public string? Source
    {
        get => (string?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    private void Open()
    {
        Pause();
        Player.Close();
        Problem.Visibility = Visibility.Collapsed;
        Player.Source = Source is { } path ? new Uri(path) : null;
        // The first frame stands until it is played.
        if (Player.Source is not null) Player.Pause();
    }

    private void Opened(object sender, RoutedEventArgs args)
    {
        Position.Maximum = Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        ShowPosition();
    }

    private void Ended(object sender, RoutedEventArgs args)
    {
        Pause();
        Player.Position = TimeSpan.Zero;
        ShowPosition();
    }

    private void Failed(object? sender, ExceptionRoutedEventArgs args)
    {
        Pause();
        Problem.Text = "Windows cannot play the video here. Open its folder to play it elsewhere.\n" + args.ErrorException?.Message;
        Problem.Visibility = Visibility.Visible;
    }

    private void TogglePlay(object sender, RoutedEventArgs args)
    {
        if (PlayButton.IsChecked != true)
        {
            Pause();
            return;
        }
        Ui.SetIcon(PlayButton, "Pause");
        Player.Play();
        _clock.Start();
    }

    private void Pause()
    {
        _clock.Stop();
        PlayButton.IsChecked = false;
        Ui.SetIcon(PlayButton, "Play");
        if (Player.Source is not null) Player.Pause();
    }

    private void ShowPosition()
    {
        _moving = true;
        try { Position.Value = Player.Position.TotalSeconds; }
        finally { _moving = false; }
        Time.Text = Format(Player.Position.TotalSeconds) + " / " + Format(Position.Maximum);
    }

    private static string Format(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private void Seek(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (_moving) return;
        Player.Position = TimeSpan.FromSeconds(args.NewValue);
        Time.Text = Format(args.NewValue) + " / " + Format(Position.Maximum);
    }
}
