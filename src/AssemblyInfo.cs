using System.Reflection;
using System.Runtime.Versioning;

// The only place where the launcher's version is written. build.ps1 and publish.ps1 read it from here.
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyTitle("Rare Launcher")]
[assembly: AssemblyProduct("Rare Launcher")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
