using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;

namespace DynamicIsland.Core;

public sealed class AppSettings
{
    /// <summary>Непрозрачность фона пилюли, 0.2–1.0.</summary>
    public double Opacity { get; set; } = 0.92;

    /// <summary>Отступ от верхнего края экрана в DIP.</summary>
    public double TopOffset { get; set; } = 8;

    /// <summary>Сколько секунд показывать уведомление по умолчанию.</summary>
    public int NotificationSeconds { get; set; } = 5;

    public bool AutoStart { get; set; }

    /// <summary>Приложения (AppUserModelId), уведомления которых пилюля не показывает. null/пусто — показываются все. В центре уведомлений Windows они остаются.</summary>
    public string[]? MutedNotificationApps { get; set; }

    /// <summary>Приложения, чьи уведомления уже приходили (id и имя, до 50) — для списка переключателей в настройках.</summary>
    public System.Collections.Generic.List<KnownNotificationApp>? KnownNotificationApps { get; set; }

    /// <summary>«Тихий чат» (TV-169): после показа уведомления от чата следующие от него собираются и показываются одной строкой «×N» не раньше чем через столько секунд; 0 — выключено.</summary>
    public int ChatCooldownSeconds { get; set; } = NotificationPolicy.DefaultChatCooldownSeconds;

    /// <summary>Повторы уведомлений одного отправителя за столько секунд склеиваются в одно с «×N». 0 — не склеивать.</summary>
    public int NotificationMergeSeconds { get; set; } = NotificationPolicy.DefaultMergeSeconds;

    /// <summary>Запоминать громкость каждого приложения (ползунок в пилюле) и возвращать её, когда приложение снова начинает звучать (TV-181).</summary>
    public bool RememberAppVolume { get; set; } = true;

    /// <summary>Запомненная громкость по приложениям: AUMID (нижний регистр, только ключ поиска) → число 0.01..1.</summary>
    public Dictionary<string, float>? AppVolumes { get; set; }

    /// <summary>Показывать уведомления других приложений.</summary>
    public bool ShowSystemNotifications { get; set; } = true;

    /// <summary>Предлагать скопировать код подтверждения (2FA) из уведомления.</summary>
    public bool OfferOtpCodes { get; set; } = true;

    /// <summary>Не показывать уведомления, пока открыто полноэкранное приложение (игра, видео, презентация). Статус Claude это не касается.</summary>
    public bool QuietDuringFullscreen { get; set; } = true;

    /// <summary>Не прятать пилюлю, когда на весь экран открыт браузер (видео по F11). Игры и остальное прячутся как раньше. По умолчанию выключено.</summary>
    public bool ShowOverBrowserFullscreen { get; set; } = false;

    /// <summary>Локальный счётчик использования (usage.json: только числа по плиткам/сочетаниям, без текста и сети) для подстройки пилюли (TV-169).</summary>
    public bool UsageStatsEnabled { get; set; } = true;

    /// <summary>Короткий показ названия трека при смене, пока пилюля спрятана полноэкранным (игра, видео). По умолчанию выкл. (TV-169).</summary>
    public bool TrackToastInFullscreen { get; set; } = false;

    /// <summary>Сообщения о зарядке, низком заряде и подключении Bluetooth-наушников.</summary>
    public bool ShowPowerAlerts { get; set; } = true;

    /// <summary>История буфера обмена в пилюле: только текст, только в памяти. Выключено — буфер не читается вообще.</summary>
    public bool ClipboardHistoryEnabled { get; set; } = true;

    /// <summary>Показывать в хабе последние записи буфера текстом. Выкл — только счётчик (текст не виден «через плечо» и в демонстрации экрана).</summary>
    public bool ShowHubClipText { get; set; } = true;

    /// <summary>Сколько последних копий помнить (1..50).</summary>
    public int ClipboardHistorySize { get; set; } = 10;

    /// <summary>Показывать заряд геймпада DualShock 4: раз в 5 минут читаем HID-отчёт. Выключено — геймпад не трогаем совсем. По умолчанию ВЫКЛЮЧЕНО: чтение переключает геймпад в расширенный режим до переподключения (у игр без Steam/DS4Windows возможны сбои); включается осознанно.</summary>
    public bool GamepadBatteryEnabled { get; set; } = false;

