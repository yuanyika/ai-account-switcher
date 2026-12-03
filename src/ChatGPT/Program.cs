using System;
using System.IO;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        string cliLang = SecurityPrimitives.TryGetCliOption(args, "--lang");
        string dataDirArg = SecurityPrimitives.TryGetCliOption(args, "--data-dir");

        string root = !String.IsNullOrWhiteSpace(dataDirArg)
            ? Path.GetFullPath(dataDirArg)
            : (Environment.GetEnvironmentVariable("AI_SWITCHER_CHATGPT_DIR") ?? "");
        if (String.IsNullOrWhiteSpace(root))
        {
            root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AIAccountSwitcher", "ChatGPT");
        }

        var settings = new SettingsStore(root);
        I18n.SetLanguage(!String.IsNullOrWhiteSpace(cliLang) ? cliLang : settings.Current.Language);

        SingleInstanceHost.Run(
            "AIAccountSwitcher-ChatGPT",
            I18n.T("ChatGPT / Codex Account Switcher", "ChatGPT / Codex 账号切换"),
            I18n.T("ChatGPT / Codex Account Switcher is already running.", "ChatGPT / Codex 账号切换器已在运行中。"),
            () =>
            {
                string home = Environment.GetEnvironmentVariable("CODEX_HOME");
                if (String.IsNullOrWhiteSpace(home))
                    home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
                var vault = new AccountVault(root, home);
                vault.CleanupOrphanedWorkDirectories();
                return new MainWindow(vault, settings, false);
            },
            w =>
            {
                var mw = w as MainWindow;
                if (mw != null) mw.BringWindowToFront();
            });
    }
}
