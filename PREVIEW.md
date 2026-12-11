# Isolated attendance preview

This Windows .NET Framework 4.8 preview is based on feiyuaq/niuma. Its settings and attendance data are stored under %LOCALAPPDATA%\NiuMaAttendancePreview. It does not read or migrate the upstream app's settings. The instance identifier, window message, optional startup value, and default shortcuts are separate.

Build with .\build.ps1. The result is a single EXE with its background, icon, and MIT license embedded. The license is accessible from the preview tray menu.

To run the console and WPF checks, build with .\build.ps1 -Tests and run PreviewTests.exe followed by an absolute output directory and the optional ui argument. The checks use fixture data and write screenshots only to the fixture directory.

- The month view estimates unsaved scheduled days as full attendance with the current pay and schedule. Monthly sums exclude overtime.
- A leave interval is intersected with paid scheduled time. Fixed deductions are subtracted from regular pay, not added to a time-based deduction for the same interval.
- Date records are written atomically and keep the previous version as an adjacent .bak file. A corrupt file is never overwritten by the editor.
- The current preview uses same-day shifts only. Cross-midnight shifts are rejected instead of being silently shortened.
