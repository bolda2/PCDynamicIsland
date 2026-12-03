# logic-check (Linux/CI-friendly, no NuGet)
Compiles the WPF-free logic files of PCDynamicIsland against tiny shims (`Shims.cs`: Color/ImageSource/Dispatcher/IslandMode)
and runs a subset of the xunit tests with a minimal xunit-compatible runner (`t/Xunit.cs`). Needs only the .NET 8 SDK.
`dotnet run --project tools/logic-check`
Covers: MediaSelection, MediaArbiter, Settings, Gaming/Fullscreen logic, Network calc, Focus timer, WidgetCards/Weather/Clipboard/Battery logic.
NOT covered: anything using WPF/WinRT/NAudio (SmartExpansionManager, ColorExtractor/ThemeService, VolumeModule, all Views, other Modules).
This is NOT a substitute for `dotnet build` / `dotnet test` on Windows.
