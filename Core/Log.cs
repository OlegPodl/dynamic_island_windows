using System;
using System.IO;
using System.Threading;

namespace DynamicIsland.Core;

/// <summary>
/// Простой журнал для отладки: %LocalAppData%\DynamicIsland\log.txt (при 256 КБ уходит в log.1.txt, тот — в log.2.txt, самый старый удаляется: не больше трёх файлов).
/// Не рядом с exe: папка установки может быть недоступна для записи.
/// Путь не берётся из окружения: хук наследует env Claude Code, а его может задать проектный
/// .claude/settings.json чужого репозитория (журнал и удаление при ротации ушли бы в любую папку).
/// Тесты уводят журнал через RedirectForTests (internal, виден только сборке тестов).
/// В один файл пишут пилюля и короткие процессы хука, поэтому запись и ротация идут под именованным
/// мьютексом (между процессами, не только между потоками). Ожидание — в самом вызове, без таймеров и опроса.
/// </summary>
public static class Log
{
    public const int MaxBytes = 256 * 1024;

    /// <summary>Сколько старых файлов храним рядом с log.txt (log.1.txt — свежее, log.2.txt — старее).</summary>
    public const int OldFiles = 2;

    internal static string OldPath(string path, int n) =>
        Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "." + n + Path.GetExtension(path));

    /// <summary>
    /// Дольше мьютекс не ждём: строку всё равно пишем (лучше перемешанная строка, чем потерянная).
    /// Коротко, потому что Write зовётся и с UI-потока: чужой держатель мьютекса не должен подвешивать пилюлю.
    /// Честная запись строки занимает доли миллисекунды.
    /// </summary>
    internal static readonly TimeSpan LockTimeout = TimeSpan.FromMilliseconds(200);

    /// <summary>Мьютекс открывается один раз на путь (а не на каждую строку); путь меняют только тесты.</summary>
    private static readonly object CacheLock = new();
    private static Mutex? _mutex;
    private static string? _mutexPath;

    private static Mutex GetMutex(string path)
    {
        lock (CacheLock)
        {
            if (_mutex == null || _mutexPath != path)
            {
                _mutex?.Dispose();
                _mutex = new Mutex(false, MutexName(path));
                Interlocked.Increment(ref _mutexOpens);
                _mutexPath = path;
            }
            return _mutex;
        }
    }

    /// <summary>Для тестов: сколько раз открывался объект мьютекса.</summary>
    internal static int MutexOpenCount => Volatile.Read(ref _mutexOpens);
    private static int _mutexOpens;

    public static readonly string DefaultPath = ComputeDefaultPath();

    internal static string ComputeDefaultPath() => PathFor(BenchMode.IsOn);

    /// <summary>
    /// стендовая копия (DYNAMICISLAND_BENCH) пишет журнал рядом со своим settings.json во временной папке —
    /// строки стенда не попадают в журнал рабочей пилюли. Путь по-прежнему не берётся из окружения (кроме флага стенда,
    /// который выбирает лишь подпапку в %TEMP% с фиксированным именем файла).
    /// </summary>
    internal static string PathFor(bool bench) => bench
        ? Path.Combine(BenchMode.Dir, "log.txt")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "log.txt");

    public static string FilePath { get; private set; } = DefaultPath;

    internal static void RedirectForTests(string dir) => FilePath = Path.Combine(dir, "log.txt");

    /// <summary>
    /// Имя мьютекса для файла журнала: свой у каждого пути (журнал тестов не ждёт рабочую пилюлю).
    /// Хэш FNV-1a, а не string.GetHashCode: тот случаен в каждом процессе, и процессы не совпали бы.
    /// </summary>
    internal static string MutexName(string path)
    {
        uint h = 2166136261;
        foreach (var c in Path.GetFullPath(path).ToUpperInvariant())
        {
            h ^= c;
            h *= 16777619;
        }
        return $@"Local\DynamicIsland.Log.{h:X8}";
    }

    /// <summary>
    /// Одна запись — одна строка: переводы строк (CR, LF, NEL, U+2028/2029) и прочие управляющие и невидимые знаки
    /// заменяются пробелом, чтобы приложение не могло подделать соседнюю строку журнала через имя окна или устройства (TV-112).
    /// </summary>
    internal static string OneLine(string? message)
    {
        if (string.IsNullOrEmpty(message)) return message ?? "";
        System.Text.StringBuilder? sb = null;
        for (int i = 0; i < message.Length; i++)
        {
            char c = message[i];
            bool bad = char.IsControl(c) || c is '\u2028' or '\u2029'
                || System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;
            if (bad && sb == null) sb = new System.Text.StringBuilder(message, 0, i, message.Length);
            if (sb != null) sb.Append(bad ? ' ' : c);
        }
        return sb?.ToString() ?? message;
    }

    public static void Write(string message)
    {
        try
        {
            var path = FilePath;
            var line = $"{DateTime.Now:HH:mm:ss.fff} {OneLine(message)}{Environment.NewLine}";
            var mutex = GetMutex(path);
            bool owned = false;
            try
            {
                try { owned = mutex.WaitOne(LockTimeout); }
                catch (AbandonedMutexException) { owned = true; } // прежний владелец умер — мьютекс наш
                WriteLine(path, line);
            }
            finally
            {
                if (owned) mutex.ReleaseMutex();
            }
        }
        catch
        {
            // журнал не должен ронять приложение
        }
    }

    private static void WriteLine(string path, string line) => WriteLine(path, line, MaxBytes);

    /// <summary>Сдвиг log.txt -> log.1.txt -> log.2.txt; самый старый удаляется. Не удалось сдвинуть — удаляем текущий (как раньше), строка не теряется.</summary>
    internal static void Rotate(string path)
    {
        try
        {
            File.Delete(OldPath(path, OldFiles));
            for (int n = OldFiles - 1; n >= 1; n--)
                if (File.Exists(OldPath(path, n))) File.Move(OldPath(path, n), OldPath(path, n + 1));
            File.Move(path, OldPath(path, 1));
        }
        catch (IOException) { File.Delete(path); }
        catch (UnauthorizedAccessException) { File.Delete(path); }
    }

    internal static void WriteLine(string path, string line, int maxBytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Файл может держать процесс без мьютекса (старая версия хука): несколько коротких повторов
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > maxBytes)
                    Rotate(path);
                File.AppendAllText(path, line);
                return;
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(15);
            }
        }
    }
}
