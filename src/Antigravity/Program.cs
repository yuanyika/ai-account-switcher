using System;
using System.IO;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        string cliLang = SecurityPrimitives.TryGetCliOption(args, "--lang");
        string dataDirArg = SecurityPrimitives.TryGetCliOption(args, "--data-dir");

        string dataRoot = !String.IsNullOrWhiteSpace(dataDirArg)
            ? Path.GetFullPath(dataDirArg)
            : (Environment.GetEnvironmentVariable("AI_SWITCHER_ANTIGRAVITY_DIR") ?? "");
        if (String.IsNullOrWhiteSpace(dataRoot))
        {
            dataRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AIAccountSwitcher", "Antigravity");
        }

        var settings = new SettingsStore(dataRoot);
        I18n.SetLanguage(!String.IsNullOrWhiteSpace(cliLang) ? cliLang : settings.Current.Language);

        SingleInstanceHost.Run(
            "AIAccountSwitcher-Antigravity",
            I18n.T("Antigravity Account Switcher", "Antigravity 账号切换"),
            I18n.T("Antigravity Account Switcher is already running.", "Antigravity 账号切换器已在运行中。"),
            () =>
            {
                string profileRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var catalog = new AccountCatalog(dataRoot);
                var slot = new WindowsCredentialSlot();
                var verifier = new HttpGoogleIdentityVerifier(settings);
                var vault = new DpapiVaultStore(dataRoot, profileRoot, catalog, slot, verifier);
                var runtime = new AntigravityRuntime(profileRoot, settings);
                return new MainWindow(catalog, vault, runtime, slot, settings, false);
            },
            w =>
            {
                var mw = w as MainWindow;
                if (mw != null) mw.BringWindowToFront();
            });
    }
}
