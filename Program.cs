using System;
using System.Runtime.CompilerServices;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Точка входа. Без аргументов запускает пилюлю. С аргументами работает как маленький клиент
/// и сразу завершается, не загружая WPF:
///   DynamicIsland.exe claude-hook            — хук Claude Code (JSON события приходит в stdin)
///   DynamicIsland.exe notify "Заголовок" ["Текст"] ["Приложение"] — показать своё уведомление
///   DynamicIsland.exe install-claude-hooks   — прописать хуки в %USERPROFILE%\.claude\settings.json
///   DynamicIsland.exe helper-setup install|uninstall --sid S-… [--src путь] — только повышенный запуск из настроек (TV-148)
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            switch (args[0].ToLowerInvariant())
            {
                case "claude-hook":
                    return LocalApiClient.SendClaudeHook();
                case "notify":
                    return LocalApiClient.SendNotify(args);
                case "statusline":
                    return Core.StatusLineCommand.Run();
                case "install-claude-hooks":
                    return ClaudeHooksInstaller.Install();
                case "helper-setup":
                    return KeyHelperSetup.RunWorker(args); // повышенный запуск установки помощника перехвата (TV-148)
            }
        }

        RunApp();
        return 0;
    }

    // Отдельный метод, чтобы WPF загружался только при обычном запуске
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
