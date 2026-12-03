using System;
namespace PCControlCenter.Core
{
    /// <summary>Lets any page ask the shell to open another page.</summary>
    public static class Nav { public static Action<string> GoTo = _ => { }; public static Action<string, string> Notify = (t, m) => { }; }
}
