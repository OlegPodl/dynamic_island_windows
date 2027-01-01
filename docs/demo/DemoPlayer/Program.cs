// TV-179: выдуманный «плеер» для скриншотов README. Публикует в системные медиа-элементы Windows вымышленный трек
// и обложку (рисуется здесь же), ничего не играет. Запуск: DemoPlayer.exe [title] [artist]; выход — Ctrl+C / закрыть процесс.
using System.Drawing;
using System.Drawing.Imaging;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

var title = args.Length > 0 ? args[0] : "Northern Lights";
var artist = args.Length > 1 ? args[1] : "Demo Artist";

var png = Path.Combine(Path.GetTempPath(), "DemoPlayer-cover.png");
using (var bmp = new Bitmap(400, 400))
using (var g = Graphics.FromImage(bmp))
{
    using var br = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 400, 400), Color.FromArgb(255, 94, 58, 238), Color.FromArgb(255, 255, 110, 160), 45f);
    g.FillRectangle(br, 0, 0, 400, 400);
    using var p = new Pen(Color.FromArgb(200, 255, 255, 255), 10);
    g.DrawEllipse(p, 100, 100, 200, 200);
    g.FillEllipse(Brushes.White, 180, 180, 40, 40);
    bmp.Save(png, ImageFormat.Png);
}

var player = new MediaPlayer();
player.CommandManager.IsEnabled = false;
var smtc = player.SystemMediaTransportControls;
smtc.IsEnabled = true; smtc.IsPlayEnabled = smtc.IsPauseEnabled = smtc.IsNextEnabled = smtc.IsPreviousEnabled = true;
var upd = smtc.DisplayUpdater;
upd.Type = MediaPlaybackType.Music;
upd.MusicProperties.Title = title;
upd.MusicProperties.Artist = artist;
upd.Thumbnail = RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(png));
upd.Update();
smtc.PlaybackStatus = MediaPlaybackStatus.Playing;
smtc.ButtonPressed += (s, e) =>
{
    if (e.Button == SystemMediaTransportControlsButton.Pause) s.PlaybackStatus = MediaPlaybackStatus.Paused;
    else if (e.Button == SystemMediaTransportControlsButton.Play) s.PlaybackStatus = MediaPlaybackStatus.Playing;
};
Console.WriteLine("DemoPlayer: " + title + " — " + artist);
await Task.Delay(Timeout.Infinite);
