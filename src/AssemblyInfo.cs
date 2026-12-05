using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;

// Without this the runtime would apply .NET 4.0 compatibility quirks to WPF.
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyTitle("CrystalUI")]
[assembly: AssemblyProduct("CrystalUI")]
[assembly: AssemblyDescription("Barra de tarefas flutuante e leve para Windows")]
[assembly: AssemblyVersion("2.1.0.0")]
[assembly: AssemblyFileVersion("2.1.0.0")]
[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.None)]
