using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Data.Sqlite;
using myslyandidei.Data;
using myslyandidei.ViewModels;
using myslyandidei.Views;

namespace myslyandidei;

public partial class App : Application
{
    private FileStream? _instanceLock;
    private NotebookViewModel? _notebook;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        try
        {
            var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyslyAndIdei");
            Directory.CreateDirectory(home);
            try
            {
                _instanceLock = new FileStream(Path.Combine(home, "notebook.lock"),
                    FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when ((error.HResult & 0xFFFF) == 32)
            {
                MessageBox.Show("Блокнот уже открыт.", "мысли and идеи", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            var store = new SqliteNotebookStore(Path.Combine(home, "notebook.sqlite"));
            var appearance = store.ReadSetting<AppearanceSettings>("appearance") ?? AppearanceSettings.Presets[0];
            (appearance.IsReadable() ? appearance : AppearanceSettings.Presets[0]).Apply();
            string? backupError = null;
            try
            {
                var folder = Path.Combine(home, "Backups");
                Directory.CreateDirectory(folder);
                var today = Path.Combine(folder, $"notebook-{(int)DateTime.Today.DayOfWeek}.sqlite");
                if (!File.Exists(today) || File.GetLastWriteTime(today).Date != DateTime.Today)
                    store.Backup(today);
            }
            catch (Exception error) when (IsStorageError(error))
            {
                backupError = $"Не удалось создать автоматическую копию. {error.Message}";
            }

            var draft = new RecoveryDraft(Path.Combine(home, "recovery.json"));
            draft.Restore(store);
            var quickDraft = new RecoveryDraft(Path.Combine(home, "quick-recovery.json"));
            quickDraft.Restore(store);
            var window = new MainWindow();
            _notebook = new NotebookViewModel(store, draft, new NotebookDialogs(window));
            if (backupError is not null)
                _notebook.ShowStatus(backupError, true);
            window.Attach(_notebook);
            window.AttachPersonal(store, quickDraft);
            MainWindow = window;
            window.Show();
        }
        catch (Exception error) when (IsStorageError(error) || error is JsonException)
        {
            MessageBox.Show($"Не удалось открыть блокнот.\n\n{error.Message}", "мысли and идеи",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (_notebook?.Flush() == false || MainWindow is MainWindow window && !window.CommitQuick())
            e.Cancel = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instanceLock?.Dispose();
        base.OnExit(e);
    }

    private static bool IsStorageError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or SqliteException;
}
