using System.Windows;
using myslyandidei.Data;
using myslyandidei.Views;

namespace myslyandidei;

public partial class MainWindow
{
    internal SqliteNotebookStore? PersonalStore { get; private set; }

    internal void AttachPersonal(SqliteNotebookStore store, RecoveryDraft quickDraft)
    {
        PersonalStore = store;
        _quickDraft = quickDraft;
        _quickOptions = store.ReadSetting<QuickOptions>("quick.options") ?? new();
        if (_notebook is not null)
            _notebook.BeforeOpenNote = id => _quick?.ReleaseForMainEditor(id) != false;
        SourceInitialized += (_, _) => StartQuickServices();
        Closed += (_, _) => StopQuickServices();
    }

    private void OpenAppearance(object sender, RoutedEventArgs e)
    {
        if (PersonalStore is { } store)
            PersonalAction(() => AppearanceDialog.Show(this, store));
    }

    private void OpenTemplates(object sender, RoutedEventArgs e)
    {
        if (PersonalStore is { } store)
            PersonalAction(() =>
            {
                if (TemplatesDialog.Choose(this, store) is { } template)
                    _notebook?.Create(template);
            });
    }

    internal void PersonalAction(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or
                                      System.Data.Common.DbException or System.Text.Json.JsonException)
        {
            _notebook?.ShowStatus(error.Message, true);
        }
    }
}