    /// <summary>Сообщения «скриншот скопирован / сохранён». Выключено - буфер и папка снимков не слушаются вообще.</summary>
    public bool ShowScreenshotAlerts { get; set; } = true;

    /// <summary>HUD Caps Lock / Num Lock: при нажатии клавиши в пилюле Вкл/Выкл. Выключено - клавиатурный ввод не слушаем вообще.</summary>
    public bool LockKeysHudEnabled { get; set; } = true;

    /// <summary>HUD смены раскладки: RU/EN при переключении. Включено - сверка раскладки окна ввода раз в 250 мс и при смене окна; выключено - ни таймера, ни хука.</summary>
    public bool KeyboardLayoutHudEnabled { get; set; } = true;

    /// <summary>Экранное время (TV-139): учёт времени по приложениям и играм. По умолчанию включён.</summary>
    public bool ScreenTimeEnabled { get; set; } = true;

    /// <summary>Перехват одиночного Win и Alt+Tab (TV-144): наш Start и наш переключатель. По умолчанию включён; хук стоит, только пока пилюля показана и нет полноэкранного окна.</summary>
    public bool InterceptWinTabEnabled { get; set; } = true;

    /// <summary>Сообщения «сеть пропала / появилась». Выключено - состояние сети всё равно слушается, но ничего не показывается.</summary>
    public bool ShowNetworkAlerts { get; set; } = true;

    /// <summary>Сообщения «загрузка завершена»: наблюдатель папки Загрузки, только имена файлов. Выключено - папку не слушаем.</summary>
    public bool ShowDownloadAlerts { get; set; } = true;

    /// <summary>Индикатор камеры/микрофона: кто сейчас их использует (сессии записи WASAPI, монитор сенсоров MF). Выключено - подписок нет.</summary>
    public bool CaptureIndicatorEnabled { get; set; } = true; // включено по умолчанию

    /// <summary>Погода: Open-Meteo раз в 30 мин. Выключено - ни запросов, ни таймера.</summary>
    public bool WeatherEnabled { get; set; } = true;

    /// <summary>Запасной город для погоды словом («Москва»), если Windows место не даёт. null/пусто - нет.
    /// Город -> координаты через geocoding-api.open-meteo.com один раз на каждый новый город.</summary>
    public string? WeatherCity { get; set; }

    /// <summary>Во время рабочей фазы Pomodoro уведомления других приложений не всплывают (копится счётчик), после фазы — одна сводка.</summary>
    public bool PomodoroQuiet { get; set; } = true;

    /// <summary>Длительность рабочей фазы Pomodoro в минутах, 1..180.</summary>
    public int PomodoroWorkMinutes { get; set; } = PomodoroLimits.DefaultWorkMinutes;

    /// <summary>Длительность перерыва Pomodoro в минутах, 1..180.</summary>
    public int PomodoroBreakMinutes { get; set; } = PomodoroLimits.DefaultBreakMinutes;

    /// <summary>Задержка перед разворачиванием пилюли по наведению, мс, 0..3000; 0 — сразу.</summary>
    public int HoverDelayMs { get; set; } = HoverDelay.DefaultMs;

    /// <summary>Спокойный режим: пилюля меняет размер без «пружины», короче. Системное «без анимаций» главнее.</summary>
    public bool CalmMotion { get; set; }

    /// <summary>«Анимации музыки» (TV-166): дыхание обложки, фон плитки плеера из размытой обложки, эквалайзер в такт. Выключено — плоский фон, без дыхания.</summary>
    public bool MusicAnimations { get; set; } = true;

    /// <summary>Цвет текста пилюли, например "#FFFFFF"; он же выбирает тему — фон подбирается к нему (PillThemes).</summary>
    public string TextColor { get; set; } = "#FFFFFF";

    /// <summary>Глобальное сочетание «скрыть/показать пилюлю», например "Win+Alt+I". Пусто — выключено.</summary>
    public string ToggleHotkey { get; set; } = HotkeyGesture.DefaultText;

