using System;
using System.IO;
using System.Threading;

namespace DynamicIsland.Core;

/// <summary>
/// Простой журнал для отладки: %LocalAppData%\DynamicIsland\log.txt (при 256 КБ начинается заново).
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

    /// <summary>Дольше мьютекс не ждём: строку всё равно пишем (лучше перемешанная строка, чем потерянная).</summary>
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(2);

    public static readonly string DefaultPath = ComputeDefaultPath();

    internal static string ComputeDefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "log.txt");

    public static string FilePath { get; private set; } = DefaultPath;

    internal static void RedirectForTests(string dir) => FilePath = Path.Combine(dir, "log.txt");

    /// <summary>
    /// Имя мьютекса для файла журнала: свой у каждого пути (журнал тестов не ждёт пилюлю владельца).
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

    public static void Write(string message)
    {
        try
        {
            var path = FilePath;
            var line = $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}";
            using var mutex = new Mutex(false, MutexName(path));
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

    private static void WriteLine(string path, string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Файл может держать процесс без мьютекса (старая версия хука): несколько коротких повторов
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                    info.Delete();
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
