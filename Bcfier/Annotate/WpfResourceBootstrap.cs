using System;
using System.Reflection;
using System.Windows;

namespace Bcfier.Annotate
{
  /// <summary>
  /// Revit loads Bcfier via LoadFrom; pack URIs (/Bcfier;component/...) use Assembly.Load
  /// and miss the LoadFrom instance → "resource not found". Pin ResourceAssembly + resolve.
  /// </summary>
  public static class WpfResourceBootstrap
  {
    private static bool _resolveHooked;

    public static void Ensure()
    {
      Assembly bcfier = typeof(WpfResourceBootstrap).Assembly;

      if (Application.Current == null)
      {
        try
        {
          new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }
        catch
        {
          // already created on another thread / host
        }
      }

      try
      {
        if (Application.Current != null && !ReferenceEquals(Application.ResourceAssembly, bcfier))
          Application.ResourceAssembly = bcfier;
      }
      catch
      {
        // ResourceAssembly may be locked by host — AssemblyResolve still helps.
      }

      if (_resolveHooked)
        return;
      _resolveHooked = true;
      AppDomain.CurrentDomain.AssemblyResolve += OnResolve;
    }

    private static Assembly OnResolve(object sender, ResolveEventArgs args)
    {
      try
      {
        if (string.IsNullOrEmpty(args.Name))
          return null;
        var name = new AssemblyName(args.Name);
        if (!string.Equals(name.Name, "Bcfier", StringComparison.OrdinalIgnoreCase))
          return null;
        return typeof(WpfResourceBootstrap).Assembly;
      }
      catch
      {
        return null;
      }
    }
  }
}