    /// <summary>Глобальное сочетание «текст с экрана». Пусто — выключено.</summary>
    public string ScreenTextHotkey { get; set; } = HotkeyGesture.ScreenTextDefaultText;

    /// <summary>Глобальное сочетание «Пуск»-поиск (приложения и файлы). Пусто — выключено.</summary>
    public string StartHotkey { get; set; } = HotkeyGesture.StartDefaultText;

    /// <summary>Глобальное сочетание «переключатель окон». Пусто — выключено.</summary>
    public string SwitcherHotkey { get; set; } = HotkeyGesture.SwitcherDefaultText;

    /// <summary>Глобальное сочетание «микрофон вкл/выкл». Пусто — выключено.</summary>
    public string MicMuteHotkey { get; set; } = HotkeyGesture.MicMuteDefaultText;

    /// <summary>Глобальное сочетание «пауза/плей» плеера. Пусто — выключено (так по умолчанию).</summary>
    public string PlayPauseHotkey { get; set; } = "";

    /// <summary>Глобальное сочетание «следующий трек». Пусто — выключено (так по умолчанию).</summary>
    public string NextTrackHotkey { get; set; } = "";

    /// <summary>Глобальное сочетание «предыдущий трек». Пусто — выключено (так по умолчанию).</summary>
    public string PrevTrackHotkey { get; set; } = "";

    /// <summary>Расстановка плиток хаба по местам (HubTileLayout); null — как по умолчанию.</summary>
    public string[]? HubTileOrder { get; set; }

    /// <summary>
    /// Расстановка плиток по ячейкам: 4 главной + 15 страницы инструментов (5×3), пустая ячейка — "" или null.
    /// Новый формат; null — читается старый HubTileOrder (миграция без потерь) или раскладка по умолчанию.
    /// </summary>
    public string?[]? HubTileCells { get; set; }

    private static readonly string FilePath = PathFor(BenchMode.IsOn);

    /// <summary>
    /// Где лежит settings.json. Стендовая копия (DYNAMICISLAND_BENCH=1) живёт со своими настройками
    /// во временной папке: открыла и закрыла окно настроек — файл пользователя не тронут.
    /// </summary>
    internal static string PathFor(bool bench) => bench
        ? Path.Combine(BenchMode.Dir, "settings.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return FromJson(File.ReadAllText(FilePath));
        }
        catch
        {
            // повреждённый файл — просто начинаем с настроек по умолчанию
        }
        return new AppSettings();
    }

    /// <summary>Разбор settings.json. Битый файл или null — настройки по умолчанию; старый файл без новых полей получает их значения по умолчанию.</summary>
    internal static AppSettings FromJson(string json)
    {
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            s.ToggleHotkey ??= ""; // явный null в файле — как «выключено»
            s.ScreenTextHotkey ??= "";
            s.MicMuteHotkey ??= "";
            s.StartHotkey ??= "";
            s.SwitcherHotkey ??= "";
            s.PlayPauseHotkey ??= "";
            s.NextTrackHotkey ??= "";
            s.PrevTrackHotkey ??= "";
            s.CleanNotificationLists();
            return s;
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// Списки приложений для уведомлений из файла: пустые/null-элементы выбрасываются (руками вписанный [null] не должен ронять
    /// окно настроек), строки чистятся и обрезаются как при записи, известных не больше MaxKnownApps (лишнее с головы).
    /// </summary>
    internal void CleanNotificationLists()
    {
        if (MutedNotificationApps != null)
            MutedNotificationApps = MutedNotificationApps.Select(m => SafeText.Clean(m, SafeText.MaxAppId)).Where(m => m.Length > 0).ToArray();
        if (KnownNotificationApps != null)
        {
            var clean = new List<KnownNotificationApp>();
            foreach (var a in KnownNotificationApps)
            {
                if (a == null) continue;
                NotificationPolicy.Remember(clean, a.Id, a.Name);
            }
            KnownNotificationApps = clean;
        }
    }

    internal string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, ToJson());
        }
        catch
        {
            // не критично
        }
    }
}
