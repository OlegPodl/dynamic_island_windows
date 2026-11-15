using System.Runtime.InteropServices;

// Все DllImport сборки (winsqlite3, user32, kernel32, shell32, ole32, ntdll) — системные библиотеки.
// Ищем их только в System32: иначе одноимённая dll рядом с exe или в текущей папке загрузилась бы первой (I1).
// Если когда-нибудь понадобится своя нативная dll — ставить ей DllImportSearchPath на конкретном методе.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
