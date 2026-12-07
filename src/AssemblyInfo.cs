// Octo - assembly-level settings.
// Targeting 4.8 (instead of csc's implicit 4.0) turns on WinForms' per-monitor DPI support, so the
// Settings window rescales when it moves to a screen with different scaling (with app.config).
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: System.Reflection.AssemblyTitle("Grip")]
[assembly: System.Reflection.AssemblyProduct("Grip")]
