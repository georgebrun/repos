using System.Reflection;

namespace BreakersOfE.Services
{
    /// <summary>
    /// How BoE names itself to the sites it reads (Scryfall, EDHREC, GitHub, Wizards): one name with the real program version, so it
    /// stays right with every release. Scryfall asks for "the name and version of your application" (GitHub issue #1).
    /// </summary>
    public static class AppInfo
    {
        /// <summary>The program's version ("2.2.2"), from the program itself (BreakersOfE.exe), not from this library.</summary>
        public static string Version
        {
            get
            {
                var v = (Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly).GetName().Version;
                return v == null ? "2" : $"{v.Major}.{v.Minor}.{System.Math.Max(0, v.Build)}";
            }
        }

        /// <summary>"BreakersOfE/2.2.2 (+https://github.com/georgebrun/repos)".</summary>
        public static string UserAgent => $"BreakersOfE/{Version} (+https://github.com/georgebrun/repos)";
    }
}
